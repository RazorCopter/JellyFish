using System.Globalization;
using System.Text.Json;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>Reads the databases of Radarr, Sonarr and Prowlarr into what the engines can add, and says what cannot come along.</summary>
internal static class ArrReader
{
    public const string FlareSolverrTag = "flaresolverr";

    // The versions whose tables used here were compared with the migrations of the original projects.
    private static readonly int[] RadarrSchemas = [243, 244, 245];
    private static readonly int[] SonarrSchemas = [217, 218, 219, 220, 221, 223, 224, 225, 226, 227, 230, 231, 232, 233, 234, 236, 237, 240, 241];
    private static readonly int[] ProwlarrSchemas = [44];

    /// <summary>Titles read from the sources, to give a name to the requests: Seerr does not store any.</summary>
    public sealed class Names
    {
        public Dictionary<int, (string Title, int Year)> Movies { get; } = [];

        public Dictionary<int, (string Title, int Year)> Series { get; } = [];

        /// <summary>Gets the TVDB ids by TMDB id.</summary>
        public Dictionary<int, int> SeriesIds { get; } = [];
    }

    /// <param name="movies">Null when the module is off: the names are read all the same.</param>
    public static ImportPart Movies(ImportSource source, IMovieEngine? movies, ImportPaths paths, Names names, Action<string> prefer)
    {
        var schema = Schema(source, RadarrSchemas, "Movies", "MovieMetadata", "MovieFiles");
        var read = source.Query(
            """
            SELECT m.Path, m.Monitored, m.Added, m.MinimumAvailability, p.Name AS Profile, d.TmdbId, d.ImdbId, d.Title, d.OriginalTitle, d.OriginalLanguage,
                d.Status, d.Year, d.Runtime, d.InCinemas, d.PhysicalRelease, d.DigitalRelease, d.Overview,
                f.Id AS FileId, 0 AS SeasonNumber, f.RelativePath, f.Size, f.DateAdded, f.Quality, f.Languages, f.SceneName, f.ReleaseGroup, f.OriginalFilePath, f.Edition
            FROM Movies m JOIN MovieMetadata d ON d.Id = m.MovieMetadataId
            LEFT JOIN MovieFiles f ON f.Id = m.MovieFileId LEFT JOIN QualityProfiles p ON p.Id = m.QualityProfileId
            ORDER BY d.SortTitle, d.Title
            """,
            r => new JellyfishImportedMovie(
                r.Number("TmdbId"), r.Text("ImdbId"), r.Text("Title") ?? string.Empty, r.Text("OriginalTitle"), r.Number("OriginalLanguage"), r.Number("Year"), r.Number("Runtime"),
                r.Number("Status"), r.Date("InCinemas"), r.Date("PhysicalRelease"), r.Date("DigitalRelease"), r.Text("Overview"), r.Number("MinimumAvailability"),
                r.Flag("Monitored"), r.Text("Path") ?? string.Empty, r.Text("Profile"), r.Date("Added"), r.OptionalNumber("FileId") is null ? null : ToFile(r, r.Text("Edition"))));
        foreach (var movie in read.Where(m => m.TmdbId > 0 && m.Title.Length > 0))
        {
            names.Movies[movie.TmdbId] = (movie.Title, movie.Year);
        }

        if (movies is null)
        {
            return new ImportPart("radarr", schema, ImportReason.ModuleOff, null, []);
        }

        var state = movies.GetImportState();
        var folders = Folders(source, paths);
        var steps = FolderSteps(folders, state, movies, read.Select(m => paths.Find(m.Path)), prefer);
        steps.AddRange(ClientSteps(source, movies, paths, state, "movieCategory"));
        steps.AddRange(SettingsReader.Read(source, movies.Settings, paths, state.Titles.Count == 0));
        foreach (var movie in read)
        {
            var name = movie.Year > 0 ? $"{movie.Title} ({movie.Year})" : movie.Title;
            if (movie.TmdbId <= 0 || movie.Title.Length == 0)
            {
                steps.Add(ImportStep.Skip("movie", name, null, ImportReason.InvalidData));
            }
            else if (state.Titles.Contains(movie.TmdbId))
            {
                steps.Add(ImportStep.Known("movie", name, null));
            }
            else if (FindFolder(paths, folders, movie.Path) is not { } folder)
            {
                steps.Add(ImportStep.Skip("movie", name, movie.Path, ImportReason.FolderNotFound));
            }
            else
            {
                var file = FindFile(folder, movie.File);
                var isLost = movie.File is not null && file is null;
                var found = movie with { Path = folder, File = file, Monitored = movie.Monitored && !isLost };
                steps.Add(ImportStep.Add("movie", name, folder, () => movies.ImportMovie(found), isLost ? [ImportReason.FileMissing] : []));
            }
        }

        steps.AddRange(Others(source, "Indexers", "ImportLists", "Notifications", "ReleaseProfiles", "AutoTagging", "Collections"));
        return new ImportPart("radarr", schema, null, null, steps);
    }

