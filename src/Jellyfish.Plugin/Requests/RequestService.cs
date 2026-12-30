using System.Collections.Concurrent;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfish.Contracts;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// The requests (docs/decisioni/0005): who may ask, within which limits, and what happens to each one.
/// An approved request takes the same way as an administrator's: this class never talks to a download client.
/// </summary>
public sealed class RequestService : IDisposable
{
    public const string Movie = "movie";
    public const string SeriesType = "series";
    public const string Pending = "pending";
    public const string Approved = "approved";
    public const string Declined = "declined";
    private const int MaxListed = 100;
    private const int MaxPending = 500;

    // A list must not wait for a metadata service that does not answer.
    private static readonly TimeSpan StatesTimeout = TimeSpan.FromSeconds(8);

    // The server, when it closes, waits for the requests in progress: not for one held by a service that does not answer.
    private static readonly TimeSpan ClosingPatience = TimeSpan.FromSeconds(5);
    private static readonly JellyfishRequestPolicy InitialPolicy = new(true, false, null, 7, null, 7);

    private readonly EngineManager _engines;
    private readonly CatalogLibrary _library;
    private readonly IUserManager _users;
    private readonly TmdbArtwork _artwork;
    private readonly IHostApplicationLifetime _server;
    private readonly ILogger<RequestService> _logger;
    private readonly string _path;
    private readonly StoreSlot<RequestStore> _store;

    // Checking the limits and adding the request must be one step.
    private readonly Lock _adding = new();

    // Requests being sent to an engine: nobody else may decide or delete them meanwhile.
    private readonly ConcurrentDictionary<long, bool> _busy = new();

    public RequestService(EngineManager engines, CatalogLibrary library, IUserManager users, TmdbArtwork artwork, IHostApplicationLifetime server, IApplicationPaths paths, ILogger<RequestService> logger)
    {
        _server = server;
        _artwork = artwork;
        _engines = engines;
        _library = library;
        _users = users;
        _logger = logger;
        _path = Path.Combine(paths.DataPath, "jellyfish", "jellyfish.db");
        _store = new StoreSlot<RequestStore>(
            () => new RequestStore(_path),
            e => logger.LogError(e, "Requests module switched off: its database cannot be opened"));
    }

    /// <summary>Tells what has just happened to a request. Not raised by an import. Who listens must be quick, and never fail.</summary>
    public event Action<RequestEvent>? Happened;

    /// <summary>Gets a value indicating whether the module is on. With a database that cannot be read it counts as off.</summary>
    public bool IsActive => Settings.Current?.EnableRequests == true && _store.Value is not null;

    /// <summary>Gets the state of the module and of its database. Off because of the settings is not a failure.</summary>
    public EngineHealth Health
        => IsActive ? new(EngineState.Running, _store.Value?.Problem())
            : _store.Reason is { } reason ? new(EngineState.Failed, reason) : new(EngineState.Stopped);

    private RequestStore Store => IsActive ? _store.Value! : throw ModuleOff();

    /// <summary>An administrator always may, even with this module off.</summary>
    public bool MayRequest(User? user, bool isAdministrator)
        => isAdministrator || (user is not null && IsActive && PolicyOf(user.Id).CanRequest);

