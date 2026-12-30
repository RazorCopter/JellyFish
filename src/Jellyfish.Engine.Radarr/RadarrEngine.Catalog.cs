using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using Jellyfish.Contracts;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients.QBittorrent;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.History;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.MediaCover;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.MetadataSource;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Translations;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Queue;
using NzbDrone.Core.RootFolders;

namespace Jellyfish.Engine.Radarr;

/// <summary>The catalog: titles known by TMDB id, with their state.</summary>
public sealed partial class RadarrEngine
{
    private const int MaxResults = 50;
    private const int MaxCachedTitles = 500;
    private static readonly TimeSpan MetadataLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan WatchedRefresh = TimeSpan.FromSeconds(5);

    // A title just seen is not asked again.
    private readonly MetadataReader _reader = new("The film information service does not answer");
    private readonly ConcurrentDictionary<int, (MovieMetadata Metadata, DateTime Expires)> _metadata = new();
    private readonly SemaphoreSlim _adding = new(1, 1);
    private long _lastRefresh;

    public async Task<IReadOnlyList<JellyfishMovieDetails>> SearchTitlesAsync(string query, string language, CancellationToken cancellationToken)
    {
        var container = Running();
        var found = await _reader.Read(() => container.Resolve<ISearchForNewMovie>().SearchForNewMovie(query), cancellationToken).ConfigureAwait(false);
        var results = found.Where(m => m.TmdbId > 0).DistinctBy(m => m.TmdbId).Take(MaxResults).ToList();
        foreach (var movie in results.Where(m => m.Id == 0))
        {
            Remember(movie.MovieMetadata.Value);
        }

        var queue = CurrentQueue(container);
        var country = RatingCountry(container);
        return results.Select(m => ToDetails(container, m, queue, country, language)).ToList();
    }

    public async Task<JellyfishMovieDetails> GetTitleAsync(int tmdbId, string language, CancellationToken cancellationToken)
    {
        var container = Running();
        var movie = container.Resolve<IMovieService>().FindByTmdbId(tmdbId);
        if (movie is null)
        {
            var metadata = await FindMetadata(container, tmdbId, cancellationToken).ConfigureAwait(false);
            if (metadata is null)
            {
                return null;
            }

            movie = new Movie { MovieMetadata = metadata };
        }

        return ToDetails(container, movie, CurrentQueue(container), RatingCountry(container), language);
    }

    public async Task RequestTitleAsync(int tmdbId, string rootFolder, CancellationToken cancellationToken)
    {
        var container = Running();
        var (movie, added) = await FollowAsync(container, tmdbId, rootFolder, search: true, cancellationToken).ConfigureAwait(false);

        // For a new title Radarr itself searches, once it has read its metadata and its folder.
        if (added || CurrentQueue(container).Any(q => q.Movie.Id == movie.Id))
        {
            return;
        }

        if (movie.HasFile)
        {
            if (movie.MovieFile is not null && File.Exists(Path.Combine(movie.Path, movie.MovieFile.RelativePath)))
            {
                return;
            }

            // The file was deleted outside the engine: until it notices, it refuses the same quality.
            await Task.Run(() => container.Resolve<IDiskScanService>().Scan(movie), cancellationToken).ConfigureAwait(false);
        }

        if (!movie.Monitored)
        {
            SetMonitored(container, movie.Id, true);
        }

        container.Resolve<IManageCommandQueue>().Push(new MoviesSearchCommand { MovieIds = [movie.Id] });
    }

    public async Task<IReadOnlyList<JellyfishRelease>> SearchTitleReleasesAsync(int tmdbId, string rootFolder, CancellationToken cancellationToken)
    {
        var container = Running();
        if (container.Resolve<IMovieService>().FindByTmdbId(tmdbId) is { } followed)
        {
            return await SearchAsync(followed.Id, cancellationToken).ConfigureAwait(false);
        }

        // Radarr's search needs a stored movie. Looking at the releases must not add one, so this
        // asks the indexers and the decision engine directly, with a movie that exists only here.
        var metadata = await FindMetadata(container, tmdbId, cancellationToken).ConfigureAwait(false) ?? throw TitleNotFound();
        var profile = LibrarySettings.Default(container);

        // The root folder stands for the movie's own one: Radarr checks the free space there.
        var root = ChooseRoot(container, rootFolder) ?? throw RootNotConfigured();
        var criteria = new MovieSearchCriteria
        {
            Movie = new Movie { MovieMetadata = metadata, QualityProfile = profile, QualityProfileId = profile.Id, MinimumAvailability = MovieStatusType.Released, Path = root.Path },
            SceneTitles = new[] { metadata.Title, metadata.OriginalTitle }.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().ToList(),
            UserInvokedSearch = true,
            InteractiveSearch = true
        };

        var indexers = container.Resolve<IIndexerFactory>().InteractiveSearchEnabled().Where(i => i.Definition.Tags.Count == 0);
        var found = await Task.WhenAll(indexers.Select(i => Task.Run(() => FetchAsync(i, criteria), cancellationToken))).WaitAsync(cancellationToken).ConfigureAwait(false);
        var reports = found.SelectMany(r => r).DistinctBy(r => r.Guid).ToList();
        return ToReleases(container, container.Resolve<IMakeDownloadDecision>().GetSearchDecision(reports, criteria));
    }