    /// <param name="series">Null when the module is off: the names are read all the same.</param>
    public static ImportPart Series(ImportSource source, ISeriesEngine? series, ImportPaths paths, Names names, Action<string> prefer)
    {
        var schema = Schema(source, SonarrSchemas, "Series", "Episodes", "EpisodeFiles");
        var episodes = source.Query(
            """
            SELECT SeriesId, SeasonNumber, EpisodeNumber, TvdbId, Title, Overview, AirDate, AirDateUtc, AbsoluteEpisodeNumber,
                SceneSeasonNumber, SceneEpisodeNumber, SceneAbsoluteEpisodeNumber, Runtime, Monitored, EpisodeFileId
            FROM Episodes ORDER BY SeriesId, SeasonNumber, EpisodeNumber
            """,
            r => (Series: r.Number("SeriesId"), Episode: new JellyfishImportedEpisode(
                r.Number("SeasonNumber"), r.Number("EpisodeNumber"), r.Number("TvdbId"), r.Text("Title"), r.Text("Overview"), r.Text("AirDate"), r.Date("AirDateUtc"),
                r.OptionalNumber("AbsoluteEpisodeNumber"), r.OptionalNumber("SceneSeasonNumber"), r.OptionalNumber("SceneEpisodeNumber"), r.OptionalNumber("SceneAbsoluteEpisodeNumber"),
                r.Number("Runtime"), r.Flag("Monitored"), r.OptionalNumber("EpisodeFileId") is > 0 and var file ? file : null))).ToLookup(e => e.Series, e => e.Episode);
        var files = source.Query(
            "SELECT SeriesId, Id AS FileId, SeasonNumber, RelativePath, Size, DateAdded, Quality, Languages, SceneName, ReleaseGroup, OriginalFilePath FROM EpisodeFiles",
            r => (Series: r.Number("SeriesId"), File: ToFile(r, null))).ToLookup(f => f.Series, f => f.File);
        var read = source.Query(
            """
            SELECT s.Id, s.TvdbId, s.TmdbId, s.ImdbId, s.Title, s.TitleSlug, s.OriginalLanguage, s.Year, s.Runtime, s.Status, s.SeriesType, s.Overview, s.FirstAired,
                s.Monitored, s.MonitorNewItems, s.SeasonFolder, s.UseSceneNumbering, s.Path, s.Added, s.Seasons, p.Name AS Profile
            FROM Series s LEFT JOIN QualityProfiles p ON p.Id = s.QualityProfileId ORDER BY s.SortTitle, s.Title
            """,
            r => new JellyfishImportedSeries(
                r.Number("TvdbId"), r.Number("TmdbId"), r.Text("ImdbId"), r.Text("Title") ?? string.Empty, r.Text("TitleSlug"), r.Number("OriginalLanguage"), r.Number("Year"),
                r.Number("Runtime"), r.Number("Status"), r.Number("SeriesType"), r.Text("Overview"), r.Date("FirstAired"), r.Flag("Monitored"), r.Number("MonitorNewItems") == 0,
                r.Flag("SeasonFolder"), r.Flag("UseSceneNumbering"), r.Text("Path") ?? string.Empty, r.Text("Profile"), r.Date("Added"),
                Seasons(r.Text("Seasons"), episodes[r.Number("Id")]), [.. episodes[r.Number("Id")]], [.. files[r.Number("Id")]]));
        foreach (var show in read.Where(s => s.TvdbId > 0 && s.Title.Length > 0))
        {
            names.Series[show.TvdbId] = (show.Title, show.Year);
            if (show.TmdbId > 0)
            {
                names.SeriesIds[show.TmdbId] = show.TvdbId;
            }
        }

        if (series is null)
        {
            return new ImportPart("sonarr", schema, ImportReason.ModuleOff, null, []);
        }

        var state = series.GetImportState();
        var folders = Folders(source, paths);
        var steps = FolderSteps(folders, state, series, read.Select(s => paths.Find(s.Path)), prefer);
        steps.AddRange(ClientSteps(source, series, paths, state, "tvCategory"));
        steps.AddRange(SettingsReader.Read(source, series.Settings, paths, state.Titles.Count == 0));
        foreach (var show in read)
        {
            if (show.TvdbId <= 0 || show.Title.Length == 0)
            {
                steps.Add(ImportStep.Skip("series", show.Title, null, ImportReason.InvalidData));
            }
            else if (state.Titles.Contains(show.TvdbId))
            {
                steps.Add(ImportStep.Known("series", show.Title, null));
            }
            else if (FindFolder(paths, folders, show.Path) is not { } folder)
            {
                steps.Add(ImportStep.Skip("series", show.Title, show.Path, ImportReason.FolderNotFound));
            }
            else
            {
                var found = show.Files.Select(f => FindFile(folder, f)).OfType<JellyfishImportedFile>().ToDictionary(f => f.Id);
                var kept = show.Episodes.Select(e => e.FileId is not { } file || found.ContainsKey(file) ? e : e with { FileId = null, Monitored = false }).ToList();
                var lost = show.Episodes.Count(e => e.FileId is { } file && !found.ContainsKey(file));
                var complete = show with { Path = folder, Episodes = kept, Files = [.. found.Values] };
                steps.Add(ImportStep.Add(
                    "series",
                    show.Title,
                    lost == 0 ? folder : $"{folder}: {lost.ToString(CultureInfo.InvariantCulture)}",
                    () => series.ImportSeries(complete),
                    lost == 0 ? [] : [ImportReason.FileMissing]));
            }
        }

        steps.AddRange(Others(source, "Indexers", "ImportLists", "Notifications", "ReleaseProfiles", "AutoTagging"));
        return new ImportPart("sonarr", schema, null, null, steps);
    }