    /// <summary>Adds the request, and sends it at once if nobody has to approve it.</summary>
    /// <param name="user">Null for an API key: nobody to record the request for.</param>
    /// <param name="language">Of the title that the request keeps.</param>
    /// <param name="cancellationToken">Of who asks. It counts only until something is sent: an engine that is adding a title goes on, whether or not somebody waits.</param>
    public async Task RequestAsync(User? user, bool isAdministrator, string type, int titleId, JellyfishEpisodeScope scope, string? language, CancellationToken cancellationToken)
    {
        if (!MayRequest(user, isAdministrator) || (scope.Episode is not null && !isAdministrator))
        {
            throw new JellyfishRequestException(StatusCodes.Status403Forbidden, "This user may not make this request");
        }

        var known = await ReadAsync(type, titleId, language, user, cancellationToken).ConfigureAwait(false);
        if (known?.Seen is not { } seen || StateOf(seen, scope) is not { } state)
        {
            throw new JellyfishEngineException(JellyfishError.NotFound, "Title, season or episode not found");
        }

        var isWanted = IsObtainable(state.State);
        if (user is null || !IsActive || (isAdministrator && !isWanted))
        {
            // Asking again for what is on its way repeats the search, as before this module.
            await SendAsync(type, titleId, scope).ConfigureAwait(false);
            await SettleAsync(type, titleId, user?.Id).ConfigureAwait(false);
            return;
        }

        if (!isWanted)
        {
            return;
        }

        var policy = PolicyOf(user.Id);
        var isAutomatic = isAdministrator || policy.AutoApprove;
        StoredRequest added;
        lock (_adding)
        {
            var own = Store.PendingOfUser(user.Id).Where(r => r.Type == type && r.TitleId == titleId).ToList();
            if (own.Exists(r => Covers(r.Scope, scope)))
            {
                throw new JellyfishRequestException(StatusCodes.Status409Conflict, "Already requested");
            }

            var units = type == Movie || scope.Season is not null
                ? 1
                : Math.Max(1, seen.Seasons?.Count(s => s.Number > 0 && IsObtainable(s.State) && !own.Exists(r => r.Scope.Season == s.Number && r.Scope.Episode is null)) ?? 1);
            if (!isAdministrator && QuotaOf(user.Id, type, policy) is { } quota && quota.Used + units > quota.Limit)
            {
                throw new JellyfishRequestException(StatusCodes.Status429TooManyRequests, $"Limit reached: {quota.Used} of {quota.Limit} in {quota.Days} days, {units} more needed");
            }

            added = new StoredRequest(0, user.Id, type, titleId, scope, known.Title, known.Year, known.PosterUrl, known.Rating, known.Tags, units, Pending, DateTime.UtcNow);
            added = added with { Id = Store.Add(added) };
            if (isAutomatic)
            {
                _busy[added.Id] = true;
            }
        }

        if (!isAutomatic)
        {
            Happened?.Invoke(new RequestEvent(RequestEvents.Pending, added));
            return;
        }

        try
        {
            try
            {
                await SendAsync(type, titleId, scope).ConfigureAwait(false);
            }
            catch (Exception) when (!_server.ApplicationStopping.IsCancellationRequested && !_engines.Stopping.IsCancellationRequested)
            {
                // Nothing is on its way: the user sees the error and may ask again.
                // With the server closing nobody knows: the request stays, for an administrator to approve.
                Store.Delete(added.Id);
                if (!isAdministrator)
                {
                    Happened?.Invoke(new RequestEvent(RequestEvents.Failed, added));
                }

                throw;
            }

            Store.Decide(added.Id, Approved, isAdministrator ? user.Id : null);
            Happened?.Invoke(new RequestEvent(RequestEvents.AutoApproved, added));
        }
        finally
        {
            _busy.TryRemove(added.Id, out _);
        }

        await SettleAsync(type, titleId, isAdministrator ? user.Id : null).ConfigureAwait(false);
    }

    /// <summary>Approves a pending request, or a declined one. If the engine refuses, the request stays as it was.</summary>
    public async Task ApproveAsync(long id, Guid? by)
    {
        var request = Take(id, r => r.Status != Approved);
        try
        {
            await SendAsync(request.Type, request.TitleId, request.Scope).ConfigureAwait(false);
            Store.Decide(id, Approved, by);
            Happened?.Invoke(new RequestEvent(RequestEvents.Approved, request));
        }
        finally
        {
            _busy.TryRemove(id, out _);
        }

        await SettleAsync(request.Type, request.TitleId, by).ConfigureAwait(false);
    }

