using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients.QBittorrent;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.History;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.MetadataSource.SkyHook;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Queue;
using NzbDrone.Core.RootFolders;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Commands;

namespace Jellyfish.Engine.Sonarr;

/// <summary>The catalog: series known by TVDB id, with the state of each episode.</summary>
public sealed partial class SonarrEngine
{
    private const int MaxResults = 50;
    private const int MaxCachedTitles = 200;
    private static readonly TimeSpan MetadataLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan WatchedRefresh = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EpisodesTimeout = TimeSpan.FromSeconds(30);

    // A series just seen is not asked again.
    private readonly MetadataReader _reader = new("The series information service does not answer");
    private readonly ConcurrentDictionary<int, (Series Series, List<Episode> Episodes, DateTime Expires)> _metadata = new();
    private readonly SemaphoreSlim _following = new(1, 1);
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _turns = new();
    private long _lastRefresh;

    public async Task<IReadOnlyList<JellyfishSeriesDetails>> SearchTitlesAsync(string query, string language, CancellationToken cancellationToken)
    {
        var container = Running();
        var found = await _reader.Read(
            () =>
            {
                try
                {
                    return container.Resolve<ISearchForNewSeries>().SearchForNewSeries(query, TitleLanguage.Find(language) ?? Language.English);
                }
                catch (InvalidSearchTermException)
                {
                    // Sonarr does not search what looks like a path.
                    return [];
                }
            },
            cancellationToken).ConfigureAwait(false);

        var queue = CurrentQueue(container);
        return found.Where(s => s.TvdbId > 0).DistinctBy(s => s.TvdbId).Take(MaxResults)
            .Select(s => ToDetails(container, s, s.Id > 0 ? container.Resolve<IEpisodeService>().GetEpisodeBySeries(s.Id) : [], queue, language))
            .ToList();
    }

    public async Task<JellyfishSeriesDetails> GetTitleAsync(int tvdbId, string language, CancellationToken cancellationToken)
    {
        var container = Running();
        var series = container.Resolve<ISeriesService>().FindByTvdbId(tvdbId);
        var episodes = series is null ? [] : container.Resolve<IEpisodeService>().GetEpisodeBySeries(series.Id);
        if (episodes.Count == 0)
        {
            // Not followed, or added a moment ago and without its episodes yet.
            var metadata = await FindMetadata(container, tvdbId, cancellationToken).ConfigureAwait(false);
            if (metadata is null && series is null)
            {
                return null;
            }

            series ??= metadata?.Series;
            episodes = metadata?.Episodes ?? [];
        }

        return ToDetails(container, series, episodes, CurrentQueue(container), language);
    }

