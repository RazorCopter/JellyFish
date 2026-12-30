namespace Jellyfish.Contracts;

// DTO names must stay unique in the whole server, as for the movie ones.

public interface ISeriesEngine : IEngine, IImportTarget
{
    ILibrarySettings Settings { get; }

    /// <summary>Adds a series with its episodes and files, without metadata service and without searches (see IImportTarget).</summary>
    bool ImportSeries(JellyfishImportedSeries series);

    IReadOnlyList<JellyfishSeries> GetSeries();

    /// <summary>Stores a series and its episodes as given, without querying any metadata service.</summary>
    JellyfishSeries AddSeries(JellyfishSeriesDraft draft);

    /// <summary>The episodes of a series, ordered by season and number.</summary>
    IReadOnlyList<JellyfishEpisode> GetEpisodes(int seriesId);

    /// <summary>The episodes of every series, monitored or not, that air between two instants.</summary>
    IReadOnlyList<JellyfishEpisode> GetCalendar(DateTime fromUtc, DateTime toUtc);

    void SetEpisodesMonitored(IReadOnlyCollection<int> episodeIds, bool monitored);

    /// <summary>Changes a season and all of its episodes.</summary>
    void SetSeasonMonitored(int seriesId, int season, bool monitored);

    /// <summary>Creates or updates the root folder, the indexer and the download client.</summary>
    void Configure(JellyfishSeriesSetup setup);

    /// <summary>Applies the path mappings to a path reported by a download client on <paramref name="host"/>.</summary>
    string MapDownloadPath(string host, string path);

    /// <summary>Releases for one episode, best first.</summary>
    Task<IReadOnlyList<JellyfishRelease>> SearchEpisodeAsync(int episodeId, CancellationToken cancellationToken);

    /// <summary>Releases for a whole season, best first.</summary>
    Task<IReadOnlyList<JellyfishRelease>> SearchSeasonAsync(int seriesId, int season, CancellationToken cancellationToken);

    /// <summary>Sends to the download client a release returned by a recent search.</summary>
    Task GrabAsync(string releaseId, CancellationToken cancellationToken);

    /// <summary>Reads the download client and imports what is complete.</summary>
    Task ProcessDownloadsAsync(CancellationToken cancellationToken);

    /// <summary>Queues an engine command by name and waits for its end. Returns the final status.</summary>
    Task<string> RunCommandAsync(string commandName, CancellationToken cancellationToken);

    // The catalog, as for the movies: series are known by their TVDB id, whether or not the engine already follows them.

    /// <summary>Searches the metadata service. Only the series already followed carry their episodes.</summary>
    Task<IReadOnlyList<JellyfishSeriesDetails>> SearchTitlesAsync(string query, string? language, CancellationToken cancellationToken);

    /// <summary>Returns the series with all its episodes, or null when the metadata service does not know it.</summary>
    Task<JellyfishSeriesDetails?> GetTitleAsync(int tvdbId, string? language, CancellationToken cancellationToken);

    /// <summary>
    /// Follows the wanted episodes and lets the engine search and send their best releases in the background.
    /// Asking again never adds the series twice: it only repeats the search of what is not on its way.
    /// </summary>
    /// <param name="wanted">The whole series without its specials, a season, or an episode.</param>
    /// <param name="owned">Episodes to leave out, because the library already has them.</param>
    /// <param name="rootFolder">Preferred root folder; ignored when it is not one of the engine's.</param>
    Task RequestTitleAsync(int tvdbId, JellyfishEpisodeScope wanted, IReadOnlyCollection<JellyfishEpisodeNumber> owned, string? rootFolder, CancellationToken cancellationToken);

    /// <summary>Searches the releases of a season or an episode. A new series is stored, but none of its episodes is followed.</summary>
    Task<IReadOnlyList<JellyfishRelease>> SearchTitleReleasesAsync(int tvdbId, JellyfishEpisodeScope wanted, string? rootFolder, CancellationToken cancellationToken);

    /// <summary>Sends a release returned by a recent search of the same series, and follows its episodes.</summary>
    Task GrabTitleReleaseAsync(int tvdbId, string releaseId, CancellationToken cancellationToken);

    /// <summary>What is on its way. While someone keeps asking, the engine reads the download client more often.</summary>
    IReadOnlyList<JellyfishSeriesDownload> GetDownloads(string? language);

