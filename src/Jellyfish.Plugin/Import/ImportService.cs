using System.Globalization;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfish.Contracts;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Import of a previous installation (docs/decisioni/0007), in two steps: a preview that changes nothing, and its
/// application, on request. Applying only adds what is missing: it can be repeated.
/// </summary>
public sealed class ImportService : IDisposable
{
    private const int MaxServiceFailures = 3;
    private static readonly TimeSpan PlanLifetime = TimeSpan.FromMinutes(30);

    private readonly EngineManager _engines;
    private readonly RequestService _requests;
    private readonly IUserManager _users;
    private readonly Preferences _preferences;
    private readonly DiscoverService _discover;
    private readonly ILogger<ImportService> _logger;
    private readonly string _dataFolder;
    private readonly string _workFolder;

    // Not only of this service: after a restart from the interface the one before may still be ending its work.
    private readonly SemaphoreSlim _running;
    private readonly Timer _expiry;

    // It holds the passwords of the old settings: it is forgotten once applied, or after its lifetime.
    private Plan? _plan;
    private JellyfishImportReport? _last;

    public ImportService(EngineManager engines, RequestService requests, IUserManager users, Preferences preferences, DiscoverService discover, IApplicationPaths paths, ILogger<ImportService> logger)
    {
        _engines = engines;
        _requests = requests;
        _users = users;
        _preferences = preferences;
        _discover = discover;
        _logger = logger;
        _dataFolder = Path.Combine(paths.DataPath, "jellyfish");
        _workFolder = Path.Combine(_dataFolder, "import-tmp");
        _running = ProcessWide.Gate("Jellyfish.Import." + _dataFolder);
        _expiry = new Timer(_ => Expire());
        if (!_running.Wait(0))
        {
            // They are not remains: the preview of the server before is reading them, and deletes them when it ends.
            return;
        }

        try
        {
            // What a crash left behind holds the passwords of the old programs.
            ImportSource.Delete(_workFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Remains of an interrupted import not deleted: {Error}", e.GetType().Name);
        }
        finally
        {
            _running.Release();
        }
    }

    /// <summary>Gets the result of the last application since the server started: it is there even if the browser went away meanwhile.</summary>
    public JellyfishImportReport? Last => _last;

    public async Task<JellyfishImportReport> PreviewAsync(JellyfishImportDraft draft, CancellationToken cancellationToken)
    {
        await using var _ = await EnterAsync().ConfigureAwait(false);
        _plan = null;
        var paths = new ImportPaths(draft.PathMappings ?? []);
        foreach (var folder in new[] { draft.RadarrFolder, draft.SonarrFolder, draft.ProwlarrFolder, draft.SeerrFolder })
        {
            if (!string.IsNullOrWhiteSpace(folder) && !Path.IsPathFullyQualified(folder))
            {
                throw new JellyfishEngineException(JellyfishError.InvalidRequest, "A full folder path is needed");
            }

            if (!string.IsNullOrWhiteSpace(folder) && IsOwn(folder))
            {
                throw new JellyfishEngineException(JellyfishError.InvalidRequest, "This is the folder of a module of Jellyfish, not of a previous program");
            }
        }

        try
        {
            ImportSource.Delete(_workFolder);
            var names = new ArrReader.Names();
            var preferred = new List<Action>();
            var parts = new List<ImportPart>();
            string? movieCategory = null, seriesCategory = null;
            if (draft.SettingsOnly || draft.DiscoveryOnly)
            {
                if (draft.SettingsOnly)
                {
                    ReadArr(parts, draft.RadarrFolder, "radarr", source => ArrReader.Settings(source, true, _engines.Movies.Running?.Settings, paths));
                    ReadArr(parts, draft.SonarrFolder, "sonarr", source => ArrReader.Settings(source, false, _engines.Series.Running?.Settings, paths));
                }

                if (draft.DiscoveryOnly && !string.IsNullOrWhiteSpace(draft.SeerrFolder))
                {
                    parts.Add(await ReadSeerrAsync(draft.SeerrFolder, null, cancellationToken).ConfigureAwait(false));
                }

                return Keep(parts, preferred);
            }

            // The tracker first: the others search through it.
            ReadArr(parts, draft.ProwlarrFolder, "prowlarr", source => ArrReader.Tracker(source, _engines.Tracker.Running));
            ReadArr(parts, draft.RadarrFolder, "radarr", source =>
            {
                movieCategory = ArrReader.Category(source, "movieCategory");
                return ArrReader.Movies(source, _engines.Movies.Running, paths, names, folder => preferred.Add(() => Prefer(folder, true)));
            });
            ReadArr(parts, draft.SonarrFolder, "sonarr", source =>
            {
                seriesCategory = ArrReader.Category(source, "tvCategory");
                return ArrReader.Series(source, _engines.Series.Running, paths, names, folder => preferred.Add(() => Prefer(folder, false)));
            });
            if (movieCategory is not null && string.Equals(movieCategory.Trim(), seriesCategory?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                // Each module would take the downloads of the other: the settings page refuses to save them like this.
                parts = parts.ConvertAll(p => p with { Steps = [.. p.Steps.Select(s => s.Kind == "client" && s.Outcome != ImportStep.Skipped ? s with { Reasons = [.. s.Reasons, ImportReason.SameCategory] } : s)] });
            }

            if (!string.IsNullOrWhiteSpace(draft.SeerrFolder))
            {
                parts.Add(await ReadSeerrAsync(draft.SeerrFolder, names, cancellationToken).ConfigureAwait(false));
            }

            return Keep(parts, preferred);
        }
        finally
        {
            ImportSource.Delete(_workFolder);
        }
    }

    /// <summary>Does what the preview said. Once started it goes on to the end, whatever the caller does, unless the modules are closed.</summary>
    public async Task<JellyfishImportReport> ApplyAsync(Guid id)
    {
        await using var _ = await EnterAsync().ConfigureAwait(false);
        if (_plan is not { } plan || plan.Id != id || plan.ExpiresUtc < DateTime.UtcNow)
        {
            throw new JellyfishRequestException(StatusCodes.Status409Conflict, "This preview is no longer valid: make a new one");
        }

        _plan = null;
        return await Task.Run(async () =>
        {
            var backup = await Backup().ConfigureAwait(false);
            var done = plan.Parts.Select(p => p with { Steps = [.. p.Steps.Select(Run)] }).ToList();
            plan.Preferred.ForEach(p => p());
            Settings.Current?.Save();
            Log("Import applied", done);
            _last = (plan with { Parts = done }).ToReport(true) with { Backup = backup };
            return _last;
        }).ConfigureAwait(false);
    }

    /// <summary>Forgets the preview whose time is over: not one made while the timer was firing.</summary>
    private void Expire()
    {
        if (_plan is { } plan && plan.ExpiresUtc <= DateTime.UtcNow.AddSeconds(1))
        {
            Interlocked.CompareExchange(ref _plan, null, plan);
        }
    }

    public void Dispose() => _expiry.Dispose();

    private JellyfishImportReport Keep(List<ImportPart> parts, List<Action> preferred)
    {
        if (parts.Count == 0)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "No folder to import from");
        }

        var plan = new Plan(Guid.NewGuid(), DateTime.UtcNow + PlanLifetime, parts, preferred);
        _plan = plan;
        _expiry.Change(PlanLifetime, Timeout.InfiniteTimeSpan);
        Log("Import preview", parts);
        return plan.ToReport(false);
    }