    public async Task RequestTitleAsync(int tvdbId, JellyfishEpisodeScope wanted, IReadOnlyCollection<JellyfishEpisodeNumber> owned, string rootFolder, CancellationToken cancellationToken)
    {
        var container = Running();
        var followed = await FollowAsync(container, tvdbId, wanted, rootFolder, cancellationToken).ConfigureAwait(false);
        var service = container.Resolve<IEpisodeService>();

        using var turn = await TurnAsync(followed.Id, cancellationToken).ConfigureAwait(false);
        await _following.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var episodes = Wanted(service.GetEpisodeBySeries(followed.Id), wanted, owned);
            var files = FilesOnDisk(followed);
            var known = container.Resolve<IMediaFileService>().GetFilesBySeries(followed.Id).ToDictionary(f => f.Id);
            if (episodes.Any(e => e.HasFile && !(known.TryGetValue(e.EpisodeFileId, out var file) && files.Contains(Path.Combine(followed.Path, file.RelativePath)))))
            {
                // Files deleted outside the engine: until it notices, it refuses the same quality.
                await Task.Run(() => container.Resolve<IDiskScanService>().Scan(followed), cancellationToken).ConfigureAwait(false);
                episodes = Wanted(service.GetEpisodeBySeries(followed.Id), wanted, owned);
            }

            if (episodes.Count == 0 && wanted.Season is not null)
            {
                return;
            }

            Monitor(container, followed.Id, episodes, wanted);

            var queued = CurrentQueue(container).SelectMany(q => q.Episodes).Select(e => e.Id).ToHashSet();
            var missing = episodes
                .Where(e => !e.HasFile && !queued.Contains(e.Id) && (e.AirDateUtc is null || e.AirDateUtc <= DateTime.UtcNow))
                .ToList();
            if (missing.Count > 0)
            {
                // More than one episode of a season: a pack of the whole season may be found too.
                container.Resolve<IManageCommandQueue>().Push<Command>(
                    wanted.Season is null ? new MissingEpisodeSearchCommand(followed.Id)
                    : missing.Count > 1 ? new SeasonSearchCommand { SeriesId = followed.Id, SeasonNumber = wanted.Season.Value }
                    : new EpisodeSearchCommand([missing[0].Id]));
            }
        }
        finally
        {
            _following.Release();
        }
    }

    public async Task<IReadOnlyList<JellyfishRelease>> SearchTitleReleasesAsync(int tvdbId, JellyfishEpisodeScope wanted, string rootFolder, CancellationToken cancellationToken)
    {
        if (wanted.Season is not { } season)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "A season is needed");
        }

        // Unlike Radarr, Sonarr matches the releases against stored episodes: the series is stored, following none of them.
        var container = Running();
        var series = await FollowAsync(container, tvdbId, wanted, rootFolder, cancellationToken).ConfigureAwait(false);
        return wanted.Episode is null
            ? await SearchSeasonAsync(series.Id, season, cancellationToken).ConfigureAwait(false)
            : await SearchEpisodeAsync(Wanted(container.Resolve<IEpisodeService>().GetEpisodeBySeries(series.Id), wanted, [])[0].Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task GrabTitleReleaseAsync(int tvdbId, string releaseId, CancellationToken cancellationToken)
    {
        if (!_releases.TryGetValue(releaseId, out var found) || found.TvdbId != tvdbId)
        {
            throw ReleaseNotFound();
        }

        await GrabAsync(releaseId, cancellationToken).ConfigureAwait(false);

        // Followed only once it is on its way: a failed send must not look like a request.
        using var turn = await TurnAsync(found.Episode.Series.Id, CancellationToken.None).ConfigureAwait(false);
        await _following.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            Monitor(Running(), found.Episode.Series.Id, found.Episode.Episodes, null);
        }
        finally
        {
            _following.Release();
        }
    }

    public IReadOnlyList<JellyfishSeriesDownload> GetDownloads(string language)
    {
        var container = Running();
        return CurrentQueue(container)
            .Select(q =>
            {
                var problem = DownloadProblems.Of(container, q);
                return new JellyfishSeriesDownload(
                    q.Id,
                    q.Series.TvdbId,
                    Localize(container, q.Series, language).Title,
                    q.Episodes[0].SeasonNumber,
                    q.Episodes.Select(e => e.EpisodeNumber).Order().ToList(),
                    q.Quality?.Quality?.Name ?? "Unknown",
                    Progress(q),
                    problem,
                    problem is null ? [] : DownloadProblems.Details(q));
            })
            .ToList();
    }

    public async Task RemoveDownloadAsync(int downloadId, bool searchAgain, CancellationToken cancellationToken)
    {
        var container = Running();
        var download = CurrentQueue(container).Find(q => q.Id == downloadId) ?? throw DownloadProblems.NotFound();

        // The client may take its time: meanwhile only this series waits.
        using var turn = await TurnAsync(download.Series.Id, cancellationToken).ConfigureAwait(false);
        await Task.Run(() => DownloadProblems.Remove(container, download), cancellationToken).ConfigureAwait(false);

        // The download is gone: from here on it goes to the end.
        await _following.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            // Part of a pack may have been imported before the problem.
            var service = container.Resolve<IEpisodeService>();
            var missing = service.GetEpisodes(download.Episodes.Select(e => e.Id)).Where(e => !e.HasFile).ToList();
            if (missing.Count == 0)
            {
                return;
            }

            if (!searchAgain)
            {
                service.SetMonitored(missing.Select(e => e.Id), false);
                return;
            }

            Monitor(container, download.Series.Id, missing, null);
            container.Resolve<IManageCommandQueue>().Push<Command>(
                missing.Count > 1 && missing.TrueForAll(e => e.SeasonNumber == missing[0].SeasonNumber)
                    ? new SeasonSearchCommand { SeriesId = download.Series.Id, SeasonNumber = missing[0].SeasonNumber }
                    : new EpisodeSearchCommand(missing.ConvertAll(e => e.Id)));
        }
        finally
        {
            _following.Release();
        }
    }

    public JellyfishDownloadClientInfo GetDownloadClient(string rootFolder)
    {
        var container = Running();
        return FindDownloadClient(container)?.Settings is QBittorrentSettings settings
            ? new JellyfishDownloadClientInfo(settings.Host, settings.Port, settings.Username ?? string.Empty, settings.TvCategory ?? string.Empty, ChooseRoot(container, rootFolder)?.Path, PathMappings.Read(container, settings.Host))
            : null;
    }

    public JellyfishQBittorrent GetDownloadClientSecret()
        => FindDownloadClient(Running())?.Settings is QBittorrentSettings settings
            ? new JellyfishQBittorrent(settings.Host, settings.Port, settings.Username ?? string.Empty, settings.Password ?? string.Empty, settings.TvCategory ?? string.Empty)
            : null;

    public void SaveDownloadClient(JellyfishQBittorrent client, string rootFolder, IReadOnlyList<JellyfishPathMapping> pathMappings)
    {
        var container = Running();
        PathMappings.Check(pathMappings ?? []);
        AddRootFolder(container, rootFolder);
        SaveDownloadClient(container, client);
        if (pathMappings is not null)
        {
            PathMappings.Replace(container, client.Host, pathMappings);
        }

        // Without any indexer nothing could be found: the internal tracker is the natural one.
        if (!container.Resolve<IIndexerFactory>().All().Any(i => i.EnableAutomaticSearch || i.EnableInteractiveSearch))
        {
            SaveIndexer(container, null);
        }
    }

    /// <summary>One at a time for each series, for what may last. Always taken before _following, never after.</summary>
    private async Task<Turn> TurnAsync(int seriesId, CancellationToken cancellationToken)
    {
        var turn = _turns.GetOrAdd(seriesId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Turn(turn);
    }

    private static RootFolder ChooseRoot(IContainer container, string preferred)
    {
        var roots = container.Resolve<IRootFolderService>().All();
        return roots.FirstOrDefault(r => preferred is not null && SameFolder(r.Path, preferred)) ?? roots.FirstOrDefault();
    }

    private static List<Episode> Wanted(IEnumerable<Episode> episodes, JellyfishEpisodeScope wanted, IReadOnlyCollection<JellyfishEpisodeNumber> owned)
        => episodes
            .Where(e => wanted.Season is null ? e.SeasonNumber > 0 : e.SeasonNumber == wanted.Season && (wanted.Episode is null || e.EpisodeNumber == wanted.Episode))
            .Where(e => !owned.Contains(new JellyfishEpisodeNumber(e.SeasonNumber, e.EpisodeNumber)))
            .ToList();

    /// <summary>Follows the episodes; with a scope, also what will be added later to the season or to the series.</summary>
    private static void Monitor(IContainer container, int seriesId, List<Episode> episodes, JellyfishEpisodeScope scope)
    {
        var ids = episodes.Where(e => !e.Monitored).Select(e => e.Id).ToList();
        if (ids.Count > 0)
        {
            container.Resolve<IEpisodeService>().SetMonitored(ids, true);
        }

        var service = container.Resolve<ISeriesService>();
        var series = service.GetSeries(seriesId);
        series.Monitored = true;
        if (scope is { Episode: null })
        {
            foreach (var season in series.Seasons.Where(s => scope.Season is null ? s.SeasonNumber > 0 : s.SeasonNumber == scope.Season))
            {
                season.Monitored = true;
            }

            if (scope.Season is null)
            {
                series.MonitorNewItems = NewItemMonitorTypes.All;
            }
        }

        // The episodes are chosen above, one by one: some may be left out.
        service.UpdateSeries(series, updateEpisodesToMatchSeason: false);
    }

    /// <summary>Returns the stored series with its episodes. A new one is added without following anything.</summary>
    private async Task<Series> FollowAsync(IContainer container, int tvdbId, JellyfishEpisodeScope wanted, string rootFolder, CancellationToken cancellationToken)
    {
        await _following.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var service = container.Resolve<ISeriesService>();
            if (service.FindByTvdbId(tvdbId) is null)
            {
                var root = ChooseRoot(container, rootFolder) ?? throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Root folder not configured");
                var metadata = await FindMetadata(container, tvdbId, cancellationToken).ConfigureAwait(false)
                    ?? throw new JellyfishEngineException(JellyfishError.NotFound, "Title not found");
                CheckScope(metadata.Episodes, wanted);

                // Title, year and folder name come from the metadata service and from Sonarr's naming rules.
                var draft = new Series
                {
                    TvdbId = tvdbId,
                    RootFolderPath = root.Path,
                    QualityProfileId = LibrarySettings.Default(container).Id,
                    Language = Language.English,
                    SeasonType = SeasonType.Official,
                    SeriesType = metadata.Series.Genres?.Contains("Anime", StringComparer.OrdinalIgnoreCase) == true ? SeriesTypes.Anime : metadata.Series.SeriesType,
                    SeasonFolder = true,
                    Monitored = true,
                    MonitorNewItems = NewItemMonitorTypes.None,
                    Seasons = metadata.Series.Seasons.Select(s => new Season { SeasonNumber = s.SeasonNumber, Title = s.Title, Images = s.Images }).ToList(),
                    AddOptions = new AddSeriesOptions { Monitor = MonitorTypes.Skip }
                };
                await _reader.Write(() => container.Resolve<IAddSeriesService>().AddSeries(draft), cancellationToken).ConfigureAwait(false);
            }

            var series = await WaitForEpisodesAsync(container, tvdbId, cancellationToken).ConfigureAwait(false);
            CheckScope(container.Resolve<IEpisodeService>().GetEpisodeBySeries(series.Id), wanted);
            return series;
        }
        finally
        {
            _following.Release();
        }
    }

    private static void CheckScope(List<Episode> episodes, JellyfishEpisodeScope wanted)
    {
        if (wanted.Season is not null && Wanted(episodes, wanted, []).Count == 0)
        {
            throw new JellyfishEngineException(JellyfishError.NotFound, "Season or episode not found");
        }
    }

    /// <summary>
    /// After adding a series Sonarr reads its episodes in the background, and removes AddOptions when it is done.
    /// If that did not work, it is asked once more.
    /// </summary>
    private async Task<Series> WaitForEpisodesAsync(IContainer container, int tvdbId, CancellationToken cancellationToken)
    {
        var commands = container.Resolve<IManageCommandQueue>();
        var end = DateTime.UtcNow + EpisodesTimeout;
        int? refresh = null;
        while (DateTime.UtcNow < end)
        {
            var series = container.Resolve<ISeriesService>().FindByTvdbId(tvdbId) ?? throw _reader.Unavailable();
            var ended = refresh is not null && commands.Get(refresh.Value).Status is not (CommandStatus.Queued or CommandStatus.Started);
            if (series.AddOptions is null)
            {
                if (ended || container.Resolve<IEpisodeService>().GetEpisodeBySeries(series.Id).Count > 0)
                {
                    return series;
                }

                refresh ??= commands.Push(new RefreshSeriesCommand([series.Id]), CommandPriority.High).Id;
            }

            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }

        // E.g. the server was closed in the middle of an addition: the next request finds it complete.
        if (container.Resolve<ISeriesService>().FindByTvdbId(tvdbId) is { AddOptions: not null } unfinished)
        {
            commands.Push(new RefreshSeriesCommand([unfinished.Id], true), CommandPriority.High);
        }

        throw _reader.Unavailable();
    }

    private async Task<(Series Series, List<Episode> Episodes)?> FindMetadata(IContainer container, int tvdbId, CancellationToken cancellationToken)
    {
        if (_metadata.TryGetValue(tvdbId, out var known) && known.Expires > DateTime.UtcNow)
        {
            return (known.Series, known.Episodes);
        }

        var found = await _reader.Read(
            () =>
            {
                try
                {
                    return container.Resolve<IProvideSeriesInfo>().GetSeriesInfo(tvdbId, Language.English, SeasonType.Official);
                }
                catch (SeriesNotFoundException)
                {
                    return null;
                }
            },
            cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return null;
        }

        if (_metadata.Count >= MaxCachedTitles)
        {
            _metadata.Clear();
        }

        _metadata[tvdbId] = (found.Item1, found.Item2, DateTime.UtcNow + MetadataLifetime);
        return (found.Item1, found.Item2);
    }

    /// <summary>
    /// The downloads of known episodes. Sonarr reads the download client about once a minute on its own; while
    /// someone is looking and something is on its way, this asks for it every few seconds.
    /// </summary>
    private List<Queue> CurrentQueue(IContainer container)
    {
        var queue = container.Resolve<IQueueService>().GetQueue().Where(q => q.Series is not null && q.Episodes.Count > 0).ToList();
        var last = Interlocked.Read(ref _lastRefresh);
        var now = Environment.TickCount64;
        if (queue.Count > 0 && now - last > WatchedRefresh.TotalMilliseconds && Interlocked.CompareExchange(ref _lastRefresh, now, last) == last)
        {
            container.Resolve<IManageCommandQueue>().Push(new RefreshMonitoredDownloadsCommand(), CommandPriority.High);
        }

        return queue;
    }

    private static double Progress(Queue download)
        => download.Size <= 0 ? 0 : (double)Math.Round(Math.Clamp((download.Size - download.SizeLeft) / download.Size * 100, 0, 100), 1);

    // One reading of the folder instead of one question for each of what may be hundreds of episodes.
    private static HashSet<string> FilesOnDisk(Series series)
    {
        var names = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        try
        {
            return Directory.EnumerateFiles(series.Path, "*", SearchOption.AllDirectories).ToHashSet(names);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>(names);
        }
    }

    private static JellyfishSeriesDetails ToDetails(IContainer container, Series series, List<Episode> episodes, List<Queue> queue, string language)
    {
        var followed = series.Id > 0;
        var paths = new Dictionary<int, string>();
        if (followed && episodes.Any(e => e.HasFile))
        {
            var disk = FilesOnDisk(series);
            foreach (var file in container.Resolve<IMediaFileService>().GetFilesBySeries(series.Id))
            {
                var path = Path.Combine(series.Path, file.RelativePath);
                if (disk.Contains(path))
                {
                    paths[file.Id] = path;
                }
            }
        }

        var downloads = queue.Where(q => followed && q.Series.Id == series.Id)
            .Select(q => (q.Episodes, Progress: Progress(q), Problem: DownloadProblems.Of(container, q)))
            .SelectMany(q => q.Episodes.Select(e => (e.Id, q.Progress, q.Problem)))
            .ToLookup(d => d.Id);
        var failed = followed && series.Monitored ? LastFailed(container, series.Id, episodes) : [];
        var (title, overview) = Localize(container, series, language);

        // Browsers load the poster on their own: only a plain https address is handed out.
        var poster = series.Images?.FirstOrDefault(i => i.CoverType == MediaCoverTypes.Poster)?.RemoteUrl;
        return new JellyfishSeriesDetails(
            series.TvdbId,
            title,
            series.Year,
            overview,
            Uri.TryCreate(poster, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? poster : null,
            // TheTVDB gives the rating of the United States.
            string.IsNullOrWhiteSpace(series.Certification) ? null : "US:" + series.Certification,
            followed ? series.Path : null,
            episodes.OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber).Select(e =>
            {
                var file = e.Id > 0 ? paths.GetValueOrDefault(e.EpisodeFileId) : null;
                var own = e.Id > 0 ? downloads[e.Id].ToList() : [];
                var (state, problem) = own.Exists(d => d.Problem is null) ? (JellyfishTitleState.Downloading, null)
                    : file is not null ? (JellyfishTitleState.Imported, null)
                    : own.Count > 0 ? (JellyfishTitleState.Failed, own[0].Problem)
                    : e.Id <= 0 || !e.Monitored || !series.Monitored ? (JellyfishTitleState.Missing, null)
                    : failed.Contains(e.Id) ? (JellyfishTitleState.Failed, JellyfishProblem.Search)
                    : (JellyfishTitleState.Requested, (JellyfishProblem?)null);
                return new JellyfishEpisodeDetails(
                    e.SeasonNumber,
                    e.EpisodeNumber,
                    e.Title,
                    e.AirDateUtc,
                    state,
                    state == JellyfishTitleState.Downloading ? own.Where(d => d.Problem is null).Max(d => d.Progress) : null,
                    file,
                    problem);
            }).ToList());
    }

    /// <summary>The followed episodes whose last event is a failed download.</summary>
    private static HashSet<int> LastFailed(IContainer container, int seriesId, List<Episode> episodes)
    {
        var history = container.Resolve<IHistoryService>();
        return episodes.Exists(e => e.Monitored && !e.HasFile) && history.GetBySeries(seriesId, EpisodeHistoryEventType.DownloadFailed).Count > 0
            ? history.GetBySeries(seriesId, null)
                .GroupBy(h => h.EpisodeId)
                .Where(g => g.MaxBy(h => h.Date).EventType == EpisodeHistoryEventType.DownloadFailed)
                .Select(g => g.Key)
                .ToHashSet()
            : [];
    }

    /// <summary>Only for who reads: the stored title is the one that is searched, and that names the folder.</summary>
    private static (string Title, string Overview) Localize(IContainer container, Series series, string language)
    {
        if (TitleLanguage.Find(language) is not { } wanted)
        {
            return (series.Title, series.Overview);
        }

        var translations = series.Translations is { Count: > 0 } known ? known
            : series.Id > 0 ? container.Resolve<ISeriesTranslationService>().GetTranslations(series.Id)
            : [];
        var translation = translations.Find(t => t.Language == wanted);
        return (
            TitleLanguage.First(translation?.Title, series.OriginalLanguage == wanted ? series.OriginalTitle : null, series.Title),
            TitleLanguage.First(translation?.Overview, series.Overview));
    }

    private sealed class Turn(SemaphoreSlim taken) : IDisposable
    {
        public void Dispose() => taken.Release();
    }
}