    /// <summary>Only the settings, and the profile of the titles that are already here.</summary>
    public static ImportPart Settings(ImportSource source, bool isMovie, ILibrarySettings? settings, ImportPaths paths)
    {
        var name = isMovie ? "radarr" : "sonarr";
        var schema = isMovie ? Schema(source, RadarrSchemas, "Movies", "MovieMetadata", "MovieFiles") : Schema(source, SonarrSchemas, "Series", "Episodes", "EpisodeFiles");
        if (settings is null)
        {
            return new ImportPart(name, schema, ImportReason.ModuleOff, null, []);
        }

        var steps = SettingsReader.Read(source, settings, paths, true);
        steps.AddRange(SettingsReader.Titles(source, settings, isMovie, steps));
        return new ImportPart(name, schema, null, null, steps);
    }

    public static ImportPart Tracker(ImportSource source, ITrackerEngine? tracker)
    {
        var schema = Schema(source, ProwlarrSchemas, "Indexers", "IndexerProxies", "Tags");
        if (tracker is null)
        {
            return new ImportPart("prowlarr", schema, ImportReason.ModuleOff, null, []);
        }

        var labels = source.Query("SELECT Id, Label FROM Tags", r => (Id: r.Number("Id"), Label: r.Text("Label") ?? string.Empty)).ToDictionary(t => t.Id, t => t.Label);
        var proxies = source.Query("SELECT Name, Implementation, ConfigContract, Settings, 1 AS Enable, 1 AS Priority, Tags FROM IndexerProxies ORDER BY Id", r => ToProvider(r, labels));

        // The module knows one tag for FlareSolverr: those used before for the same purpose become that one.
        var solver = proxies.Find(p => p.Implementation == "FlareSolverr");
        var solverTags = solver?.Tags.ToHashSet(StringComparer.Ordinal) ?? [];
        JellyfishImportedProvider Tagged(JellyfishImportedProvider provider)
            => provider.Tags.Any(solverTags.Contains) ? provider with { Tags = [.. provider.Tags.Where(t => !solverTags.Contains(t)).Append(FlareSolverrTag)] } : provider;

        var steps = new List<ImportStep>();
        foreach (var proxy in proxies)
        {
            var isExtra = proxy.Implementation == "FlareSolverr" && !ReferenceEquals(proxy, solver);
            steps.Add(isExtra ? ImportStep.Skip("proxy", proxy.Name, proxy.Implementation, ImportReason.OneClient) : ProviderStep(tracker, Tagged(proxy), "proxy"));
        }

        steps.AddRange(source.Query("SELECT Name, Implementation, ConfigContract, Settings, Enable, Priority, Tags FROM Indexers ORDER BY Name", r => ToProvider(r, labels))
            .Select(indexer => ProviderStep(tracker, Tagged(indexer), "indexer")));
        steps.AddRange(Others(source, "Applications", "DownloadClients", "Notifications"));
        return new ImportPart("prowlarr", schema, null, null, steps);
    }

