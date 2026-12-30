namespace Jellyfish.Contracts;

/// <summary>
/// What the movie and series engines offer to the import of a previous installation (docs/decisioni/0007).
/// Nothing here reaches the network, queues a search, or touches a media folder: rows are only added to the engine's
/// database. What is already there is never changed, so that every call may be repeated: false means "already there".
/// </summary>
public interface IImportTarget
{
    JellyfishImportState GetImportState();

    /// <summary>The folder must exist: it is neither created nor written.</summary>
    bool ImportRootFolder(string path);

    JellyfishImportCheck CheckDownloadClient(JellyfishImportedProvider client);

    /// <summary>
    /// Stores the client switched off. Switched on, the engine would at once move what is complete in its category:
    /// that starts only when an administrator saves the download settings.
    /// </summary>
    bool ImportDownloadClient(JellyfishImportedProvider client);

    bool ImportPathMapping(string host, JellyfishPathMapping mapping);
}

public enum JellyfishImportCheck
{
    New,
    Present,

    /// <summary>This engine has nothing of the kind, or Jellyfish does not use it.</summary>
    Unsupported,

    /// <summary>The settings cannot be read, or are not complete.</summary>
    Invalid
}

/// <param name="Titles">TMDB ids of the movies, or TVDB ids of the series.</param>
/// <param name="Profiles">Names of the quality profiles.</param>
/// <param name="IsDownloading">A download client is switched on: followed titles may be downloaded at any time.</param>
/// <param name="PathMappings">By host.</param>
public sealed record JellyfishImportState(
    IReadOnlySet<int> Titles,
    IReadOnlyList<string> RootFolders,
    IReadOnlyList<string> Profiles,
    bool IsDownloading,
    ILookup<string, JellyfishPathMapping> PathMappings);

/// <summary>An indexer, a proxy or a download client, with its settings as the original program stored them: they hold secrets.</summary>
/// <param name="Contract">Type name of the settings.</param>
public sealed record JellyfishImportedProvider(
    string Name,
    string Implementation,
    string Contract,
    string Settings,
    bool Enabled,
    int Priority,
    IReadOnlyList<string> Tags)
{
    // A record prints all of its members: these must never end up in a log.
    public override string ToString() => $"{Implementation} {Name}";
}

/// <param name="Id">Names the file among those of its title.</param>
/// <param name="RelativePath">From the folder of the title.</param>
/// <param name="Quality">Number of the quality, the same in every version of the engine.</param>
/// <param name="Languages">Numbers of the languages.</param>
public sealed record JellyfishImportedFile(
    int Id,
    int Season,
    string RelativePath,
    long Size,
    DateTime DateAddedUtc,
    int Quality,
    int Version,
    int Real,
    bool IsRepack,
    IReadOnlyList<int> Languages,
    string? SceneName,
    string? ReleaseGroup,
    string? OriginalFilePath,
    string? Edition = null);

/// <param name="Profile">Name of the quality profile; the first one is used when the engine has none with this name.</param>
/// <param name="Status">Number of the engine's status, like MinimumAvailability.</param>
public sealed record JellyfishImportedMovie(
    int TmdbId,
    string? ImdbId,
    string Title,
    string? OriginalTitle,
    int OriginalLanguage,
    int Year,
    int Runtime,
    int Status,
    DateTime? InCinemas,
    DateTime? PhysicalRelease,
    DateTime? DigitalRelease,
    string? Overview,
    int MinimumAvailability,
    bool Monitored,
    string Path,
    string? Profile,
    DateTime? AddedUtc,
    JellyfishImportedFile? File);

/// <param name="MonitorsNewSeasons">Seasons that do not exist yet will be followed too.</param>
public sealed record JellyfishImportedSeries(
    int TvdbId,
    int TmdbId,
    string? ImdbId,
    string Title,
    string? TitleSlug,
    int OriginalLanguage,
    int Year,
    int Runtime,
    int Status,
    int Kind,
    string? Overview,
    DateTime? FirstAired,
    bool Monitored,
    bool MonitorsNewSeasons,
    bool SeasonFolder,
    bool UseSceneNumbering,
    string Path,
    string? Profile,
    DateTime? AddedUtc,
    IReadOnlyList<JellyfishImportedSeason> Seasons,
    IReadOnlyList<JellyfishImportedEpisode> Episodes,
    IReadOnlyList<JellyfishImportedFile> Files);

public sealed record JellyfishImportedSeason(int Number, bool Monitored);

/// <param name="FileId">Id of the imported file that holds it, if any.</param>
public sealed record JellyfishImportedEpisode(
    int Season,
    int Number,
    int TvdbId,
    string? Title,
    string? Overview,
    string? AirDate,
    DateTime? AirDateUtc,
    int? AbsoluteNumber,
    int? SceneSeason,
    int? SceneNumber,
    int? SceneAbsoluteNumber,
    int Runtime,
    bool Monitored,
    int? FileId);
