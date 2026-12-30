namespace Jellyfish.Contracts;

/// <summary>
/// The settings of the movie and series engines (docs/decisioni/0009): quality profiles, custom formats, names, files,
/// sizes and delays. Saving only writes the engine's database: no download client is switched on, no search is queued, no
/// file is renamed. Settings travel as JSON, in the form of the engines' own v3 API, whose rules check them.
/// </summary>
public interface ILibrarySettings
{
    /// <summary>Returns an array for the lists, an object for names and files.</summary>
    string Get(JellyfishSettingsKind kind);

    /// <summary>What a new profile starts from, with the known languages, or the conditions a format can have.</summary>
    string GetTemplate(JellyfishSettingsKind kind);

    /// <summary>Checks and stores an item: 0 adds a new one. Returns its id. Definitions take an array with the changed ones.</summary>
    int Save(JellyfishSettingsKind kind, int id, string json);

    void Delete(JellyfishSettingsKind kind, int id);

    /// <summary>Names of invented titles, as the given rules would write them. Nothing is stored.</summary>
    string PreviewNaming(string json);

    /// <summary>The profile of the new titles: the first one, until another is chosen.</summary>
    int DefaultProfile { get; set; }

    IReadOnlyList<JellyfishTitleProfile> GetTitleProfiles();

    /// <summary>Gives a profile to some titles. Returns how many have changed.</summary>
    int SetTitleProfile(int profileId, IReadOnlyCollection<int> titleIds);

    // The import. With apply false it only says what would happen.

    JellyfishSettingsChange ImportFormat(JellyfishImportedFormat format, bool apply);

    JellyfishSettingsChange ImportProfile(JellyfishImportedProfile profile, bool apply);

    JellyfishSettingsChange ImportDefinition(JellyfishImportedDefinition definition, bool apply);

    JellyfishSettingsChange ImportDelay(JellyfishImportedDelay delay, bool apply);

    /// <param name="kind">Naming or Files.</param>
    /// <param name="values">By name of the setting, as the original program stored them. Unknown names are ignored.</param>
    JellyfishSettingsChange ImportValues(JellyfishSettingsKind kind, IReadOnlyDictionary<string, string> values, bool apply);
}

public enum JellyfishSettingsKind
{
    Profiles,
    Formats,
    Definitions,
    Delays,
    Naming,
    Files
}

public enum JellyfishChange
{
    /// <summary>Already like that.</summary>
    None,
    Add,

    /// <summary>What is there is overwritten.</summary>
    Replace,

    /// <summary>This engine cannot take it.</summary>
    Refused
}

/// <param name="Fields">What is overwritten, by name; or why it is refused.</param>
public sealed record JellyfishSettingsChange(JellyfishChange Change, IReadOnlyList<string> Fields);

/// <param name="Id">Id in the engine.</param>
/// <param name="ExternalId">TMDB id of a movie, or TVDB id of a series.</param>
public sealed record JellyfishTitleProfile(int Id, int ExternalId, string Title, int Year, int ProfileId);

/// <param name="Conditions">JSON of the conditions, as the original program stored it.</param>
public sealed record JellyfishImportedFormat(string Name, bool InFileNames, string Conditions);

/// <param name="Cutoff">Number of a quality or of a group.</param>
/// <param name="Scores">By name of the custom format.</param>
/// <param name="Language">Number of the language; only the movie engine has one.</param>
public sealed record JellyfishImportedProfile(
    string Name,
    bool UpgradeAllowed,
    int Cutoff,
    int MinFormatScore,
    int CutoffFormatScore,
    int MinUpgradeFormatScore,
    int? Language,
    IReadOnlyList<JellyfishImportedQuality> Items,
    IReadOnlyDictionary<string, int> Scores);

/// <summary>A quality, or a group of them: then Quality is null.</summary>
public sealed record JellyfishImportedQuality(
    int? Quality,
    int GroupId,
    string? Name,
    bool Allowed,
    JellyfishSizes? Sizes,
    IReadOnlyList<JellyfishImportedQuality> Items);

/// <summary>Megabytes for each minute; null is without limit.</summary>
public sealed record JellyfishSizes(double? Min, double? Preferred, double? Max);

/// <param name="Sizes">Null when the original program keeps them elsewhere.</param>
public sealed record JellyfishImportedDefinition(int Quality, string? Title, JellyfishSizes? Sizes);

/// <param name="Tags">Labels. None is the delay of every title.</param>
public sealed record JellyfishImportedDelay(
    bool EnableUsenet,
    bool EnableTorrent,
    int PreferredProtocol,
    int UsenetDelay,
    int TorrentDelay,
    bool BypassIfHighestQuality,
    bool BypassIfAboveCustomFormatScore,
    int MinimumCustomFormatScore,
    IReadOnlyList<string> Tags);