    private static ImportStep ProviderStep(ITrackerEngine tracker, JellyfishImportedProvider provider, string kind)
    {
        var isProxy = kind == "proxy";
        return tracker.CheckProvider(provider, isProxy) switch
        {
            JellyfishImportCheck.New => ImportStep.Add(kind, provider.Name, provider.Implementation, () => tracker.ImportProvider(provider, isProxy)),
            JellyfishImportCheck.Present => ImportStep.Known(kind, provider.Name, provider.Implementation),
            JellyfishImportCheck.Invalid => ImportStep.Skip(kind, provider.Name, provider.Implementation, ImportReason.InvalidSettings),
            _ => ImportStep.Skip(kind, provider.Name, provider.Implementation, ImportReason.Unsupported)
        };
    }

    private static string Schema(ImportSource source, int[] known, params string[] tables)
    {
        if (!source.HasTable("VersionInfo") || !tables.All(source.HasTable))
        {
            throw new ImportSourceException(ImportReason.UnknownSchema);
        }

        var version = source.Query("SELECT MAX(Version) AS Latest FROM VersionInfo", r => r.Long("Latest"))[0] ?? 0;
        var text = version.ToString(CultureInfo.InvariantCulture);
        return known.Contains((int)Math.Clamp(version, 0, int.MaxValue)) ? text : throw new ImportSourceException(ImportReason.UnknownSchema, text);
    }

    /// <summary>The root folders of the source, with their place here when they exist.</summary>
    private static List<(string Path, string? Here)> Folders(ImportSource source, ImportPaths paths)
        => source.Query("SELECT Path FROM RootFolders ORDER BY Id", r => r.Text("Path") ?? string.Empty)
            .Select(p => (p, paths.Find(p) is { } here && Directory.Exists(here) ? here : null))
            .ToList();

    private static List<ImportStep> FolderSteps(List<(string Path, string? Here)> folders, JellyfishImportState state, IImportTarget target, IEnumerable<string?> titles, Action<string> prefer)
    {
        // New titles go where most of the old ones are.
        var used = titles.OfType<string>().ToList();
        if (folders.Select(f => f.Here).OfType<string>().OrderByDescending(f => used.Count(t => ImportPaths.IsUnder(f, t))).FirstOrDefault() is { } first)
        {
            prefer(first);
        }

        return folders.ConvertAll(f => f.Here is not { } here ? ImportStep.Skip("folder", f.Path, null, ImportReason.FolderNotFound)
            : state.RootFolders.Any(r => ImportPaths.IsSame(r, here)) ? ImportStep.Known("folder", f.Path, here)
            : ImportStep.Add("folder", f.Path, here, () => target.ImportRootFolder(here)));
    }