    /// <summary>As for the movies. Without a new search, the episodes that are still missing are no longer followed.</summary>
    Task RemoveDownloadAsync(int downloadId, bool searchAgain, CancellationToken cancellationToken);

    /// <summary>Returns the saved download client, without its password, or null.</summary>
    JellyfishDownloadClientInfo? GetDownloadClient(string? rootFolder);

    /// <summary>Returns the saved download client with its password, to hand it to another engine. For the server only.</summary>
    JellyfishQBittorrent? GetDownloadClientSecret();

    /// <summary>Creates or updates the download client and the root folder. An empty password keeps the saved one.</summary>
    /// <param name="pathMappings">All the mappings of the client's host; null leaves the saved ones.</param>
    void SaveDownloadClient(JellyfishQBittorrent client, string rootFolder, IReadOnlyList<JellyfishPathMapping>? pathMappings);
}

/// <param name="Season">Null stands for the whole series.</param>
/// <param name="Episode">Null stands for the whole season.</param>
public sealed record JellyfishEpisodeScope(int? Season = null, int? Episode = null);

public sealed record JellyfishEpisodeNumber(int Season, int Number);

/// <param name="Rating">Parental rating with its country, such as US:TV-14, or null when unknown.</param>
/// <param name="Folder">Folder of a followed series. For the server only.</param>
public sealed record JellyfishSeriesDetails(
    int TvdbId,
    string Title,
    int Year,
    string? Overview,
    string? PosterUrl,
    string? Rating,
    string? Folder,
    IReadOnlyList<JellyfishEpisodeDetails> Episodes);

/// <param name="Progress">From 0 to 100, only while downloading.</param>
/// <param name="FilePath">Imported file, if any. For the server only.</param>
public sealed record JellyfishEpisodeDetails(
    int Season,
    int Number,
    string Title,
    DateTime? AirDateUtc,
    JellyfishTitleState State,
    double? Progress = null,
    string? FilePath = null,
    JellyfishProblem? Problem = null);

/// <param name="Id">Names the download while it is on its way.</param>
/// <param name="Details">As for the movies: for administrators only.</param>
public sealed record JellyfishSeriesDownload(
    int Id,
    int TvdbId,
    string Title,
    int Season,
    IReadOnlyList<int> Episodes,
    string Quality,
    double Progress,
    JellyfishProblem? Problem,
    IReadOnlyList<string> Details);

/// <summary>How episodes are numbered, and therefore searched.</summary>
public enum JellyfishSeriesKind
{
    Standard,

    /// <summary>By air date.</summary>
    Daily,

    /// <summary>By absolute number.</summary>
    Anime
}

public sealed record JellyfishSeriesDraft(
    int TvdbId,
    string Title,
    int Year,
    string Path,
    bool Monitored = false,
    int Runtime = 0,
    JellyfishSeriesKind Kind = JellyfishSeriesKind.Standard,
    IReadOnlyList<JellyfishEpisodeDraft>? Episodes = null);

/// <param name="AirDate">Date in the country of origin, by which daily series are searched; null takes it from AirDateUtc.</param>
public sealed record JellyfishEpisodeDraft(
    int Season,
    int Number,
    string Title,
    DateTime? AirDateUtc = null,
    DateOnly? AirDate = null,
    int? AbsoluteNumber = null);

public sealed record JellyfishSeries(
    int Id,
    int TvdbId,
    string Title,
    int Year,
    string Path,
    bool Monitored,
    JellyfishSeriesKind Kind,
    IReadOnlyList<JellyfishSeason> Seasons);

/// <param name="Number">Season number; 0 holds the specials.</param>
public sealed record JellyfishSeason(int Number, bool Monitored, int Episodes, int EpisodesWithFile);

public sealed record JellyfishEpisode(
    int Id,
    int SeriesId,
    int Season,
    int Number,
    string Title,
    DateTime? AirDateUtc,
    bool Monitored,
    string? FilePath = null);

/// <param name="Indexer">External Torznab indexer; null makes the series module search the internal tracker.</param>
/// <param name="PathMappings">Where the folders seen by the download client are found by this server.</param>
public sealed record JellyfishSeriesSetup(
    string RootFolder,
    JellyfishQBittorrent DownloadClient,
    JellyfishTorznabIndexer? Indexer = null,
    IReadOnlyList<JellyfishPathMapping>? PathMappings = null);