    /// <summary>Copies the databases of the modules, which hold their settings and passwords, before changing them. Returns the folder.</summary>
    private async Task<string> Backup()
    {
        const string Format = "yyyyMMdd-HHmmss-fff";
        const string PartSuffix = ".parte";
        var all = Path.Combine(_dataFolder, "import-backup");
        var final = Path.Combine(all, DateTime.UtcNow.ToString(Format, CultureInfo.InvariantCulture));
        var folder = final + PartSuffix;
        try
        {
            // What a crash left in the middle.
            foreach (var rest in Directory.Exists(all) ? Directory.GetDirectories(all, "*" + PartSuffix) : [])
            {
                ImportSource.Delete(rest);
            }

            if (!PrivateFiles.CreateFolder(all))
            {
                _logger.LogWarning("The permissions of the folder import-backup, which holds keys and passwords, cannot be changed: check its owner");
            }

            PrivateFiles.CreateFolder(folder);

            foreach (var (name, backup) in new (string, Func<string, string, CancellationToken, Task>)[] { ("radarr", _engines.Movies.BackupDatabaseAsync), ("sonarr", _engines.Series.BackupDatabaseAsync), ("prowlarr", _engines.Tracker.BackupDatabaseAsync) })
            {
                var file = Path.Combine(_dataFolder, name, name + ".db");
                if (File.Exists(file))
                {
                    await backup(file, Path.Combine(folder, name + ".db"), _engines.Stopping).ConfigureAwait(false);
                }
            }

            // These are ours, opened with the same library as the copy.
            foreach (var file in new[] { "jellyfish.db", Preferences.FileName }.Select(f => Path.Combine(_dataFolder, f)).Where(File.Exists))
            {
                ImportSource.Backup(file, Path.Combine(folder, Path.GetFileName(file)));
            }

            _engines.Stopping.ThrowIfCancellationRequested();
            PrivateFiles.RestrictFiles(folder);
            Directory.Move(folder, final);
        }
        catch (OperationCanceledException)
        {
            // The server is closing: nothing has been changed yet.
            TryDelete(folder);
            throw;
        }
        catch (Exception e) when (e is System.Data.Common.DbException or IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            TryDelete(folder);
            _logger.LogError("Import not applied, the databases could not be copied: {Error}", e.GetType().Name);
            throw new JellyfishRequestException(StatusCodes.Status500InternalServerError, "The databases could not be copied: nothing has been changed");
        }

        // This one and the two before it.
        foreach (var old in Directory.GetDirectories(all)
            .Where(f => f != final && DateTime.TryParseExact(Path.GetFileName(f), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .OrderDescending(StringComparer.Ordinal).Skip(2))
        {
            TryDelete(old);
        }

        return final;
    }

    private void TryDelete(string folder)
    {
        try
        {
            ImportSource.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Old copy not deleted: {Name}, {Error}", Path.GetFileName(folder), e.GetType().Name);
        }
    }

    private void ReadArr(List<ImportPart> parts, string? folder, string name, Func<ImportSource, ImportPart> read)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        try
        {
            ImportSource.RefusePostgres(Path.Combine(folder, "config.xml"));
            using var source = ImportSource.Open(Path.Combine(folder, name + ".db"), _workFolder);
            parts.Add(read(source));
        }
        catch (ImportSourceException e)
        {
            parts.Add(new ImportPart(name, null, e.Reason, e.Detail, []));
        }
    }

    /// <summary>Where the new titles go, if nobody has chosen yet.</summary>
    private static void Prefer(string folder, bool forMovies)
    {
        if (Settings.Current is not { } configuration)
        {
            return;
        }

        if (forMovies)
        {
            configuration.MoviesRootFolder = string.IsNullOrEmpty(configuration.MoviesRootFolder) ? folder : configuration.MoviesRootFolder;
        }
        else
        {
            configuration.SeriesRootFolder = string.IsNullOrEmpty(configuration.SeriesRootFolder) ? folder : configuration.SeriesRootFolder;
        }
    }

    /// <param name="names">Null for the preferences only.</param>
    private async Task<ImportPart> ReadSeerrAsync(string folder, ArrReader.Names? names, CancellationToken cancellationToken)
    {
        string? schema = null;
        try
        {
            using var source = ImportSource.Open(Path.Combine(folder, "db", "db.sqlite3"), _workFolder);
            schema = SeerrReader.Schema(source);
            var file = Path.Combine(folder, "settings.json");
            if (names is null)
            {
                return _preferences.TryStore is null
                    ? new ImportPart("seerr", schema, ImportReason.ModuleOff, null, [])
                    : new ImportPart("seerr", schema, null, null, await PreferenceStepsAsync(source, file, SeerrReader.Users(source).ToDictionary(u => u.Id), true, cancellationToken).ConfigureAwait(false));
            }

            var defaults = SeerrReader.Defaults(file);
            if (!_requests.IsActive)
            {
                return new ImportPart("seerr", schema, ImportReason.ModuleOff, null, []);
            }

            var users = SeerrReader.Users(source).ToDictionary(u => u.Id);
            var steps = PolicySteps(users.Values, defaults);
            steps.AddRange(await RequestStepsAsync(SeerrReader.Requests(source), users, names, cancellationToken).ConfigureAwait(false));
            if (_preferences.TryStore is not null)
            {
                steps.AddRange(await PreferenceStepsAsync(source, file, users, false, cancellationToken).ConfigureAwait(false));
            }

            foreach (var (table, detail) in new[] { "issue", "blocklist", "blacklist", "override_rule" }.Select(t => (t, source.Count(t))).Where(t => t.Item2 > 0))
            {
                steps.Add(ImportStep.Skip("other", table, detail.ToString(CultureInfo.InvariantCulture), ImportReason.Unsupported));
            }

            return new ImportPart("seerr", schema, null, null, steps);
        }
        catch (ImportSourceException e)
        {
            return new ImportPart("seerr", schema, e.Reason, e.Detail, []);
        }
    }

    /// <summary>Notifications, regions, rows and watchlists (docs/decisioni/0010). They change nothing that is sent: what has already happened is not told.</summary>
    /// <param name="overwrites">False: what somebody has already chosen here stays.</param>
    private async Task<List<ImportStep>> PreferenceStepsAsync(ImportSource source, string file, Dictionary<int, SeerrUser> users, bool overwrites, CancellationToken cancellationToken)
    {
        var (telegram, discover) = SeerrPreferences.Settings(file);
        var steps = new List<ImportStep>();
        if (telegram is not null)
        {
            var now = _preferences.Telegram;
            steps.Add(Setting(
                ImportPart.Telegram,
                () => TelegramRules.Check(telegram with { LinkUrl = now.LinkUrl }),
                _preferences.HasTelegram ? now : null,
                _preferences.SaveTelegram));
        }

        foreach (var (userId, chat) in SeerrPreferences.Chats(source))
        {
            var user = users.GetValueOrDefault(userId);
            steps.Add(user is null || Link(user) is not { } id
                ? ImportStep.Skip(ImportPart.TelegramUser, string.Empty, null, user?.JellyfinId is null ? ImportReason.UserNotLinked : ImportReason.UserNotFound)
                : Setting(
                    ImportPart.TelegramUser,
                    () => TelegramRules.Check(chat, _users.GetUserById(id)!.HasPermission(PermissionKind.IsAdministrator)),
                    _preferences.Store.Chats().GetValueOrDefault(id),
                    c => _preferences.Store.SaveChat(id, c)));
        }

        if (discover != new JellyfishDiscoverSettings(null, null, null) || _preferences.HasDiscover)
        {
            steps.Add(Setting(ImportPart.Region, discover.Check, _preferences.HasDiscover ? _preferences.Discover : null, _preferences.SaveDiscover));
        }

        if (SeerrPreferences.OwnRegions(source) is > 0 and var own)
        {
            steps.Add(ImportStep.Skip("other", "user-region", own.ToString(CultureInfo.InvariantCulture), ImportReason.Unsupported));
        }

        steps.AddRange(RowSteps(SeerrPreferences.Rows(source), overwrites));
        steps.AddRange(await WatchlistStepsAsync(SeerrPreferences.Watchlist(source), users, cancellationToken).ConfigureAwait(false));
        return steps;

        ImportStep Setting<T>(string kind, Func<T> read, T? now, Action<T> save)
            where T : class
        {
            T value;
            try
            {
                value = read();
            }
            catch (JellyfishEngineException)
            {
                return ImportStep.Skip(kind, string.Empty, null, ImportReason.NotValid);
            }

            return value.Equals(now) ? ImportStep.Known(kind, string.Empty, null)
                : now is not null && !overwrites ? ImportStep.Skip(kind, string.Empty, null, ImportReason.SettingsKept)
                : ImportStep.Add(
                    kind,
                    string.Empty,
                    null,
                    () =>
                    {
                        save(value);
                        return true;
                    },
                    now is null ? [] : [ImportReason.Overwrites]);
        }
    }

    /// <summary>All together or none: their order is what matters.</summary>
    private List<ImportStep> RowSteps(List<DiscoverRow> found, bool overwrites)
    {
        if (found.Count == 0)
        {
            return [];
        }

        var valid = found.Where(r => DiscoverRows.BuiltIn.Contains(r.Type) || DiscoverRows.IsValid(r.Type, r.Title, r.Data)).ToList();
        var steps = Enumerable.Repeat(ImportStep.Skip(ImportPart.Row, string.Empty, null, ImportReason.NotValid), found.Count - valid.Count).ToList();
        var own = 0;
        if (valid.RemoveAll(r => !DiscoverRows.BuiltIn.Contains(r.Type) && ++own > DiscoverRows.MaxOwn) is > 0 and var more)
        {
            steps.AddRange(Enumerable.Repeat(ImportStep.Skip(ImportPart.Row, string.Empty, null, ImportReason.TooMany), more));
        }

        var now = _preferences.Rows;
        var isChosen = _preferences.Store.Rows().Count > 0;
        var rows = valid.Where(r => r.Data is not null)
            .Concat(valid.Where(r => r.Data is null).DistinctBy(r => r.Type))
            .OrderBy(valid.IndexOf)
            .Concat(DiscoverRows.BuiltIn.Except(valid.Select(r => r.Type)).Select(t => new DiscoverRow(0, t, false, null, null)))
            .Select(r => r with { Id = now.FirstOrDefault(n => n.Type == r.Type && n.Title == r.Title && n.Data == r.Data)?.Id ?? 0 })
            .ToList();
        if (rows.Select(r => r with { Id = 0 }).SequenceEqual(now.Select(r => r with { Id = 0 })))
        {
            steps.AddRange(rows.Select(_ => ImportStep.Known(ImportPart.Row, string.Empty, null)));
            return steps;
        }

        if (isChosen && !overwrites)
        {
            steps.AddRange(rows.Select(_ => ImportStep.Skip(ImportPart.Row, string.Empty, null, ImportReason.SettingsKept)));
            return steps;
        }

        var save = new Lazy<bool>(() =>
        {
            _preferences.Store.SaveRows(rows);
            return true;
        });
        steps.AddRange(rows.Select(_ => ImportStep.Add(ImportPart.Row, string.Empty, null, () => save.Value, isChosen ? [ImportReason.Overwrites] : [])));
        return steps;
    }

    private async Task<List<ImportStep>> WatchlistStepsAsync(List<SeerrWatch> watched, Dictionary<int, SeerrUser> users, CancellationToken cancellationToken)
    {
        static ImportStep Skip(string reason) => ImportStep.Skip(ImportPart.Watchlist, string.Empty, null, reason);
        var steps = new List<ImportStep>();
        foreach (var one in watched)
        {
            var user = one.UserId is { } number ? users.GetValueOrDefault(number) : null;
            if (user is null || Link(user) is not { } owner)
            {
                steps.Add(Skip(user?.JellyfinId is null ? ImportReason.UserNotLinked : ImportReason.UserNotFound));
                continue;
            }

            if (one.TmdbId <= 0 || one.CreatedUtc is not { } created)
            {
                steps.Add(Skip(ImportReason.InvalidData));
                continue;
            }

            // Here a series goes by its TVDB id. Seerr knows it only if somebody asked for that series.
            var id = one.IsMovie ? one.TmdbId : one.TvdbId ?? await _discover.TvdbIdAsync(one.TmdbId, cancellationToken).ConfigureAwait(false);
            if (id is not { } titleId || titleId <= 0)
            {
                steps.Add(Skip(ImportReason.TitleUnknown));
                continue;
            }

            var title = new WatchedTitle(one.IsMovie ? RequestService.Movie : RequestService.SeriesType, titleId, one.TmdbId, one.Title, 0, created);
            steps.Add(_preferences.Store.IsWatchKnown(owner, title.Type, titleId)
                ? ImportStep.Known(ImportPart.Watchlist, string.Empty, null)
                : ImportStep.Add(ImportPart.Watchlist, string.Empty, null, () => _preferences.Store.ImportWatch(owner, title)));
        }

        return steps;
    }

    private List<ImportStep> PolicySteps(IEnumerable<SeerrUser> users, SeerrDefaults defaults)
    {
        var none = new SeerrQuota(null, null);
        var (initial, notes) = SeerrReader.ToPolicy(defaults.Permissions, none, none, defaults);
        List<ImportStep> steps =
        [
            _requests.HasPolicy(null)
                ? ImportStep.Known("policy", string.Empty, null)
                : ImportStep.Add("policy", string.Empty, Describe(initial), () => _requests.ImportPolicy(null, initial), notes)
        ];
        foreach (var user in users)
        {
            if (Link(user) is not { } id)
            {
                steps.Add(ImportStep.Skip("user", user.Name, null, user.JellyfinId is null ? ImportReason.UserNotLinked : ImportReason.UserNotFound));
                continue;
            }

            var known = _users.GetUserById(id)!;
            if (known.HasPermission(PermissionKind.IsAdministrator))
            {
                // No limits here for them. Their requests are imported.
                steps.Add(ImportStep.Skip("user", known.Username, null, ImportReason.Administrator));
                continue;
            }

            var (policy, own) = SeerrReader.ToPolicy(user.Permissions, user.Movies, user.Series, defaults);
            steps.Add(_requests.HasPolicy(id)
                ? ImportStep.Known("user", known.Username, null)
                : ImportStep.Add("user", known.Username, Describe(policy), () => _requests.ImportPolicy(id, policy), own));
        }

        return steps;
    }

    private async Task<List<ImportStep>> RequestStepsAsync(List<SeerrRequest> requests, Dictionary<int, SeerrUser> users, ArrReader.Names names, CancellationToken cancellationToken)
    {
        var titles = new Dictionary<(bool, int), Title?>();
        var failures = 0;
        var steps = new List<ImportStep>();
        foreach (var request in requests)
        {
            var id = request.IsMovie ? request.TmdbId : request.TvdbId ?? names.SeriesIds.GetValueOrDefault(request.TmdbId);
            var isPending = request.Status is 1 or 4;
            var name = $"TMDB {request.TmdbId.ToString(CultureInfo.InvariantCulture)}";
            var user = users.GetValueOrDefault(request.UserId);
            var detail = $"{user?.Name}{(request.IsMovie ? string.Empty : $", {request.Season?.ToString(CultureInfo.InvariantCulture)}")}";
            if (request.Is4k)
            {
                steps.Add(ImportStep.Skip("request", name, detail, ImportReason.FourK));
                continue;
            }

            if (user is null || Link(user) is not { } owner)
            {
                steps.Add(ImportStep.Skip("request", name, detail, user?.JellyfinId is null ? ImportReason.UserNotLinked : ImportReason.UserNotFound));
                continue;
            }

            if (request.CreatedUtc is not { } created || request.Status is < 1 or > 5 || (!request.IsMovie && request.Season is null))
            {
                steps.Add(ImportStep.Skip("request", name, detail, ImportReason.InvalidData));
                continue;
            }

            if (id <= 0)
            {
                steps.Add(ImportStep.Skip("request", name, detail, ImportReason.TitleUnknown));
                continue;
            }

            if (!titles.TryGetValue((request.IsMovie, id), out var title))
            {
                title = await FindTitleAsync(request.IsMovie, id, isPending).ConfigureAwait(false);
                titles[(request.IsMovie, id)] = title;
            }

            if (title is null)
            {
                steps.Add(ImportStep.Skip("request", name, detail, ImportReason.TitleUnknown));
                continue;
            }

            var status = isPending ? RequestService.Pending : request.Status == 3 ? RequestService.Declined : RequestService.Approved;
            var stored = new StoredRequest(
                0,
                owner,
                request.IsMovie ? RequestService.Movie : RequestService.SeriesType,
                id,
                new JellyfishEpisodeScope(request.IsMovie ? null : request.Season),
                title.Name,
                title.Year,
                title.PosterUrl,
                title.Rating,
                title.Tags,
                request.IgnoresQuota ? 0 : 1,
                status,
                created,
                isPending ? null : request.UpdatedUtc ?? created,
                isPending || request.DeciderId is not { } decider || users.GetValueOrDefault(decider) is not { } by ? null : Link(by));
            detail = $"{detail}, {status}";
            steps.Add(_requests.IsKnown(stored)
                ? ImportStep.Known("request", title.Name, detail)
                : ImportStep.Add("request", title.Name, detail, () => _requests.Import(stored), request.Status == 4 ? [ImportReason.WasFailed] : []));
        }

        return steps;

        // The metadata service knows more (poster, parental rating), but it is asked only for what an administrator still has
        // to decide on, or for what the other sources do not name. It is a reading: nothing is followed or searched.
        async Task<Title?> FindTitleAsync(bool isMovie, int id, bool isPending)
        {
            var local = (isMovie ? names.Movies : names.Series).TryGetValue(id, out var known) ? new Title(known.Title, known.Year, null, null, []) : null;
            if ((local is not null && !isPending) || failures >= MaxServiceFailures)
            {
                return local;
            }

            try
            {
                if (isMovie)
                {
                    return _engines.Movies.Running is { } movies && await movies.GetTitleAsync(id, null, cancellationToken).ConfigureAwait(false) is { } movie
                        ? new Title(movie.Title, movie.Year, movie.PosterUrl, movie.Rating, movie.Tags ?? [])
                        : local;
                }

                return _engines.Series.Running is { } series && await series.GetTitleAsync(id, null, cancellationToken).ConfigureAwait(false) is { } show
                    ? new Title(show.Title, show.Year, show.PosterUrl, show.Rating, [])
                    : local;
            }
            catch (JellyfishEngineException)
            {
                failures++;
                return local;
            }
        }
    }

    /// <summary>The users are those of Jellyfin: the id that Seerr stored must still exist.</summary>
    private Guid? Link(SeerrUser user) => user.JellyfinId is { } id && _users.GetUserById(id) is not null ? id : null;

    private ImportStep Run(ImportStep step)
    {
        if (step.Run is null)
        {
            return step;
        }

        if (_engines.Stopping.IsCancellationRequested)
        {
            return step with { Outcome = ImportStep.Failed, Reasons = [.. step.Reasons, nameof(OperationCanceledException)], Run = null };
        }

        try
        {
            return step with { Outcome = step.Run() ? ImportStep.Imported : ImportStep.Present, Run = null };
        }
        catch (Exception e)
        {
            // Messages of the engines may quote settings: only the type is told.
            _logger.LogWarning("Import of one item ({Kind}) failed: {Type} {Place}", step.Kind, e.GetType().Name, e.StackTrace);
            return step with { Outcome = ImportStep.Failed, Reasons = [.. step.Reasons, e.GetType().Name], Run = null };
        }
    }

    private void Log(string what, IReadOnlyList<ImportPart> parts)
    {
        foreach (var section in parts.Select(p => p.ToSection()))
        {
            _logger.LogInformation(
                "{What}: {Source} schema {Schema}, {Problem}, {Totals}",
                what,
                section.Source,
                section.Schema,
                section.Problem ?? "ok",
                string.Join("; ", section.Totals.Select(k => $"{k.Key}: {string.Join(", ", k.Value.Select(o => $"{o.Value} {o.Key}"))}")));
        }
    }

    private static string Describe(JellyfishRequestPolicy policy)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"request={policy.CanRequest}, auto={policy.AutoApprove}, movies={policy.MovieLimit?.ToString(CultureInfo.InvariantCulture) ?? "-"}/{policy.MovieDays}, seasons={policy.SeasonLimit?.ToString(CultureInfo.InvariantCulture) ?? "-"}/{policy.SeasonDays}");

