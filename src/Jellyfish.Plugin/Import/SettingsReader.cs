using System.Globalization;
using System.Text.Json;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>Reads the settings of a Radarr or a Sonarr (docs/decisioni/0009). The engine says what each one would change.</summary>
internal static class SettingsReader
{
    private const string Profile = "profile";

    /// <param name="overwrite">False leaves the settings that are already here as they are, and only adds the others.</param>
    public static List<ImportStep> Read(ImportSource source, ILibrarySettings settings, ImportPaths paths, bool overwrite)
    {
        // The formats first, because the profiles give them a score.
        var steps = new List<ImportStep>();
        var formats = source.Query(
            "SELECT Id, Name, Specifications, IncludeCustomFormatWhenRenaming FROM CustomFormats ORDER BY Id",
            r => (Id: r.Number("Id"), Format: new JellyfishImportedFormat(r.Text("Name") ?? string.Empty, r.Flag("IncludeCustomFormatWhenRenaming"), r.Text("Specifications") ?? "[]")));
        var formatSteps = formats.ConvertAll(f => Step("format", f.Format.Name, apply => settings.ImportFormat(f.Format, apply), overwrite));
        steps.AddRange(formatSteps);

        // Sonarr 5 keeps the sizes in the profiles; before, and in Radarr, they are with the definitions.
        var hasSizes = source.HasColumn("QualityDefinitions", "MinSize");
        var definitions = source.Query(
            $"SELECT Quality, Title, {(hasSizes ? "MinSize, PreferredSize, MaxSize" : "NULL AS MinSize, NULL AS PreferredSize, NULL AS MaxSize")} FROM QualityDefinitions ORDER BY Quality",
            r => new JellyfishImportedDefinition(
                r.Number("Quality"), r.Text("Title"), hasSizes ? new JellyfishSizes(r.Real("MinSize"), r.Real("PreferredSize"), r.Real("MaxSize")) : null));
        steps.AddRange(definitions.Select(d => Step(
            "definition", d.Title ?? d.Quality.ToString(CultureInfo.InvariantCulture), apply => settings.ImportDefinition(d, apply), overwrite)));

        var sizes = !hasSizes ? null : definitions.GroupBy(d => d.Quality).ToDictionary(d => d.Key, d => d.First().Sizes);

        // A format that is refused will not be there to give its score.
        var names = formats.Where((_, i) => !formatSteps[i].Reasons.Contains(ImportReason.NotValid)).ToDictionary(f => f.Id, f => f.Format.Name);
        var language = source.HasColumn("QualityProfiles", "Language") ? "Language" : "NULL AS Language";
        var minimum = source.HasColumn("QualityProfiles", "MinUpgradeFormatScore") ? "MinUpgradeFormatScore" : "1 AS MinUpgradeFormatScore";
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in source.Query(
            $"SELECT Name, Cutoff, Items, FormatItems, MinFormatScore, CutoffFormatScore, UpgradeAllowed, {minimum}, {language} FROM QualityProfiles ORDER BY Id",
            r => new JellyfishImportedProfile(
                r.Text("Name") ?? string.Empty, r.Flag("UpgradeAllowed"), r.Number("Cutoff"), r.Number("MinFormatScore"), r.Number("CutoffFormatScore"), r.Number("MinUpgradeFormatScore"),
                r.OptionalNumber("Language"), Items(ArrReader.Parse(r.Text("Items")), sizes), Scores(ArrReader.Parse(r.Text("FormatItems")), names))))
        {
            // The titles find their profile by its name.
            steps.Add(known.Add(profile.Name)
                ? Step(Profile, profile.Name, apply => settings.ImportProfile(profile, apply), overwrite, ImportReason.FirstProfile)
                : ImportStep.Skip(Profile, profile.Name, null, ImportReason.DuplicateName));
        }

