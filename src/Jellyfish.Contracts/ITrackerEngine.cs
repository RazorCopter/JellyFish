namespace Jellyfish.Contracts;

/// <summary>What the movie and series engines need from the tracker, without HTTP.</summary>
public interface ITrackerGateway
{
    Task<IReadOnlyList<JellyfishTrackerRelease>> SearchMoviesAsync(JellyfishMovieQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<JellyfishTrackerRelease>> SearchEpisodesAsync(JellyfishEpisodeQuery query, CancellationToken cancellationToken);

    /// <summary>Follows a download link through the indexer that returned it, with its credentials.</summary>
    Task<JellyfishDownload> DownloadAsync(int indexerId, string link, CancellationToken cancellationToken);
}

public interface ITrackerEngine : IEngine, ITrackerGateway
{
    /// <summary>Creates or updates a Torznab indexer, after testing it.</summary>
    void SaveTorznabIndexer(JellyfishTorznabIndexer indexer, bool useFlareSolverr = false);

    /// <summary>The configured indexers, by name, without contacting them.</summary>
    IReadOnlyList<JellyfishIndexerStatus> GetIndexers();

    /// <summary>Torrent indexers the engine knows how to configure (Cardigann and built-in), by name.</summary>
    IReadOnlyList<JellyfishSourceTemplate> GetIndexerCatalog();

    /// <summary>Default fields for a catalog entry, ready to be shown before creation.</summary>
    JellyfishSourceSettings GetIndexerTemplate(string templateId, string? language);

    /// <summary>Creates a new indexer from a catalog entry without contacting it. Returns its id.</summary>
    int AddIndexer(string templateId, JellyfishSourceChanges changes, string? language);

    /// <param name="language">Of the labels, such as it; null is English.</param>
    JellyfishSourceSettings GetIndexer(int id, string? language);

    /// <summary>Stores the changes without contacting the indexer.</summary>
    void SaveIndexer(int id, JellyfishSourceChanges changes, string? language);

    void DeleteIndexer(int id);

    /// <summary>Asks the indexer for its latest releases. Null: it answers, and it is no longer suspended.</summary>
    Task<JellyfishSourceProblem?> TestIndexerAsync(int id, CancellationToken cancellationToken);

    /// <summary>Uses the indexer again at once, as if it had never failed.</summary>
    void ResumeIndexer(int id);

    /// <summary>Null when there is none.</summary>
    JellyfishSourceSettings? GetFlareSolverr(string? language);

    void SaveFlareSolverr(JellyfishSourceChanges changes, string? language);

    void DeleteFlareSolverr();

    Task<JellyfishSourceProblem?> TestFlareSolverrAsync(CancellationToken cancellationToken);

    /// <summary>Creates or updates the FlareSolverr proxy used by the indexers that ask for it.</summary>
    void SaveFlareSolverr(JellyfishFlareSolverr proxy);

    JellyfishImportCheck CheckProvider(JellyfishImportedProvider provider, bool isProxy);

    /// <summary>Adds an indexer or a proxy as it was, without contacting it. False: there is already one with its name.</summary>
    bool ImportProvider(JellyfishImportedProvider provider, bool isProxy);
}

/// <summary>What the administrator may see of an indexer: never its address, keys or settings, not even in an error.</summary>
/// <param name="SuspendedUntil">UTC; set only while the engine leaves the indexer alone after errors.</param>
/// <param name="UsesFlareSolverr">Its requests go through the configured FlareSolverr.</param>
/// <param name="Problem">Its last error, until it answers again.</param>
public sealed record JellyfishIndexerStatus(int Id, string Name, bool Enabled, DateTime? SuspendedUntil, bool UsesFlareSolverr, JellyfishSourceProblem? Problem);

/// <param name="Kind">
/// auth, limit, antibot, solver (FlareSolverr itself), timeout, unreachable, server (5xx), refused (another status), response (not
/// understood), empty (no results), definition (the engine does not know the site), other; unknown when the error is of before a restart.
/// </param>
/// <param name="Detail">In the engine's words, without addresses, keys or passwords.</param>
public sealed record JellyfishSourceProblem(string Kind, string? Detail, DateTime When);

/// <param name="Complete">False when the engine does not have the definition of the site: some fields are missing.</param>
public sealed record JellyfishSourceSettings(string Name, bool Enabled, bool UseFlareSolverr, bool Complete, IReadOnlyList<JellyfishSourceField> Fields);

/// <param name="Privacy">public, semi-private or private.</param>
public sealed record JellyfishSourceTemplate(string Id, string Name, string? Language, string Privacy, string? Description);

/// <param name="Type">text, secret, number, decimal, check, select or multi.</param>
/// <param name="Value">Numbers and true or false as in JSON, more choices separated by commas. Never that of a secret.</param>
/// <param name="HasSecret">There is a stored value that is not told.</param>
/// <param name="Unused">The engine only hands it to other programs: here it changes nothing.</param>
public sealed record JellyfishSourceField(
    string Name,
    string Label,
    string? Help,
    string? Unit,
    string Type,
    bool Advanced,
    string? Value,
    bool HasSecret,
    bool Unused,
    IReadOnlyList<JellyfishSourceOption>? Options);

public sealed record JellyfishSourceOption(string Value, string Label);

/// <summary>What is null or missing does not change; an empty secret does not either.</summary>
public sealed record JellyfishSourceChanges(string? Name = null, bool? Enabled = null, bool? UseFlareSolverr = null, IReadOnlyDictionary<string, string?>? Values = null);

/// <param name="Title">Title to look for; empty asks the indexers for their latest releases.</param>
public sealed record JellyfishMovieQuery(string Title, int? Year = null, int? TmdbId = null, string? ImdbId = null);

/// <summary>What a download link leads to: a .torrent file or a magnet link, never both.</summary>
public sealed record JellyfishDownload(byte[]? Torrent, string? Magnet);

public sealed record JellyfishFlareSolverr(string Url, int TimeoutSeconds = 60);

public sealed record JellyfishTrackerRelease(
    int IndexerId,
    string Indexer,
    string Guid,
    string Title,
    long Size,
    int? Seeders,
    int? Peers,
    string? DownloadUrl,
    string? MagnetUrl,
    string? InfoHash,
    DateTime PublishDate);

/// <summary>
/// What to look for: Season and Episode (an episode), Season alone (a season), AirDate (a daily episode),
/// AirYear (a year of a daily series), AbsoluteEpisode (anime, possibly with Season and Episode too),
/// none of them (free text: specials, whose title is part of <paramref name="Title"/>).
/// </summary>
/// <param name="Title">Title to look for; empty asks the indexers for their latest releases.</param>
/// <param name="Anime">The release is expected in the anime category.</param>
public sealed record JellyfishEpisodeQuery(
    string Title,
    int? Season = null,
    int? Episode = null,
    DateOnly? AirDate = null,
    int? AirYear = null,
    int? AbsoluteEpisode = null,
    int? TvdbId = null,
    int? TmdbId = null,
    string? ImdbId = null,
    bool Anime = false);