    public void Decline(long id, Guid? by)
    {
        var request = Take(id, r => r.Status == Pending);
        try
        {
            Store.Decide(id, Declined, by);
            Happened?.Invoke(new RequestEvent(RequestEvents.Declined, request));
        }
        finally
        {
            _busy.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// A user may withdraw what is not approved yet: the rest counts for the limits. An administrator may delete
    /// every request; what is already on its way is not stopped.
    /// </summary>
    public void Delete(long id, User? user, bool isAdministrator)
    {
        if (!isAdministrator && Store.Find(id)?.UserId != user?.Id)
        {
            throw RequestNotFound();
        }

        Take(id, r => isAdministrator || r.Status != Approved);
        try
        {
            Store.Delete(id);
        }
        finally
        {
            _busy.TryRemove(id, out _);
        }
    }

    public async Task<JellyfishOwnRequests> OwnAsync(User? user, bool isAdministrator, string? language, CancellationToken cancellationToken)
    {
        if (user is null)
        {
            return new JellyfishOwnRequests([], null, null);
        }

        var entries = await DescribeAsync(Store.OfUser(user.Id, MaxListed), user, true, language, cancellationToken).ConfigureAwait(false);
        var policy = PolicyOf(user.Id);
        return new JellyfishOwnRequests(
            entries,
            isAdministrator || !IsRunning(Movie) ? null : QuotaOf(user.Id, Movie, policy),
            isAdministrator || !IsRunning(SeriesType) ? null : QuotaOf(user.Id, SeriesType, policy));
    }

    public Task<IReadOnlyList<JellyfishRequestEntry>> AllAsync(bool pending, User? viewer, string? language, CancellationToken cancellationToken)
        => DescribeAsync(pending ? Store.Pending(MaxPending) : Store.Decided(MaxListed), viewer, false, language, cancellationToken);

    public IReadOnlyList<StoredRequest> ApprovedRequests() => Store.Approved();

    /// <summary>
    /// How far each approved request is, by its number, as this user may see it. It looks only at what the engines follow or the
    /// library holds; of what they do not follow it needs the metadata, kept for half an hour. What is not known now is left out.
    /// </summary>
    /// <param name="viewer">Null for everything there is.</param>
    public async Task<IReadOnlyDictionary<long, JellyfishRequestProgress>> ProgressAsync(IReadOnlyList<StoredRequest> requests, User? viewer, CancellationToken cancellationToken)
    {
        var movies = _engines.Movies.Running?.GetMovies().Select(m => m.TmdbId).ToHashSet();
        var series = _engines.Series.Running?.GetSeries().Select(s => s.TvdbId).ToHashSet();
        var result = new Dictionary<long, JellyfishRequestProgress>();
        foreach (var title in requests.GroupBy(r => (r.Type, r.TitleId)))
        {
            var isHere = title.Key.Type == Movie
                ? movies is not null && (movies.Contains(title.Key.TitleId) || _library.HasMovie(title.Key.TitleId))
                : series is not null && (series.Contains(title.Key.TitleId) || _library.HasSeries(title.Key.TitleId));
            if (!isHere || await TryReadAsync(title.Key.Type, title.Key.TitleId, null, viewer, cancellationToken).ConfigureAwait(false) is not { Seen: { } seen })
            {
                continue;
            }

            foreach (var request in title)
            {
                if (StateOf(seen, request.Scope) is { } state)
                {
                    result[request.Id] = new JellyfishRequestProgress(state.State, state.ItemId, state.Problem);
                }
            }
        }

        return result;
    }

    public JellyfishRequestPolicies Policies()
        => new(
            Store.FindPolicy(null) ?? InitialPolicy,
            _users.GetUsers()
                .Where(u => !u.HasPermission(PermissionKind.IsAdministrator))
                .OrderBy(u => u.Username, StringComparer.CurrentCultureIgnoreCase)
                .Select(u => new JellyfishRequestUser(u.Id, u.Username, Store.FindPolicy(u.Id)))
                .ToList());

    /// <param name="user">Null for who has no policy of their own.</param>
    public void SavePolicy(Guid? user, JellyfishRequestPolicy policy)
    {
        if (policy.MovieDays is < 1 or > 365 || policy.SeasonDays is < 1 or > 365 || policy.MovieLimit is < 0 or > 1000 || policy.SeasonLimit is < 0 or > 1000)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Limits go from 0 to 1000, days from 1 to 365");
        }

        CheckUser(user);
        Store.SavePolicy(user, policy);
    }

    public void DeletePolicy(Guid user)
    {
        CheckUser(user);
        Store.DeletePolicy(user);
    }

    /// <summary>What was decided here is not changed by an import.</summary>
    /// <param name="user">Null for the default policy.</param>
    public bool HasPolicy(Guid? user) => Store.FindPolicy(user) is not null;

    public bool ImportPolicy(Guid? user, JellyfishRequestPolicy policy)
    {
        if (HasPolicy(user))
        {
            return false;
        }

        SavePolicy(user, policy);
        return true;
    }

    public bool IsKnown(StoredRequest request) => Store.IsKnown(request);

    /// <summary>Records a request of a previous installation. Nothing is sent to the engines, even if it is approved.</summary>
    public bool Import(StoredRequest request)
    {
        lock (_adding)
        {
            return Store.Import(request);
        }
    }

    /// <summary>Forgets a deleted user, even while the module is off.</summary>
    public void Forget(Guid user)
    {
        if (File.Exists(_path))
        {
            _store.Value?.DeleteUser(user);
        }
    }

    /// <summary>Tells the user what they already asked and nobody has approved yet.</summary>
    public IEnumerable<JellyfishCatalogTitle> Mark(IReadOnlyList<JellyfishCatalogTitle> titles, User? user)
    {
        if (user is null || titles.Count == 0 || !IsActive)
        {
            return titles;
        }

        var pending = Store.PendingOfUser(user.Id).ToLookup(r => (r.Type, r.TitleId), r => r.Scope);
        return pending.Count == 0 ? titles : titles.Select(title =>
        {
            var scopes = pending[(title.Type, title.TmdbId ?? title.TvdbId ?? 0)].ToList();
            return scopes.Count == 0 ? title : title with
            {
                Pending = IsObtainable(title.State) && scopes.Exists(s => s.Season is null) ? true : null,
                Seasons = title.Seasons?.Select(season => season with
                {
                    Pending = IsObtainable(season.State) && scopes.Exists(s => Covers(s, new JellyfishEpisodeScope(season.Number))) ? true : null
                }).ToList()
            };
        });
    }

    /// <summary>
    /// After something was sent: the other pending requests of the title that now have nothing left to obtain
    /// were answered too. A failure here must not hide that the sending worked.
    /// </summary>
    public async Task SettleAsync(string type, int titleId, Guid? by)
    {
        try
        {
            if (!IsActive || Store.PendingOfTitle(type, titleId) is not { Count: > 0 } waiting)
            {
                return;
            }

            if (await ReadAsync(type, titleId, null, null, CancellationToken.None).ConfigureAwait(false) is not { Seen: { } seen })
            {
                return;
            }

            foreach (var request in waiting.Where(r => StateOf(seen, r.Scope) is { } state && !IsObtainable(state.State)))
            {
                if (_busy.TryAdd(request.Id, true))
                {
                    try
                    {
                        if (Store.Find(request.Id)?.Status == Pending)
                        {
                            Store.Decide(request.Id, Approved, by);
                            Happened?.Invoke(new RequestEvent(RequestEvents.Approved, request));
                        }
                    }
                    finally
                    {
                        _busy.TryRemove(request.Id, out _);
                    }
                }
            }
        }
        catch (Exception e)
        {
            _logger.LogWarning("Other requests of the same title not updated: {Type}", e.GetType().Name);
        }
    }

    public void Dispose() => _store.Dispose();

    private static bool IsObtainable(string state) => state is CatalogLibrary.Missing or CatalogLibrary.Partial;

    /// <summary>The specials are not part of "the whole series".</summary>
    private static bool Covers(JellyfishEpisodeScope asked, JellyfishEpisodeScope wanted)
        => (asked.Season is null && wanted.Season != 0)
            || (asked.Season == wanted.Season && (asked.Episode is null || asked.Episode == wanted.Episode));

    private static (string State, double? Progress, Guid? ItemId, string? Problem)? StateOf(JellyfishCatalogTitle title, JellyfishEpisodeScope scope)
    {
        if (scope.Season is null)
        {
            return (title.State, title.Progress, title.ItemId, title.Problem);
        }

        if (title.Seasons?.FirstOrDefault(s => s.Number == scope.Season) is not { } season)
        {
            return null;
        }

        if (scope.Episode is null)
        {
            return (season.State, season.Progress, title.ItemId, season.Problem);
        }

        return season.Episodes.FirstOrDefault(e => e.Number == scope.Episode) is { } episode
            ? (episode.State, episode.Progress, episode.ItemId, episode.Problem)
            : null;
    }

    private static JellyfishRequestException ModuleOff() => new(StatusCodes.Status503ServiceUnavailable, "The module is off");

    private static JellyfishRequestException RequestNotFound() => new(StatusCodes.Status404NotFound, "Request not found");

    private bool IsRunning(string type) => type == Movie ? _engines.Movies.Running is not null : _engines.Series.Running is not null;

    private JellyfishRequestPolicy PolicyOf(Guid user) => Store.FindPolicy(user) ?? Store.FindPolicy(null) ?? InitialPolicy;

    private JellyfishRequestQuota? QuotaOf(Guid user, string type, JellyfishRequestPolicy policy)
    {
        var (limit, days) = type == Movie ? (policy.MovieLimit, policy.MovieDays) : (policy.SeasonLimit, policy.SeasonDays);
        return limit is { } most ? new JellyfishRequestQuota(most, days, Store.Used(user, type, DateTime.UtcNow.AddDays(-days))) : null;
    }

    private void CheckUser(Guid? user)
    {
        if (user is { } id && (id == Guid.Empty || _users.GetUserById(id) is null))
        {
            throw new JellyfishEngineException(JellyfishError.NotFound, "User not found");
        }
    }

    /// <summary>Reserves a request, so that two decisions never cross.</summary>
    private StoredRequest Take(long id, Func<StoredRequest, bool> isExpected)
    {
        var store = Store;
        if (!_busy.TryAdd(id, true))
        {
            throw new JellyfishRequestException(StatusCodes.Status409Conflict, "Someone is already deciding on this request");
        }

        try
        {
            var request = store.Find(id) ?? throw RequestNotFound();
            return isExpected(request) ? request : throw new JellyfishRequestException(StatusCodes.Status409Conflict, "The request was already decided");
        }
        catch
        {
            _busy.TryRemove(id, out _);
            throw;
        }
    }

    /// <summary>
    /// The way of every request that needs no approval, or has it. It does not end with the connection of who asked: the engine
    /// would go on, and what is recorded here would no longer be true.
    /// </summary>
    private async Task SendAsync(string type, int titleId, JellyfishEpisodeScope scope)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(_engines.Stopping);
        using var closing = _server.ApplicationStopping.Register(() => ending.CancelAfter(ClosingPatience));
        var cancellationToken = ending.Token;
        var configuration = Settings.Current;
        if (type == Movie)
        {
            var movies = _engines.Movies.Running ?? throw ModuleOff();

            // Already in the library, perhaps from before the movie module: there is nothing to obtain.
            if (!_library.HasMovie(titleId))
            {
                await movies.RequestTitleAsync(titleId, configuration?.MoviesRootFolder, cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        var series = _engines.Series.Running ?? throw ModuleOff();
        var title = await series.GetTitleAsync(titleId, null, cancellationToken).ConfigureAwait(false)
            ?? throw new JellyfishEngineException(JellyfishError.NotFound, "Title not found");
        await series.RequestTitleAsync(titleId, scope, _library.OwnedEpisodes(title), configuration?.SeriesRootFolder, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Null when nobody knows the title. Seen is null when this user may not know about it.</summary>
    private async Task<KnownTitle?> ReadAsync(string type, int titleId, string? language, User? user, CancellationToken cancellationToken)
    {
        language = _library.Language(language);
        if (type == Movie)
        {
            var movies = _engines.Movies.Running ?? throw ModuleOff();
            return await movies.GetTitleAsync(titleId, language, cancellationToken).ConfigureAwait(false) is { } movie
                ? new KnownTitle(movie.Title, movie.Year, movie.PosterUrl, movie.Rating, movie.Tags ?? [], _library.Movies([movie], user).FirstOrDefault())
                : null;
        }

        var engine = _engines.Series.Running ?? throw ModuleOff();
        return await engine.GetTitleAsync(titleId, language, cancellationToken).ConfigureAwait(false) is { } series
            ? new KnownTitle(series.Title, series.Year, series.PosterUrl, series.Rating, [], _library.Series([series], user, true).FirstOrDefault())
            : null;
    }

    /// <param name="isOwn">The viewer's own list: the parental limits apply, and the name is not repeated.</param>
    private async Task<IReadOnlyList<JellyfishRequestEntry>> DescribeAsync(IReadOnlyList<StoredRequest> requests, User? viewer, bool isOwn, string? language, CancellationToken cancellationToken)
    {
        if (!IsRunning(Movie) && !IsRunning(SeriesType))
        {
            throw ModuleOff();
        }

        // A module that is off leaves no trace.
        var shown = requests.Where(r => IsRunning(r.Type)).ToList();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(StatesTimeout);
        var titles = shown.Where(r => r.Status == Approved).Select(r => (r.Type, r.TitleId)).Distinct().ToList();
        var artwork = shown.Select(r => (r.Type, r.TitleId)).Distinct().ToDictionary(t => t, t => _artwork.FindAsync(t.Type, t.TitleId, _library.Language(language), limit.Token));
        var known = (await Task.WhenAll(titles.Select(t => TryReadAsync(t.Type, t.TitleId, language, viewer, limit.Token))).ConfigureAwait(false))
            .Zip(titles)
            .Where(t => t.First is not null)
            .ToDictionary(t => t.Second, t => t.First!);
        await Task.WhenAll(artwork.Values).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var entries = new List<JellyfishRequestEntry>();
        foreach (var request in shown)
        {
            var title = request.Status == Approved ? known.GetValueOrDefault((request.Type, request.TitleId)) : null;
            var isAllowed = title is not null ? title.Seen is not null : _library.IsAllowed(viewer, request.Type == Movie, request.Rating, request.Tags);
            var owner = isOwn ? null : _users.GetUserById(request.UserId);
            if (isOwn ? !isAllowed : owner is null)
            {
                continue;
            }

            // What was imported has no poster, and a title in the language of who asked for it.
            var shownAs = await artwork[(request.Type, request.TitleId)].ConfigureAwait(false);
            var state = title?.Seen is { } seen ? StateOf(seen, request.Scope) : null;
            entries.Add(new JellyfishRequestEntry(
                request.Id,
                request.Type,
                request.Type == Movie ? request.TitleId : null,
                request.Type == Movie ? null : request.TitleId,
                shownAs?.Title ?? title?.Title ?? request.Title,
                request.Year,
                shownAs?.PosterUrl ?? title?.PosterUrl ?? request.PosterUrl,
                shownAs?.BackdropUrl,
                request.Scope.Season,
                request.Scope.Episode,
                request.Status,
                state?.State,
                state?.Progress,
                state?.ItemId,
                request.CreatedUtc,
                request.DecidedUtc,
                owner?.Username,
                state?.Problem));
        }

        return entries;
    }

    private async Task<KnownTitle?> TryReadAsync(string type, int titleId, string? language, User? viewer, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadAsync(type, titleId, language, viewer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is JellyfishEngineException or JellyfishRequestException or OperationCanceledException)
        {
            // The request is shown all the same, without its progress.
            return null;
        }
    }

    private sealed record KnownTitle(string Title, int Year, string? PosterUrl, string? Rating, IReadOnlyList<string> Tags, JellyfishCatalogTitle? Seen);
}

/// <param name="ItemId">Jellyfin's item, only if the viewer can open it.</param>
public sealed record JellyfishRequestProgress(string State, Guid? ItemId, string? Problem);

/// <summary>A refusal of this module. The message is safe to show.</summary>
public sealed class JellyfishRequestException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}