        steps.AddRange(ValueSteps(source, settings, paths, overwrite));
        steps.AddRange(DelaySteps(source, settings, overwrite));
        return steps;
    }

    /// <summary>The profile that each title had, for those already here.</summary>
    /// <param name="settings">The engine, that knows the titles and the profiles of now.</param>
    /// <param name="planned">The steps of Read: the profiles they add will be there.</param>
    public static List<ImportStep> Titles(ImportSource source, ILibrarySettings settings, bool isMovie, IReadOnlyList<ImportStep> planned)
    {
        var titles = settings.GetTitleProfiles().GroupBy(t => t.ExternalId).ToDictionary(t => t.Key, t => t.First());
        var current = Profiles(settings);
        var names = current.ToDictionary(p => p.Id, p => p.Name);
        var available = current.Select(p => p.Name)
            .Concat(planned.Where(s => s.Kind == Profile && s.Run is not null).Select(s => s.Name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Read again once the profiles have been added.
        var ids = new Lazy<Dictionary<string, int>>(() => Profiles(settings).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p.Key, p => p.First().Id, StringComparer.OrdinalIgnoreCase));

        return source.Query(
            isMovie
                ? "SELECT d.TmdbId AS Title, p.Name AS Profile FROM Movies m JOIN MovieMetadata d ON d.Id = m.MovieMetadataId LEFT JOIN QualityProfiles p ON p.Id = m.QualityProfileId"
                : "SELECT s.TvdbId AS Title, p.Name AS Profile FROM Series s LEFT JOIN QualityProfiles p ON p.Id = s.QualityProfileId",
            r => (Title: r.Number("Title"), Profile: r.Text("Profile"))).ConvertAll(old =>
            {
                if (!titles.TryGetValue(old.Title, out var title))
                {
                    return ImportStep.Skip(ImportPart.TitleProfile, string.Empty, null, ImportReason.TitleNotHere);
                }

                var now = names.GetValueOrDefault(title.ProfileId) ?? "?";
                return old.Profile is not { } wanted || !available.Contains(wanted) ? ImportStep.Skip(ImportPart.TitleProfile, old.Profile ?? string.Empty, null, ImportReason.InvalidData)
                    : string.Equals(now, wanted, StringComparison.OrdinalIgnoreCase) ? ImportStep.Known(ImportPart.TitleProfile, wanted, null)
                    : ImportStep.Add(ImportPart.TitleProfile, $"{now} → {wanted}", null, () => settings.SetTitleProfile(ids.Value[wanted], [title.Id]) > 0, ImportReason.Overwrites);
            });
    }

    private static List<(int Id, string Name)> Profiles(ILibrarySettings settings)
    {
        using var json = JsonDocument.Parse(settings.Get(JellyfishSettingsKind.Profiles));
        return json.RootElement.EnumerateArray().Select(p => (p.GetProperty("id").GetInt32(), ArrReader.Text(p, "name") ?? string.Empty)).ToList();
    }

    private static ImportStep Step(string kind, string name, Func<bool, JellyfishSettingsChange> import, bool overwrite, params string[] whenRefused)
    {
        var change = import(false);
        var fields = change.Fields.Count == 0 ? null : string.Join(", ", change.Fields);
        return change.Change switch
        {
            JellyfishChange.None => ImportStep.Known(kind, name, null),
            JellyfishChange.Refused => ImportStep.Skip(kind, name, fields, [ImportReason.NotValid, .. whenRefused]),
            JellyfishChange.Replace when !overwrite => ImportStep.Skip(kind, name, fields, ImportReason.SettingsKept),
            _ => ImportStep.Add(kind, name, fields, Run, change.Change == JellyfishChange.Replace ? [ImportReason.Overwrites] : [])
        };

        bool Run()
        {
            var done = import(true).Change;
            return done == JellyfishChange.Refused ? throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Refused by the engine") : done != JellyfishChange.None;
        }
    }

    private static IEnumerable<ImportStep> ValueSteps(ImportSource source, ILibrarySettings settings, ImportPaths paths, bool overwrite)
    {
        // The columns are not the same in every version: the engine takes those it knows.
        var columns = source.Query("SELECT name AS Name FROM pragma_table_info('NamingConfig')", r => r.Text("Name") ?? string.Empty);
        foreach (var naming in source.Query("SELECT * FROM NamingConfig ORDER BY Id LIMIT 1", r => columns.Where(c => r.Text(c) is not null).ToDictionary(c => c, c => r.Text(c)!)))
        {
            yield return Step("naming", string.Empty, apply => settings.ImportValues(JellyfishSettingsKind.Naming, naming, apply), overwrite);
        }

        // The table holds only what was changed by someone, and also what is not of this page: the engine leaves that out.
        var files = source.Query("SELECT Key, Value FROM Config", r => (Key: r.Text("Key") ?? string.Empty, Value: r.Text("Value") ?? string.Empty))
            .GroupBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(v => v.Key, v => v.First().Value, StringComparer.OrdinalIgnoreCase);
        if (files.Remove("RecycleBin", out var bin) && !string.IsNullOrWhiteSpace(bin))
        {
            if (paths.Find(bin) is { } here && Directory.Exists(here))
            {
                files["RecycleBin"] = here;
            }
            else
            {
                yield return ImportStep.Skip("files", "RecycleBin", bin, ImportReason.FolderNotFound);
            }
        }

        if (files.TryGetValue("UseScriptImport", out var script) && script.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            yield return ImportStep.Skip("files", "UseScriptImport", null, ImportReason.Unsupported);
        }

        yield return Step("files", string.Empty, apply => settings.ImportValues(JellyfishSettingsKind.Files, files, apply), overwrite);
    }

    private static IEnumerable<ImportStep> DelaySteps(ImportSource source, ILibrarySettings settings, bool overwrite)
    {
        var labels = source.Query("SELECT Id, Label FROM Tags", r => (Id: r.Number("Id"), Label: r.Text("Label") ?? string.Empty)).ToDictionary(t => t.Id, t => t.Label);
        foreach (var (id, delay) in source.Query(
            """
            SELECT Id, EnableUsenet, EnableTorrent, PreferredProtocol, UsenetDelay, TorrentDelay, BypassIfHighestQuality, BypassIfAboveCustomFormatScore, MinimumCustomFormatScore, Tags
            FROM DelayProfiles ORDER BY Id = 1 DESC, "Order"
            """,
            r => (r.Number("Id"), new JellyfishImportedDelay(
                r.Flag("EnableUsenet"), r.Flag("EnableTorrent"), r.Number("PreferredProtocol"), r.Number("UsenetDelay"), r.Number("TorrentDelay"), r.Flag("BypassIfHighestQuality"),
                r.Flag("BypassIfAboveCustomFormatScore"), r.Number("MinimumCustomFormatScore"),
                ArrReader.Numbers(r.Text("Tags")).Select(labels.GetValueOrDefault).OfType<string>().Where(l => l.Length > 0).ToList()))))
        {
            var name = string.Join(", ", delay.Tags);
            if (id != 1 && delay.Tags.Count == 0)
            {
                yield return ImportStep.Skip("delay", name, null, ImportReason.InvalidData);
                continue;
            }

            var step = Step("delay", name, apply => settings.ImportDelay(delay, apply), overwrite);
            yield return delay.Tags.Count == 0 ? step : step with { Reasons = [.. step.Reasons, ImportReason.TagsNotOnTitles] };
        }
    }

    /// <param name="sizes">By quality; null when they are written in the profile itself.</param>
    private static List<JellyfishImportedQuality> Items(JsonElement? json, Dictionary<int, JellyfishSizes?>? sizes)
        => json is { ValueKind: JsonValueKind.Array } items
            ? items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object).Select(i =>
            {
                var quality = ArrReader.Number(i, "quality");
                return new JellyfishImportedQuality(
                    quality,
                    ArrReader.Number(i, "id") ?? 0,
                    ArrReader.Text(i, "name"),
                    i.TryGetProperty("allowed", out var allowed) && allowed.ValueKind == JsonValueKind.True,
                    sizes is null ? new JellyfishSizes(Real(i, "minSize"), Real(i, "preferredSize"), Real(i, "maxSize")) : quality is { } q ? sizes.GetValueOrDefault(q) : null,
                    Items(i.TryGetProperty("items", out var inner) ? inner : null, sizes));
            }).ToList()
            : [];

    private static Dictionary<string, int> Scores(JsonElement? json, Dictionary<int, string> names)
    {
        var scores = new Dictionary<string, int>(StringComparer.Ordinal);
        if (json is { ValueKind: JsonValueKind.Array } items)
        {
            foreach (var item in items.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.Object))
            {
                if (ArrReader.Number(item, "format") is { } format && names.TryGetValue(format, out var name))
                {
                    scores[name] = ArrReader.Number(item, "score") ?? 0;
                }
            }
        }

        return scores;
    }

    private static double? Real(JsonElement json, string name)
        => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
