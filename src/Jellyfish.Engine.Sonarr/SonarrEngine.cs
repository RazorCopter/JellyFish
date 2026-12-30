using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.SeriesStats;
using NzbDrone.Core.Tv;

namespace Jellyfish.Engine.Sonarr;

public sealed partial class SonarrEngine : ArrEngineBase, ISeriesEngine
{
    public override string Name => "Sonarr";

    protected override string CoreAssembly => "Sonarr.Core";

    protected override void Register(IContainer container, EngineOptions options)
    {
        container.RegisterInstance<IHandle<EpisodeImportedEvent>>(new MediaListener(options.MediaChanged), ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);

        // The internal tracker is one more indexer of Sonarr, defined here in the adapter.
        container.RegisterInstance(new TrackerAccess(options.Tracker));
        container.RegisterMany([typeof(IIndexer), typeof(TrackerIndexer)], typeof(TrackerIndexer), Reuse.Transient, ifAlreadyRegistered: IfAlreadyRegistered.AppendNotKeyed);

        TestCloud.Register(container);
    }

    public ILibrarySettings Settings => new LibrarySettings(Running());

    /// <summary>Series stored without a season type are never updated, and end up marked as removed: put them right.</summary>
    protected override void Repair(IContainer container)
    {
        var series = container.Resolve<ISeriesRepository>();
        foreach (var broken in series.All().Where(s => string.IsNullOrEmpty(s.SeasonType)).ToList())
        {
            broken.SeasonType = SeasonType.Official;
            if (broken.Status == SeriesStatusType.Deleted)
            {
                broken.Status = SeriesStatusType.Continuing;
                broken.LastInfoSync = null;
            }

            series.Update(broken);
        }
    }

    public IReadOnlyList<JellyfishSeries> GetSeries()
    {
        var container = Running();
        var statistics = container.Resolve<ISeriesStatisticsService>().SeriesStatistics().ToDictionary(s => s.SeriesId);
        return container.Resolve<ISeriesService>().GetAllSeries()
            .Select(s => ToInfo(s, statistics.GetValueOrDefault(s.Id)))
            .ToList();
    }

