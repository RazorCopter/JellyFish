using System;
using System.Collections.Generic;
using System.Linq;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Parser;
using NzbDrone.Core.Tv;

namespace Jellyfish.Engine.Sonarr;

/// <summary>The import of a previous Sonarr, v4 or v5 (docs/decisioni/0007): only rows added to the database.</summary>
public sealed partial class SonarrEngine
{
    public JellyfishImportState GetImportState()
    {
        var container = Running();
        return LibraryImport.State(container, container.Resolve<ISeriesRepository>().AllSeriesTvdbIds().Values);
    }

    public bool ImportRootFolder(string path) => LibraryImport.AddRootFolder(Running(), path);

    public JellyfishImportCheck CheckDownloadClient(JellyfishImportedProvider client) => LibraryImport.CheckClient(Running(), client);

    public bool ImportDownloadClient(JellyfishImportedProvider client) => LibraryImport.AddClient(Running(), client);

    public bool ImportPathMapping(string host, JellyfishPathMapping mapping) => LibraryImport.AddMapping(Running(), host, mapping);

    public bool ImportSeries(JellyfishImportedSeries series)
    {
        var container = Running();
        _following.Wait();
        try
        {
            var known = container.Resolve<ISeriesRepository>();
            if (known.FindByTvdbId(series.TvdbId) is not null)
            {
                return false;
            }

            // Followed only once its files are known: episodes that look missing could be downloaded again.
            // The rest (images, ratings) comes with the engine's periodic refresh, because LastInfoSync is empty.
            var added = known.Insert(new Series
            {
                TvdbId = series.TvdbId,
                TmdbId = series.TmdbId,
                ImdbId = series.ImdbId,
                Title = series.Title,
                TitleSlug = series.TitleSlug,
                CleanTitle = series.Title.CleanSeriesTitle(),
                SortTitle = SeriesTitleNormalizer.Normalize(series.Title, series.TvdbId),
                OriginalLanguage = LibraryImport.ToLanguage(series.OriginalLanguage),
                Year = series.Year,
                Runtime = series.Runtime,
                Status = Known(series.Status, SeriesStatusType.Continuing),
                SeriesType = Known(series.Kind, SeriesTypes.Standard),
                // Without these the address of the episodes is incomplete and the series looks removed from TheTVDB.
                SeasonType = SeasonType.Official,
                Language = Language.English,
                Overview = series.Overview,
                FirstAired = series.FirstAired,
                Path = series.Path,
                SeasonFolder = series.SeasonFolder,
                UseSceneNumbering = series.UseSceneNumbering,
                QualityProfileId = LibraryImport.ProfileId(container, series.Profile),
                Monitored = false,
                MonitorNewItems = series.MonitorsNewSeasons ? NewItemMonitorTypes.All : NewItemMonitorTypes.None,
                Added = series.AddedUtc ?? DateTime.UtcNow,
                Seasons = series.Seasons.Select(s => new Season { SeasonNumber = s.Number, Monitored = s.Monitored }).ToList()
            });
            try
            {
                var ids = new Dictionary<int, int>();
                var files = container.Resolve<IMediaFileRepository>();
                foreach (var file in series.Files)
                {
                    ids[file.Id] = files.Insert(new EpisodeFile
                    {
                        SeriesId = added.Id,
                        SeasonNumber = file.Season,
                        RelativePath = file.RelativePath,
                        Size = file.Size,
                        DateAdded = file.DateAddedUtc,
                        Quality = LibraryImport.ToQuality(file),
                        Languages = LibraryImport.ToLanguages(file),
                        SceneName = file.SceneName,
                        ReleaseGroup = file.ReleaseGroup,
                        OriginalFilePath = file.OriginalFilePath
                    }).Id;
                }

                container.Resolve<IEpisodeRepository>().InsertMany(series.Episodes.Select(e => new Episode
                {
                    SeriesId = added.Id,
                    SeasonNumber = e.Season,
                    EpisodeNumber = e.Number,
                    TvdbId = e.TvdbId,
                    Title = e.Title,
                    Overview = e.Overview,
                    AirDate = e.AirDate,
                    AirDateUtc = e.AirDateUtc,
                    AbsoluteEpisodeNumber = e.AbsoluteNumber,
                    SceneSeasonNumber = e.SceneSeason,
                    SceneEpisodeNumber = e.SceneNumber,
                    SceneAbsoluteEpisodeNumber = e.SceneAbsoluteNumber,
                    Runtime = e.Runtime,
                    Monitored = e.Monitored,
                    EpisodeFileId = e.FileId is { } file ? ids[file] : 0
                }).ToList());

                added.Monitored = series.Monitored;
                known.SetFields(added, s => s.Monitored);
            }
            catch
            {
                // Only the rows just added: no file is touched. A new import can then try again.
                container.Resolve<IEpisodeRepository>().DeleteMany(container.Resolve<IEpisodeRepository>().GetEpisodes(added.Id));
                container.Resolve<IMediaFileRepository>().DeleteForSeries([added.Id]);
                known.Delete(added.Id);
                throw;
            }

            return true;
        }
        finally
        {
            _following.Release();
        }
    }

    private static T Known<T>(int number, T otherwise)
        where T : struct, Enum
        => Enum.IsDefined(typeof(T), number) ? (T)Enum.ToObject(typeof(T), number) : otherwise;
}
