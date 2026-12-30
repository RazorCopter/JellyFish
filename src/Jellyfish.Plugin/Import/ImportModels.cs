using System.Globalization;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>Where the copies are, on this server. A program that is not given is left out.</summary>
/// <param name="RadarrFolder">Folder with radarr.db and config.xml; likewise for Sonarr and Prowlarr.</param>
/// <param name="SeerrFolder">Folder with settings.json and db/db.sqlite3.</param>
/// <param name="PathMappings">Folders as the previous programs saw them (RemotePath), and where they are here (LocalPath).</param>
/// <param name="SettingsOnly">For an installation already imported (docs/decisioni/0009): only the settings of Radarr and Sonarr
/// and the profile of each title, overwriting those that are here. The other folders are ignored.</param>
/// <param name="DiscoveryOnly">Likewise (docs/decisioni/0010): of Seerr only the Telegram notifications, the region and language of Discover, its rows and the
/// watchlists. The first ones overwrite those that are here, the watchlists only grow. Together with SettingsOnly, both are done.</param>
public sealed record JellyfishImportDraft(
    string? RadarrFolder = null,
    string? SonarrFolder = null,
    string? ProwlarrFolder = null,
    string? SeerrFolder = null,
    IReadOnlyList<JellyfishPathMapping>? PathMappings = null,
    bool SettingsOnly = false,
    bool DiscoveryOnly = false);

/// <param name="Id">To be given back to apply exactly what this report says.</param>
/// <param name="ExpiresUtc">After this, a new preview is needed.</param>
/// <param name="Applied">False for a preview: nothing has been changed.</param>
/// <param name="Backup">Once applied: where the databases of the modules were copied before.</param>
public sealed record JellyfishImportReport(Guid Id, DateTime ExpiresUtc, bool Applied, IReadOnlyList<JellyfishImportSection> Sections, string? Backup = null);

/// <param name="Source">radarr, sonarr, prowlarr or seerr.</param>
/// <param name="Schema">Version of the database that was read.</param>
/// <param name="Problem">Why nothing of this program can be imported (a code of ImportReason), or null.</param>
/// <param name="Totals">How many items by kind and outcome, such as movie: {new: 12}.</param>
public sealed record JellyfishImportSection(
    string Source,
    string? Schema,
    string? Problem,
    string? Detail,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Totals,
    IReadOnlyList<JellyfishImportItem> Items);

/// <param name="Outcome">In a preview: new, present or skipped. Once applied: imported, present, skipped or failed.</param>
/// <param name="Reasons">Codes of ImportReason: why it is skipped, or what to know about it.</param>
public sealed record JellyfishImportItem(string Kind, string Name, string? Detail, string Outcome, IReadOnlyList<string> Reasons);

/// <summary>The codes of the report, explained in docs/decisioni/0007. The interface translates them.</summary>
public static class ImportReason
{
    // Of a whole program.
    public const string ModuleOff = "module-off";
    public const string SourceNotFound = "source-not-found";
    public const string Unreadable = "unreadable";
    public const string Damaged = "damaged";
    public const string UnknownSchema = "unknown-schema";
    public const string Postgres = "postgres";

    // Of an item that is left out.
    public const string Unsupported = "unsupported";
    public const string FromTracker = "from-tracker";
    public const string InvalidSettings = "invalid-settings";
    public const string OneClient = "one-client";
    public const string FolderNotFound = "folder-not-found";
    public const string InvalidData = "invalid-data";
    public const string UserNotLinked = "user-not-linked";
    public const string UserNotFound = "user-not-found";
    public const string Administrator = "administrator";
    public const string FourK = "4k";
    public const string TitleUnknown = "title-unknown";

    public const string NotValid = "not-valid";
    public const string DuplicateName = "duplicate-name";
    public const string TooMany = "too-many";
    public const string SettingsKept = "settings-kept";
    public const string TitleNotHere = "title-not-here";

    // To know about an item that is imported.
    public const string Overwrites = "overwrites";
    public const string TagsNotOnTitles = "tags-not-on-titles";
    public const string FileMissing = "file-missing";
    public const string FirstProfile = "first-profile";
    public const string ClientOff = "client-off";
    public const string ClientOn = "client-on";
    public const string SameCategory = "same-category";
    public const string RightsReduced = "rights-reduced";
    public const string WholePeriod = "whole-period";
    public const string WasFailed = "was-failed";
}

/// <summary>What will be done with one item. Run is null when there is nothing to do; false means "already there".</summary>
internal sealed record ImportStep(string Kind, string Name, string? Detail, string Outcome, IReadOnlyList<string> Reasons, Func<bool>? Run)
{
    public const string New = "new";
    public const string Present = "present";
    public const string Skipped = "skipped";
    public const string Imported = "imported";
    public const string Failed = "failed";

    public static ImportStep Add(string kind, string name, string? detail, Func<bool> run, params IReadOnlyList<string> reasons)
        => new(kind, name, detail, New, reasons, run);

    public static ImportStep Skip(string kind, string name, string? detail, params IReadOnlyList<string> reasons)
        => new(kind, name, detail, Skipped, reasons, null);

    public static ImportStep Known(string kind, string name, string? detail) => new(kind, name, detail, Present, [], null);

    public JellyfishImportItem ToItem() => new(Kind, Name, Detail, Outcome, Reasons);
}

internal sealed record ImportPart(string Source, string? Schema, string? Problem, string? Detail, IReadOnlyList<ImportStep> Steps)
{
    public const string TitleProfile = "title-profile";
    public const string Telegram = "telegram";
    public const string TelegramUser = "telegram-user";
    public const string Region = "region";
    public const string Row = "row";
    public const string Watchlist = "watchlist";

    // How many, never which.
    private static readonly string[] Counted = [TitleProfile, Telegram, TelegramUser, Region, Row, Watchlist];

    public JellyfishImportSection ToSection()
        => new(
            Source,
            Schema,
            Problem,
            Detail,
            Steps.GroupBy(s => s.Kind).ToDictionary(
                k => k.Key,
                IReadOnlyDictionary<string, int> (k) => k.GroupBy(s => s.Outcome).ToDictionary(o => o.Key, o => o.Count())),
            [
                .. Steps.Where(s => !Counted.Contains(s.Kind)).Select(s => s.ToItem()),

                .. Steps.Where(s => Counted.Contains(s.Kind))
                    .GroupBy(s => (s.Kind, s.Name, s.Outcome, Reasons: string.Join(',', s.Reasons)))
                    .Select(g => g.First().ToItem() with { Detail = g.Count().ToString(CultureInfo.InvariantCulture) })
            ]);
}