    public JellyfishSeries AddSeries(JellyfishSeriesDraft draft)
    {
        var container = Running();
        var drafts = draft.Episodes ?? [];
        if (drafts.GroupBy(e => (e.Season, e.Number)).Any(g => g.Count() > 1))
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "The same episode is given twice");
        }

        if (container.Resolve<ISeriesService>().FindByTvdbId(draft.TvdbId) is not null)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Series already present");
        }

        // Stored through the repository: ISeriesService.AddSeries would also queue a metadata refresh,
        // which could add the same episodes while they are being stored here.
        var series = container.Resolve<ISeriesRepository>().Insert(new Series
        {
            TvdbId = draft.TvdbId,
            Title = draft.Title,
            CleanTitle = draft.Title.CleanSeriesTitle(),
            SortTitle = SeriesTitleNormalizer.Normalize(draft.Title, draft.TvdbId),
            Year = draft.Year,
            Runtime = draft.Runtime,
            Path = draft.Path,
            SeriesType = ToSeriesType(draft.Kind),
            SeasonType = SeasonType.Official,
            Status = SeriesStatusType.Continuing,
            SeasonFolder = true,
            QualityProfileId = LibrarySettings.Default(container).Id,
            Monitored = draft.Monitored,
            Added = DateTime.UtcNow,
            Seasons = drafts.Select(e => e.Season).Distinct().Order()
                .Select(n => new Season { SeasonNumber = n, Monitored = draft.Monitored && n > 0 })
                .ToList()
        });

        container.Resolve<IEpisodeService>().InsertMany(drafts.Select(e => new Episode
        {
            SeriesId = series.Id,
            SeasonNumber = e.Season,
            EpisodeNumber = e.Number,
            AbsoluteEpisodeNumber = e.AbsoluteNumber,
            Title = e.Title,
            AirDateUtc = e.AirDateUtc,
            AirDate = (e.AirDate ?? ToDate(e.AirDateUtc))?.ToString(Episode.AIR_DATE_FORMAT, CultureInfo.InvariantCulture),
            Runtime = draft.Runtime,
            Monitored = draft.Monitored && e.Season > 0
        }).ToList());

        return ToInfo(series, container.Resolve<ISeriesStatisticsService>().SeriesStatistics(series.Id, series.QualityProfileId));
    }

    public IReadOnlyList<JellyfishEpisode> GetEpisodes(int seriesId)
    {
        FindSeries(seriesId);
        return ToInfo(Running().Resolve<IEpisodeService>().GetEpisodeBySeries(seriesId))
            .OrderBy(e => e.Season).ThenBy(e => e.Number)
            .ToList();
    }

    public IReadOnlyList<JellyfishEpisode> GetCalendar(DateTime fromUtc, DateTime toUtc)
        => ToInfo(Running().Resolve<IEpisodeService>().EpisodesBetweenDates(fromUtc, toUtc, includeUnmonitored: true, includeSpecials: true))
            .OrderBy(e => e.AirDateUtc)
            .ToList();

    public void SetEpisodesMonitored(IReadOnlyCollection<int> episodeIds, bool monitored)
    {
        foreach (var id in episodeIds)
        {
            FindEpisode(id);
        }

        if (episodeIds.Count > 0)
        {
            Running().Resolve<IEpisodeService>().SetMonitored(episodeIds, monitored);
        }
    }

    public void SetSeasonMonitored(int seriesId, int season, bool monitored)
    {
        var series = FindSeries(seriesId);
        var found = series.Seasons.FirstOrDefault(s => s.SeasonNumber == season)
            ?? throw new JellyfishEngineException(JellyfishError.NotFound, "Season not found");

        // Sonarr changes the episodes only when the season changes: here they always follow it.
        found.Monitored = monitored;
        Running().Resolve<ISeriesService>().UpdateSeries(series);
        Running().Resolve<IEpisodeService>().SetEpisodeMonitoredBySeason(seriesId, season, monitored);
    }

    // Looked up in the lists: the engine's own Get throws an exception type that must not cross the boundary.
    private Series FindSeries(int id)
        => Running().Resolve<ISeriesService>().FindSeries([id]).FirstOrDefault()
            ?? throw new JellyfishEngineException(JellyfishError.NotFound, "Series not found");

    private Episode FindEpisode(int id)
        => Running().Resolve<IEpisodeRepository>().Find(id)
            ?? throw new JellyfishEngineException(JellyfishError.NotFound, "Episode not found");

    private List<JellyfishEpisode> ToInfo(List<Episode> episodes)
    {
        var container = Running();
        var files = container.Resolve<IMediaFileService>()
            .GetFilesBySeriesIds(episodes.Where(e => e.HasFile).Select(e => e.SeriesId).Distinct().ToList())
            .ToDictionary(f => f.Id);
        var paths = container.Resolve<ISeriesService>().GetAllSeriesPaths();

        return episodes.Select(e => new JellyfishEpisode(
            e.Id,
            e.SeriesId,
            e.SeasonNumber,
            e.EpisodeNumber,
            e.Title,
            e.AirDateUtc,
            e.Monitored,
            files.TryGetValue(e.EpisodeFileId, out var file) ? Path.Combine(paths[e.SeriesId], file.RelativePath) : null)).ToList();
    }

    private static JellyfishSeries ToInfo(Series series, SeriesStatistics statistics)
    {
        var seasons = (statistics?.SeasonStatistics ?? []).ToDictionary(s => s.SeasonNumber);
        return new JellyfishSeries(
            series.Id,
            series.TvdbId,
            series.Title,
            series.Year,
            series.Path,
            series.Monitored,
            ToKind(series.SeriesType),
            series.Seasons.OrderBy(s => s.SeasonNumber).Select(s =>
            {
                var found = seasons.GetValueOrDefault(s.SeasonNumber);
                return new JellyfishSeason(s.SeasonNumber, s.Monitored, found?.TotalEpisodeCount ?? 0, found?.EpisodeFileCount ?? 0);
            }).ToList());
    }

    private static DateOnly? ToDate(DateTime? value) => value is null ? null : DateOnly.FromDateTime(value.Value);

    // By name, never by number.
    private static SeriesTypes ToSeriesType(JellyfishSeriesKind kind) => kind switch
    {
        JellyfishSeriesKind.Daily => SeriesTypes.Daily,
        JellyfishSeriesKind.Anime => SeriesTypes.Anime,
        _ => SeriesTypes.Standard
    };

    private static JellyfishSeriesKind ToKind(SeriesTypes type) => type switch
    {
        SeriesTypes.Daily => JellyfishSeriesKind.Daily,
        SeriesTypes.Anime => JellyfishSeriesKind.Anime,
        _ => JellyfishSeriesKind.Standard
    };
}