    private async Task<Releaser> EnterAsync()
    {
        // While an engine is being loaded nobody can say yet who may open its database.
        if (!_engines.Started.IsCompleted)
        {
            throw new JellyfishRequestException(StatusCodes.Status409Conflict, "The modules are still starting: try again in a moment");
        }

        return await _running.WaitAsync(0).ConfigureAwait(false)
            ? new Releaser(_running)
            : throw new JellyfishRequestException(StatusCodes.Status409Conflict, "An import is already running");
    }

    /// <summary>Reading a file in use by an engine, and closing it, is enough to drop the engine's locks (docs/decisioni/0011).</summary>
    private bool IsOwn(string folder)
    {
        string[] names = ["radarr", "sonarr", "prowlarr"];
        var own = names.Select(n => Path.Combine(_dataFolder, n)).Where(Directory.Exists).ToList();
        try
        {
            // The folder, and those of the files that would be read: they may be links by themselves.
            var read = names.Select(n => Path.Combine(folder, n + ".db")).Append(Path.Combine(folder, "db", "db.sqlite3"))
                .Select(f => Path.GetDirectoryName(RealPath(f))!).Append(RealPath(folder)).Distinct().ToList();
            return own.Any(o => read.Any(r => string.Equals(r, RealPath(o), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || IsSame(o, r)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Links that lead nowhere, or that cannot be followed.
            return own.Any(o => IsSame(o, folder));
        }
    }

    /// <summary>Follows the links of every part of a path: .NET looks only at the last one.</summary>
    private static string RealPath(string path, int links = 0)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var real = Path.GetPathRoot(full)!;
        foreach (var part in full[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, part);
            FileSystemInfo info = Directory.Exists(real) ? new DirectoryInfo(real) : new FileInfo(real);
            if (info.LinkTarget is not null && info.ResolveLinkTarget(false) is { } target)
            {
                real = links < 40 ? RealPath(target.FullName, links + 1) : throw new IOException("Too many links");
            }
        }

        return real;
    }

    /// <summary>The same folder under two names that no link explains, such as two volumes of a container: what is put in one is seen in the other.</summary>
    private static bool IsSame(string own, string other)
    {
        var name = ".jellyfish-" + Guid.NewGuid().ToString("N");
        try
        {
            using var mark = new FileStream(Path.Combine(own, name), FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.DeleteOnClose);
            return File.Exists(Path.Combine(other, name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed record Title(string Name, int Year, string? PosterUrl, string? Rating, IReadOnlyList<string> Tags);

    private sealed record Plan(Guid Id, DateTime ExpiresUtc, IReadOnlyList<ImportPart> Parts, List<Action> Preferred)
    {
        public JellyfishImportReport ToReport(bool isApplied) => new(Id, ExpiresUtc, isApplied, Parts.Select(p => p.ToSection()).ToList());
    }

    private sealed class Releaser(SemaphoreSlim running) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            running.Release();
            return ValueTask.CompletedTask;
        }
    }
}