    /// <summary>A title may have no folder yet, but the folder that will hold it must be there: else the path is wrong.</summary>
    private static string? FindFolder(ImportPaths paths, List<(string Path, string? Here)> roots, string path)
        => paths.Find(path) is { } here
            && (roots.Exists(r => r.Here is { } root && ImportPaths.IsUnder(root, here)) || (Path.GetDirectoryName(here) is { } parent && Directory.Exists(parent)))
                ? here
                : null;

    private static JellyfishImportedFile? FindFile(string folder, JellyfishImportedFile? file)
        => file is not null && ImportPaths.Inside(folder, file.RelativePath) is { } path && File.Exists(path)
            ? file with { RelativePath = ImportPaths.Local(file.RelativePath) }
            : null;

    private static List<ImportStep> ClientSteps(ImportSource source, IImportTarget target, ImportPaths paths, JellyfishImportState state, string category)
    {
        var steps = new List<ImportStep>();
        JellyfishImportedProvider? chosen = null;
        var clients = source.Query(
            "SELECT Name, Implementation, ConfigContract, Settings, Enable, Priority, NULL AS Tags FROM DownloadClients ORDER BY Enable DESC, Priority, Id",
            r => ToProvider(r, []));
        foreach (var client in clients)
        {
            var (host, port, label) = Describe(client.Settings, category);
            var detail = $"{client.Implementation} {host}:{port} {label}".TrimEnd();
            var check = target.CheckDownloadClient(client);
            if (check is JellyfishImportCheck.New or JellyfishImportCheck.Present && chosen is not null)
            {
                steps.Add(ImportStep.Skip("client", client.Name, detail, ImportReason.OneClient));
                continue;
            }

            switch (check)
            {
                case JellyfishImportCheck.New:
                    chosen = client;
                    steps.Add(ImportStep.Add("client", client.Name, detail, () => target.ImportDownloadClient(client), ImportReason.ClientOff));
                    break;
                case JellyfishImportCheck.Present:
                    chosen = client;
                    steps.Add(ImportStep.Known("client", client.Name, detail) with { Reasons = state.IsDownloading ? [ImportReason.ClientOn] : [ImportReason.ClientOff] });
                    break;
                default:
                    steps.Add(ImportStep.Skip("client", client.Name, detail, check == JellyfishImportCheck.Invalid ? ImportReason.InvalidSettings : ImportReason.Unsupported));
                    break;
            }
        }

        if (chosen is null)
        {
            return steps;
        }

        // Where the files of the client are: as the old program knew, and as the administrator says.
        var server = Describe(chosen.Settings, category).Host;
        var stored = source.Query("SELECT Host, RemotePath, LocalPath FROM RemotePathMappings ORDER BY Id", r => (Host: r.Text("Host") ?? string.Empty, Remote: r.Text("RemotePath") ?? string.Empty, Local: r.Text("LocalPath")))
            .Where(m => string.Equals(m.Host, server, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var wanted = stored.Select(m => (m.Remote, Local: paths.Find(m.Local)))
            .Concat(paths.Changes.Where(c => !stored.Exists(m => Clean(m.Remote) == Clean(c.RemotePath))).Select(c => (Remote: c.RemotePath, Local: (string?)c.LocalPath)));
        foreach (var (remote, local) in wanted)
        {
            steps.Add(local is null || !Directory.Exists(local) ? ImportStep.Skip("mapping", remote, null, ImportReason.FolderNotFound)
                : state.PathMappings[server].Any(m => Clean(m.RemotePath) == Clean(remote)) ? ImportStep.Known("mapping", remote, local)
                : ImportStep.Add("mapping", remote, local, () => target.ImportPathMapping(server, new JellyfishPathMapping(remote, local))));
        }

        return steps;
    }

    private static string Clean(string path) => path.Trim().TrimEnd('/', '\\');

    /// <summary>What stays behind is said, with how many there are.</summary>
    private static IEnumerable<ImportStep> Others(ImportSource source, params string[] tables)
        => tables.Select(t => (Table: t, Count: source.Count(t))).Where(t => t.Count > 0).Select(t => ImportStep.Skip(
            "other",
            t.Table,
            t.Count.ToString(CultureInfo.InvariantCulture),
            t.Table == "Indexers" ? ImportReason.FromTracker : ImportReason.Unsupported));

    private static JellyfishImportedProvider ToProvider(ImportRow row, Dictionary<int, string> labels)
        => new(
            row.Text("Name") ?? string.Empty,
            row.Text("Implementation") ?? string.Empty,
            row.Text("ConfigContract") ?? string.Empty,
            row.Text("Settings") ?? string.Empty,
            row.Flag("Enable"),
            row.Number("Priority"),
            Numbers(row.Text("Tags")).Select(labels.GetValueOrDefault).OfType<string>().Where(l => l.Length > 0).ToList());

    private static JellyfishImportedFile ToFile(ImportRow row, string? edition)
    {
        var (quality, version, real, isRepack) = (0, 1, 0, false);
        if (Parse(row.Text("Quality")) is { ValueKind: JsonValueKind.Object } json)
        {
            quality = Number(json, "quality") ?? 0;
            if (json.TryGetProperty("revision", out var revision) && revision.ValueKind == JsonValueKind.Object)
            {
                version = Number(revision, "version") ?? 1;
                real = Number(revision, "real") ?? 0;
                isRepack = revision.TryGetProperty("isRepack", out var repack) && repack.ValueKind == JsonValueKind.True;
            }
        }

        return new JellyfishImportedFile(
            row.Number("FileId"),
            row.Number("SeasonNumber"),
            row.Text("RelativePath") ?? string.Empty,
            row.Long("Size") ?? 0,
            row.Date("DateAdded") ?? DateTime.UtcNow,
            quality,
            version,
            real,
            isRepack,
            Numbers(row.Text("Languages")),
            row.Text("SceneName"),
            row.Text("ReleaseGroup"),
            row.Text("OriginalFilePath"),
            edition);
    }

    private static List<JellyfishImportedSeason> Seasons(string? text, IEnumerable<JellyfishImportedEpisode> episodes)
    {
        var seasons = new Dictionary<int, bool>();
        if (Parse(text) is { ValueKind: JsonValueKind.Array } json)
        {
            foreach (var season in json.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object))
            {
                if (Number(season, "seasonNumber") is { } number)
                {
                    seasons[number] = season.TryGetProperty("monitored", out var monitored) && monitored.ValueKind == JsonValueKind.True;
                }
            }
        }

        foreach (var number in episodes.Select(e => e.Season))
        {
            seasons.TryAdd(number, false);
        }

        return seasons.OrderBy(s => s.Key).Select(s => new JellyfishImportedSeason(s.Key, s.Value)).ToList();
    }

    /// <summary>Only what is not secret.</summary>
    private static (string Host, int Port, string? Category) Describe(string settings, string category)
    {
        if (Parse(settings) is not { ValueKind: JsonValueKind.Object } json)
        {
            return (string.Empty, 0, null);
        }

        // Someone may have written credentials in front of the host.
        var host = (Text(json, "host") ?? string.Empty).Split('@')[^1];
        return (host, Number(json, "port") ?? 0, Text(json, category));
    }

    public static string? Category(ImportSource source, string category)
        => source.Query("SELECT Settings FROM DownloadClients WHERE Implementation = 'QBittorrent' ORDER BY Enable DESC, Priority, Id LIMIT 1", r => r.Text("Settings"))
            .Select(s => Describe(s ?? string.Empty, category).Category)
            .FirstOrDefault();

    public static List<int> Numbers(string? text)
        => Parse(text) is { ValueKind: JsonValueKind.Array } json
            ? json.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out _)).Select(n => n.GetInt32()).ToList()
            : [];

    public static JsonElement? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static int? Number(JsonElement json, string name)
        => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    public static string? Text(JsonElement json, string name)
        => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
