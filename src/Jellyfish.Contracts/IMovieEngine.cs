namespace Jellyfish.Contracts;

public interface IMovieEngine : IEngine, IImportTarget
{
    ILibrarySettings Settings { get; }

    /// <summary>Adds a movie with its file, without metadata service and without searches (see IImportTarget).</summary>
    bool ImportMovie(JellyfishImportedMovie movie);

    IReadOnlyList<JellyfishMovie> GetMovies();

    /// <summary>Stores a movie as given, without querying any metadata service.</summary>
    JellyfishMovie AddMovie(JellyfishMovieDraft draft);

    /// <summary>Creates or updates the root folder, the indexer and the download client.</summary>
    void Configure(JellyfishMovieSetup setup);

    /// <summary>Applies the path mappings to a path reported by a download client on <paramref name="host"/>.</summary>
    string MapDownloadPath(string host, string path);

    Task<IReadOnlyList<JellyfishRelease>> SearchAsync(int movieId, CancellationToken cancellationToken);

    /// <summary>Sends to the download client a release returned by the last search.</summary>
    Task GrabAsync(string releaseId, CancellationToken cancellationToken);

    /// <summary>Reads the download client and imports what is complete.</summary>
    Task ProcessDownloadsAsync(CancellationToken cancellationToken);

    /// <summary>Queues an engine command by name and waits for its end. Returns the final status.</summary>
    Task<string> RunCommandAsync(string commandName, CancellationToken cancellationToken);

    // The catalog: titles are known by their TMDB id, whether or not the engine already follows them.

    // Titles and plots are given in the asked language (such as it or pt-BR) when the metadata service has them, else as
    // the engine knows them. What the engine stores, searches and writes to disk never depends on that language.

    /// <summary>Searches the metadata service and adds the state of each title.</summary>
    Task<IReadOnlyList<JellyfishMovieDetails>> SearchTitlesAsync(string query, string? language, CancellationToken cancellationToken);

    /// <summary>Returns null when the metadata service does not know the title.</summary>
    Task<JellyfishMovieDetails?> GetTitleAsync(int tmdbId, string? language, CancellationToken cancellationToken);

    /// <summary>
    /// Follows the title and lets the engine search and send its best release in the background.
    /// Asking again never adds it twice: it only repeats the search, if nothing is on its way.
    /// </summary>
    /// <param name="rootFolder">Preferred root folder; ignored when it is not one of the engine's.</param>
    Task RequestTitleAsync(int tmdbId, string? rootFolder, CancellationToken cancellationToken);

    /// <summary>Searches the releases of a title, without following it.</summary>
    Task<IReadOnlyList<JellyfishRelease>> SearchTitleReleasesAsync(int tmdbId, string? rootFolder, CancellationToken cancellationToken);

    /// <summary>Sends a release returned by a recent search of the same title, following the title if needed.</summary>
    Task GrabTitleReleaseAsync(int tmdbId, string releaseId, string? rootFolder, CancellationToken cancellationToken);

    /// <summary>What is on its way. While someone keeps asking, the engine reads the download client more often.</summary>
    IReadOnlyList<JellyfishMovieDownload> GetDownloads(string? language);

    /// <summary>
    /// Gives up a download that has a problem: it is deleted from the download client with its files, and the same release
    /// is not taken again. Then the engine looks for another one, or stops following the title.
    /// </summary>
    Task RemoveDownloadAsync(int downloadId, bool searchAgain, CancellationToken cancellationToken);

    /// <summary>Returns the saved download client, without its password, or null.</summary>
    JellyfishDownloadClientInfo? GetDownloadClient(string? rootFolder);

    /// <summary>Returns the saved download client with its password, to hand it to another engine. For the server only.</summary>
    JellyfishQBittorrent? GetDownloadClientSecret();

    /// <summary>Creates or updates the download client and the root folder. An empty password keeps the saved one.</summary>
    /// <param name="pathMappings">All the mappings of the client's host; null leaves the saved ones.</param>
    void SaveDownloadClient(JellyfishQBittorrent client, string rootFolder, IReadOnlyList<JellyfishPathMapping>? pathMappings);
}

public enum JellyfishTitleState
{
    Missing,
    Requested,
    Downloading,
    Imported,

    /// <summary>Followed, but its download has a problem.</summary>
    Failed
}

/// <summary>Why a download does not go on. Safe to show to everybody.</summary>
public enum JellyfishProblem
{
    /// <summary>The download client reports an error, or the download failed.</summary>
    Client,

    /// <summary>Nobody is sharing it, long after it was sent.</summary>
    Stalled,

    /// <summary>Complete, but it cannot be added to the library.</summary>
    Import,

    /// <summary>The last download failed, and no other release has been found yet.</summary>
    Search
}

/// <param name="Progress">From 0 to 100, only while downloading.</param>
/// <param name="FilePath">Imported file, if any. For the server only.</param>
/// <param name="Rating">Parental rating with its country, such as US:PG-13, or null when unknown.</param>
/// <param name="Tags">Keywords of the metadata service.</param>
public sealed record JellyfishMovieDetails(
    int TmdbId,
    string Title,
    int Year,
    string? Overview,
    string? PosterUrl,
    JellyfishTitleState State,
    double? Progress = null,
    string? FilePath = null,
    string? Rating = null,
    IReadOnlyList<string>? Tags = null,
    JellyfishProblem? Problem = null);

/// <param name="Id">Names the download while it is on its way.</param>
/// <param name="Details">What the engine and the download client say of the problem: it may hold paths, for administrators only.</param>
public sealed record JellyfishMovieDownload(int Id, int TmdbId, string Title, string Quality, double Progress, JellyfishProblem? Problem, IReadOnlyList<string> Details);

public sealed record JellyfishDownloadClientInfo(string Host, int Port, string Username, string Category, string? RootFolder, IReadOnlyList<JellyfishPathMapping> PathMappings);

// DTO names must stay unique in the whole server: Jellyfin builds one OpenAPI document using short type names.
public sealed record JellyfishMovieDraft(int TmdbId, string Title, int Year, string Path, bool Monitored = false, int Runtime = 0);

public sealed record JellyfishMovie(int Id, int TmdbId, string Title, int Year, string Path, bool Monitored, string? FilePath = null);

/// <param name="Indexer">External Torznab indexer; null makes the movie module search the internal tracker.</param>
/// <param name="PathMappings">Where the folders seen by the download client are found by this server.</param>
public sealed record JellyfishMovieSetup(
    string RootFolder,
    JellyfishQBittorrent DownloadClient,
    JellyfishTorznabIndexer? Indexer = null,
    IReadOnlyList<JellyfishPathMapping>? PathMappings = null);

public sealed record JellyfishPathMapping(string RemotePath, string LocalPath);

public sealed record JellyfishTorznabIndexer(string Name, string Url, string ApiKey, int? GrabLimit = null);

public sealed record JellyfishQBittorrent(string Host, int Port, string Username, string Password, string Category);

public sealed record JellyfishRelease(string Id, string Title, string Quality, long Size, bool Approved, IReadOnlyList<string> Rejections);