    public async Task GrabTitleReleaseAsync(int tmdbId, string releaseId, string rootFolder, CancellationToken cancellationToken)
    {
        var container = Running();
        var release = FindRelease(releaseId);
        if (release.Movie?.TmdbId != tmdbId)
        {
            throw ReleaseNotFound();
        }

        var added = false;
        if (release.Movie.Id == 0)
        {
            (release.Movie, added) = await FollowAsync(container, tmdbId, rootFolder, search: false, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await SendAsync(container, release, cancellationToken).ConfigureAwait(false);
        }
        catch (JellyfishEngineException) when (added)
        {
            // Nothing is on its way: the title must not look requested.
            SetMonitored(container, release.Movie.Id, false);
            throw;
        }
    }

    public IReadOnlyList<JellyfishMovieDownload> GetDownloads(string language)
    {
        var container = Running();
        return CurrentQueue(container)
            .Select(q =>
            {
                var problem = DownloadProblems.Of(container, q);
                return new JellyfishMovieDownload(
                    q.Id,
                    q.Movie.TmdbId,
                    Localize(container, q.Movie.MovieMetadata.Value, language).Title,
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
        await Task.Run(() => DownloadProblems.Remove(container, download), cancellationToken).ConfigureAwait(false);

        var movie = container.Resolve<IMovieService>().GetMovie(download.Movie.Id);
        if (searchAgain || !movie.HasFile)
        {
            SetMonitored(container, movie.Id, searchAgain);
        }

        if (searchAgain)
        {
            container.Resolve<IManageCommandQueue>().Push(new MoviesSearchCommand { MovieIds = [movie.Id] });
        }
    }

    public JellyfishDownloadClientInfo GetDownloadClient(string rootFolder)
    {
        var container = Running();
        return FindDownloadClient(container)?.Settings is QBittorrentSettings settings
            ? new JellyfishDownloadClientInfo(settings.Host, settings.Port, settings.Username ?? string.Empty, settings.MovieCategory ?? string.Empty, ChooseRoot(container, rootFolder)?.Path, PathMappings.Read(container, settings.Host))
            : null;
    }

    public JellyfishQBittorrent GetDownloadClientSecret()
        => FindDownloadClient(Running())?.Settings is QBittorrentSettings settings
            ? new JellyfishQBittorrent(settings.Host, settings.Port, settings.Username ?? string.Empty, settings.Password ?? string.Empty, settings.MovieCategory ?? string.Empty)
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

    private static RootFolder ChooseRoot(IContainer container, string preferred)
    {
        var roots = container.Resolve<IRootFolderService>().All();
        return roots.FirstOrDefault(r => preferred is not null && SameFolder(r.Path, preferred)) ?? roots.FirstOrDefault();
    }

    private static async Task<IList<ReleaseInfo>> FetchAsync(IIndexer indexer, MovieSearchCriteria criteria)
    {
        try
        {
            return await indexer.Fetch(criteria).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // As in Radarr, a failing indexer does not hide the others.
            NLog.LogManager.GetLogger(nameof(RadarrEngine)).Error(e, "Error while searching for {0}", criteria);
            return [];
        }
    }

    /// <summary>Returns the followed movie, adding it only if it is not there yet.</summary>
    private async Task<(Movie Movie, bool Added)> FollowAsync(IContainer container, int tmdbId, string rootFolder, bool search, CancellationToken cancellationToken)
    {
        await _adding.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var movies = container.Resolve<IMovieService>();
            if (movies.FindByTmdbId(tmdbId) is { } existing)
            {
                return (existing, false);
            }

            var root = ChooseRoot(container, rootFolder) ?? throw RootNotConfigured();
            _ = await FindMetadata(container, tmdbId, cancellationToken).ConfigureAwait(false) ?? throw TitleNotFound();

            // Title, year and folder name come from the metadata service and from Radarr's naming rules.
            var draft = new Movie
            {
                TmdbId = tmdbId,
                RootFolderPath = root.Path,
                QualityProfileId = LibrarySettings.Default(container).Id,
                MinimumAvailability = MovieStatusType.Released,
                Monitored = true,
                AddOptions = search ? new AddMovieOptions { SearchForMovie = true } : null
            };
            await _reader.Write(() => container.Resolve<IAddMovieService>().AddMovie(draft), cancellationToken).ConfigureAwait(false);
            return (movies.FindByTmdbId(tmdbId), true);
        }
        finally
        {
            _adding.Release();
        }
    }

    private static void SetMonitored(IContainer container, int movieId, bool monitored)
    {
        var movies = container.Resolve<IMovieService>();
        var movie = movies.GetMovie(movieId);
        movie.Monitored = monitored;
        movies.UpdateMovie(movie);
    }

    private async Task<MovieMetadata> FindMetadata(IContainer container, int tmdbId, CancellationToken cancellationToken)
    {
        if (_metadata.TryGetValue(tmdbId, out var known) && known.Expires > DateTime.UtcNow)
        {
            return known.Metadata;
        }

        var metadata = await _reader.Read(
            () =>
            {
                try
                {
                    return container.Resolve<IProvideMovieInfo>().GetMovieInfo(tmdbId).Item1;
                }
                catch (MovieNotFoundException)
                {
                    return null;
                }
            },
            cancellationToken).ConfigureAwait(false);
        if (metadata is not null)
        {
            Remember(metadata);
        }

        return metadata;
    }

    private void Remember(MovieMetadata metadata)
    {
        if (_metadata.Count >= MaxCachedTitles)
        {
            _metadata.Clear();
        }

        _metadata[metadata.TmdbId] = (metadata, DateTime.UtcNow + MetadataLifetime);
    }

    private static JellyfishEngineException RootNotConfigured() => new(JellyfishError.InvalidRequest, "Root folder not configured");

    private static JellyfishEngineException TitleNotFound() => new(JellyfishError.NotFound, "Title not found");

    /// <summary>
    /// The downloads of known movies. Radarr reads the download client about once a minute on its own; while
    /// someone is looking and something is on its way, this asks for it every few seconds.
    /// </summary>
    private List<Queue> CurrentQueue(IContainer container)
    {
        var queue = container.Resolve<IQueueService>().GetQueue().Where(q => q.Movie is not null).ToList();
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

    private static string RatingCountry(IContainer container) => container.Resolve<IConfigService>().CertificationCountry.ToString();

    private static JellyfishMovieDetails ToDetails(IContainer container, Movie movie, List<Queue> queue, string ratingCountry, string language)
    {
        var metadata = movie.MovieMetadata.Value;
        var file = movie.HasFile && movie.MovieFile is not null ? Path.Combine(movie.Path, movie.MovieFile.RelativePath) : null;
        if (!File.Exists(file))
        {
            file = null;
        }

        var downloads = queue.Where(q => movie.Id > 0 && q.Movie.Id == movie.Id).ToList();
        var problems = downloads.ConvertAll(q => DownloadProblems.Of(container, q));
        var isFollowed = movie.Id > 0 && movie.Monitored;
        var (state, problem) = problems.Contains(null) ? (JellyfishTitleState.Downloading, null)
            : file is not null ? (JellyfishTitleState.Imported, null)
            : problems.Count > 0 ? (JellyfishTitleState.Failed, problems[0])
            : isFollowed && container.Resolve<IHistoryService>().MostRecentForMovie(movie.Id)?.EventType == MovieHistoryEventType.DownloadFailed
                ? (JellyfishTitleState.Failed, JellyfishProblem.Search)
            : (isFollowed ? JellyfishTitleState.Requested : JellyfishTitleState.Missing, (JellyfishProblem?)null);
        var (title, overview) = Localize(container, metadata, language);

        // Browsers load the poster on their own: only a plain https address is handed out.
        var poster = metadata.Images?.FirstOrDefault(i => i.CoverType == MediaCoverTypes.Poster)?.RemoteUrl;
        return new JellyfishMovieDetails(
            metadata.TmdbId,
            title,
            metadata.Year,
            overview,
            Uri.TryCreate(poster, UriKind.Absolute, out var address) && address.Scheme == Uri.UriSchemeHttps ? poster : null,
            state,
            state == JellyfishTitleState.Downloading ? downloads.Where((_, i) => problems[i] is null).Max(Progress) : null,
            file,
            string.IsNullOrWhiteSpace(metadata.Certification) ? null : $"{ratingCountry}:{metadata.Certification}",
            metadata.Keywords,
            problem);
    }

    /// <summary>Only for who reads: the stored title is the one that is searched, and that names the folder.</summary>
    private static (string Title, string Overview) Localize(IContainer container, MovieMetadata metadata, string language)
    {
        if (TitleLanguage.Find(language) is not { } wanted)
        {
            return (metadata.Title, metadata.Overview);
        }

        var translations = metadata.Translations is { Count: > 0 } known ? known
            : metadata.Id > 0 ? container.Resolve<IMovieTranslationService>().GetAllTranslationsForMovieMetadata(metadata.Id)
            : [];
        var translation = translations.Find(t => t.Language == wanted);
        return (
            TitleLanguage.First(translation?.Title, metadata.OriginalLanguage == wanted ? metadata.OriginalTitle : null, metadata.Title),
            TitleLanguage.First(translation?.Overview, metadata.Overview));
    }
}
