using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfish.Contracts;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Tells on Telegram what happens to the requests (docs/decisioni/0010), to the same people as Seerr. The decisions come from
/// <see cref="RequestService"/>; that a title has arrived, or cannot arrive, is found by looking at the approved requests from
/// time to time. What was already so when the notifications were switched on, or when a request was imported, is not told.
/// </summary>
public sealed class NotificationService : BackgroundService
{
    private const int MaxPlot = 500;
    private const string PosterSize = "w600_and_h900_bestv2";

    // The chat of a user is whatever they wrote: the bot of the server must not be a way to write to others at will.
    private const int MaxOwnTests = 3;
    private static readonly TimeSpan OwnTestsPeriod = TimeSpan.FromMinutes(10);

    // The seasons asked together are one request for each: they are told together.
    private static readonly TimeSpan Together = TimeSpan.FromSeconds(2);

    private readonly EngineManager _engines;
    private readonly RequestService _requests;
    private readonly Preferences _preferences;
    private readonly TelegramClient _telegram;
    private readonly TmdbClient _tmdb;
    private readonly TmdbArtwork _artwork;
    private readonly CatalogLibrary _library;
    private readonly IUserManager _users;
    private readonly IServerConfigurationManager _configuration;
    private readonly ILogger<NotificationService> _logger;
    private readonly TimeSpan _interval;
    private readonly Channel<RequestEvent> _events = Channel.CreateBounded<RequestEvent>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });

    // Waiting for the next look, however many times it is asked.
    private readonly SemaphoreSlim _wake = new(0, 1);

    // Since when a request has a problem. Used only by the look.
    private readonly Dictionary<long, long> _failing = [];

    // When each user tried their own chat.
    private readonly Dictionary<Guid, Queue<DateTime>> _tests = [];

    public NotificationService(
        EngineManager engines,
        RequestService requests,
        Preferences preferences,
        TelegramClient telegram,
        TmdbClient tmdb,
        TmdbArtwork artwork,
        CatalogLibrary library,
        IUserManager users,
        IServerConfigurationManager configuration,
        ILogger<NotificationService> logger)
    {
        _engines = engines;
        _requests = requests;
        _preferences = preferences;
        _telegram = telegram;
        _tmdb = tmdb;
        _artwork = artwork;
        _library = library;
        _users = users;
        _configuration = configuration;
        _logger = logger;
        _interval = TimeSpan.FromSeconds(telegram.IsTest ? 3 : 60);
        requests.Happened += OnHappened;
    }

    private bool IsOn => _requests.IsActive && _preferences.Telegram.Enabled;

    private bool IsItalian => _configuration.Configuration.UICulture?.StartsWith("it", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Looks at the requests now: from here on, what changes is told.</summary>
    public void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already asked.
        }
    }

    /// <summary>A message to try the settings with. The failure says what Telegram answered.</summary>
    public Task SendTestAsync(string token, string chatId, string? threadId, bool silent, CancellationToken cancellationToken)
        => _telegram.SendAsync(
            token,
            new TelegramMessage(chatId, threadId, silent, $"<b>Jellyfish</b>\n{Text("Le notifiche funzionano.", "Notifications are working.")}", null),
            false,
            cancellationToken);

    /// <summary>A message to the chat that a user has chosen, a few times only: whatever the chat is.</summary>
    public Task SendOwnTestAsync(Guid user, TelegramChat chat, CancellationToken cancellationToken)
    {
        // Read once: an administrator may remove the bot at any time.
        if (_preferences.Telegram is not { Enabled: true, Token: { } token })
        {
            throw new JellyfishRequestException(StatusCodes.Status403Forbidden, "Nothing to choose: the notifications are off");
        }

        lock (_tests)
        {
            if (!_tests.TryGetValue(user, out var done))
            {
                _tests[user] = done = new Queue<DateTime>();
            }

            while (done.TryPeek(out var first) && first < DateTime.UtcNow - OwnTestsPeriod)
            {
                done.Dequeue();
            }

            if (done.Count >= MaxOwnTests)
            {
                throw new JellyfishRequestException(StatusCodes.Status429TooManyRequests, "Too many test messages: try again in a few minutes");
            }

            done.Enqueue(DateTime.UtcNow);
        }

        return SendTestAsync(token, chat.ChatId, chat.ThreadId, chat.Silent, cancellationToken);
    }

    public override void Dispose()
    {
        _requests.Happened -= OnHappened;
        _wake.Dispose();
        base.Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(TellAsync(stoppingToken), WatchAsync(stoppingToken));

    /// <summary>In the middle of a request: it only takes note, and never fails.</summary>
    private void OnHappened(RequestEvent happened)
    {
        try
        {
            if (!IsOn)
            {
                return;
            }

            if (happened.Kind is RequestEvents.Approved or RequestEvents.AutoApproved)
            {
                _preferences.Store.SetFollowed(happened.Request.Id, Follow.Waiting);
            }

            _events.Writer.TryWrite(happened);
        }
        catch (Exception e)
        {
            _logger.LogWarning("Notification not prepared: {Type}", e.GetType().Name);
        }
    }

    private async Task TellAsync(CancellationToken cancellationToken)
    {
        while (await _events.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            await Task.Delay(Together, cancellationToken).ConfigureAwait(false);
            var happened = new List<RequestEvent>();
            while (_events.Reader.TryRead(out var next))
            {
                happened.Add(next);
            }

            await TryAsync(() => TellAsync(happened, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WatchAsync(CancellationToken cancellationToken)
    {
        await _engines.Started.WaitAsync(cancellationToken).ConfigureAwait(false);
        while (true)
        {
            await TryAsync(() => LookAsync(cancellationToken), cancellationToken).ConfigureAwait(false);
            await _wake.WaitAsync(_interval, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task TryAsync(Func<Task> work, CancellationToken cancellationToken)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Notifications: {Type} {Place}", e.GetType().Name, e.StackTrace);
        }
    }

    /// <summary>Compares the approved requests with what was last known of them.</summary>
    private async Task LookAsync(CancellationToken cancellationToken)
    {
        if (!IsOn)
        {
            return;
        }

        // In this order: whatever is already followed is certainly among the approved ones, unless it was deleted.
        var store = _preferences.Store;
        var known = store.Followed();
        var approved = _requests.ApprovedRequests();
        foreach (var gone in known.Keys.Except(approved.Select(r => r.Id)).ToList())
        {
            store.StopFollowing(gone);
            _failing.Remove(gone);
        }

        var open = approved.Where(r => known.GetValueOrDefault(r.Id) != Follow.Available).ToList();
        var now = await _requests.ProgressAsync(open, null, cancellationToken).ConfigureAwait(false);
        var happened = new List<RequestEvent>();
        foreach (var request in open)
        {
            if (!now.TryGetValue(request.Id, out var progress))
            {
                continue;
            }

            var isDone = progress.State == CatalogLibrary.Available;
            if (!known.TryGetValue(request.Id, out var before))
            {
                store.StartFollowing(request.Id, isDone ? Follow.Available : progress.Problem is not null ? Follow.Failed : Follow.Waiting);
            }
            else if (isDone && progress.ItemId is not null)
            {
                // In the library, not only downloaded: who reads the message can watch it.
                if (store.Advance(request.Id, before, Follow.Available))
                {
                    happened.Add(new RequestEvent(RequestEvents.Available, request));
                }
            }
            else if (before == Follow.Waiting && progress.Problem is not null)
            {
                _failing[request.Id] = Environment.TickCount64;
                store.Advance(request.Id, before, Follow.Failing);
            }
            else if (before == Follow.Failing && progress.Problem is not null && !HasLasted(request.Id))
            {
                // Woken before its time.
            }
            else if (before == Follow.Failing && store.Advance(request.Id, before, progress.Problem is null ? Follow.Waiting : Follow.Failed) && progress.Problem is not null)
            {
                // Once for each request, even if it goes on and stops again.
                happened.Add(new RequestEvent(RequestEvents.Failed, request, progress.Problem));
            }
        }

        await TellAsync(happened, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether the problem has been there for about a whole interval. After a restart it counts from the first look.</summary>
    private bool HasLasted(long request)
    {
        var now = Environment.TickCount64;
        return !_failing.TryAdd(request, now) && now - _failing[request] >= _interval.TotalMilliseconds * 0.9;
    }

    private async Task TellAsync(IReadOnlyList<RequestEvent> happened, CancellationToken cancellationToken)
    {
        if (happened.Count == 0 || !IsOn)
        {
            return;
        }

        var approved = happened.Where(h => h.Kind is RequestEvents.Approved or RequestEvents.AutoApproved).Select(h => h.Request).ToList();
        var now = await _requests.ProgressAsync(approved, null, cancellationToken).ConfigureAwait(false);
        var told = new List<RequestEvent>();
        foreach (var one in happened)
        {
            if (now.TryGetValue(one.Request.Id, out var progress) && progress is { State: CatalogLibrary.Available, ItemId: not null } && approved.Contains(one.Request))
            {
                // It was already there: as in Seerr, that is the news.
                if (_preferences.Store.Advance(one.Request.Id, Follow.Waiting, Follow.Available))
                {
                    told.Add(one with { Kind = RequestEvents.Available });
                }
            }
            else
            {
                told.Add(one);
            }
        }

        foreach (var group in told.GroupBy(h => (h.Kind, h.Problem, h.Request.UserId, h.Request.Type, h.Request.TitleId)))
        {
            await TryAsync(() => SendAsync(group.Key.Kind, group.Key.Problem, group.Select(h => h.Request).ToList(), cancellationToken), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SendAsync(RequestEvents kind, string? problem, IReadOnlyList<StoredRequest> requests, CancellationToken cancellationToken)
    {
        var settings = _preferences.Telegram;
        if (settings.Token is not { } token || await RecipientsAsync(kind, requests, settings, cancellationToken).ConfigureAwait(false) is not { Count: > 0 } chats)
        {
            return;
        }

        var request = requests[0];
        TmdbTitle? title = null;
        try
        {
            title = await _artwork.TitleAsync(request.Type, request.TitleId, _library.Language(null), cancellationToken).ConfigureAwait(false);
        }
        catch (JellyfishEngineException)
        {
            // The message goes without its plot.
        }

        var text = Describe(kind, problem, requests, title, settings.LinkUrl);
        var photo = settings.WithPoster ? _tmdb.Image(PosterSize, title?.PosterPath) ?? request.PosterUrl : null;
        foreach (var chat in chats)
        {
            try
            {
                await _telegram.SendAsync(token, new TelegramMessage(chat.ChatId, chat.ThreadId, chat.Silent, text, photo), true, cancellationToken).ConfigureAwait(false);
            }
            catch (JellyfishEngineException e)
            {
                _logger.LogWarning("Notification not sent ({Kind}): {Reason}", kind, e.Message);
            }
        }
    }

    /// <summary>The system chat; then who asked, for what is decided or has arrived, or else the administrators. A chat is told once.</summary>
    private async Task<IReadOnlyList<TelegramChat>> RecipientsAsync(RequestEvents kind, IReadOnlyList<StoredRequest> requests, TelegramSettings settings, CancellationToken cancellationToken)
    {
        var result = new List<TelegramChat>();
        if (settings.ChatId is { } system && settings.Events.HasFlag(kind))
        {
            result.Add(new TelegramChat(system, settings.ThreadId, settings.Silent, settings.Events));
        }

        var owner = requests[0].UserId;
        foreach (var (id, chat) in _preferences.Store.Chats().Where(c => c.Value.Events.HasFlag(kind)))
        {
            if (_users.GetUserById(id) is not { } user || user.HasPermission(PermissionKind.IsDisabled))
            {
                continue;
            }

            var isConcerned = RequestEvents.Personal.HasFlag(kind)
                ? id == owner && await MayKnowAsync(user, kind, requests, cancellationToken).ConfigureAwait(false)
                : user.HasPermission(PermissionKind.IsAdministrator) && (kind != RequestEvents.AutoApproved || id != owner);
            if (isConcerned)
            {
                result.Add(chat);
            }
        }

        return result.DistinctBy(c => (c.ChatId, c.ThreadId)).ToList();
    }

    /// <summary>The parental limits, and the libraries this user cannot open, also hold for the messages.</summary>
    private async Task<bool> MayKnowAsync(User user, RequestEvents kind, IReadOnlyList<StoredRequest> requests, CancellationToken cancellationToken)
    {
        if (kind != RequestEvents.Available)
        {
            return _library.IsAllowed(user, requests[0].Type == RequestService.Movie, requests[0].Rating, requests[0].Tags);
        }

        var seen = await _requests.ProgressAsync(requests, user, cancellationToken).ConfigureAwait(false);
        return seen.Values.Any(p => p is { State: CatalogLibrary.Available, ItemId: not null });
    }

    private string Describe(RequestEvents kind, string? problem, IReadOnlyList<StoredRequest> requests, TmdbTitle? title, string? link)
    {
        var request = requests[0];
        var isMovie = request.Type == RequestService.Movie;
        var name = string.IsNullOrEmpty(title?.ShownTitle) ? request.Title : title.ShownTitle;
        var year = title?.Year is > 0 and var known ? known : request.Year;
        var what = (kind, isMovie) switch
        {
            (RequestEvents.Pending, true) => Text("Nuova richiesta di un film", "New movie request"),
            (RequestEvents.Pending, false) => Text("Nuova richiesta di una serie", "New series request"),
            (RequestEvents.AutoApproved, true) => Text("Film approvato automaticamente", "Movie request automatically approved"),
            (RequestEvents.AutoApproved, false) => Text("Serie approvata automaticamente", "Series request automatically approved"),
            (RequestEvents.Approved, true) => Text("Film approvato", "Movie request approved"),
            (RequestEvents.Approved, false) => Text("Serie approvata", "Series request approved"),
            (RequestEvents.Declined, true) => Text("Film rifiutato", "Movie request declined"),
            (RequestEvents.Declined, false) => Text("Serie rifiutata", "Series request declined"),
            (RequestEvents.Available, true) => Text("Film disponibile", "Movie now available"),
            (RequestEvents.Available, false) => Text("Serie disponibile", "Series now available"),
            (_, true) => Text("Film non riuscito", "Movie request failed"),
            _ => Text("Serie non riuscita", "Series request failed")
        };
        var state = kind switch
        {
            RequestEvents.Pending => Text("In attesa di approvazione", "Pending approval"),
            RequestEvents.Approved or RequestEvents.AutoApproved => Text("In lavorazione", "Processing"),
            RequestEvents.Declined => Text("Rifiutata", "Declined"),
            RequestEvents.Available => Text("Disponibile", "Available"),
            _ => problem switch
            {
                "client" => Text("Il download si è interrotto per un errore", "The download stopped with an error"),
                "stalled" => Text("Il download è fermo: nessuno lo sta condividendo", "The download is stalled: nobody is sharing it"),
                "import" => Text("Scaricato, ma non aggiunto alla libreria", "Downloaded, but not added to the library"),
                "search" => Text("Il download non è riuscito: si cerca un'altra versione", "The download failed: another version is being searched"),
                _ => Text("Non riuscita", "Failed")
            }
        };

        var message = new StringBuilder();
        message.Append(CultureInfo.InvariantCulture, $"<b>{Html(what)} - {Html(name)}{(year > 0 ? $" ({year})" : string.Empty)}</b>");
        if (Shorten(title?.Overview) is { } plot)
        {
            message.Append('\n').Append(Html(plot));
        }

        message.Append("\n\n");
        if (_users.GetUserById(request.UserId) is { } user)
        {
            Line(Text("Richiesta da", "Requested by"), user.Username);
        }

        Line(Text("Stato", "Status"), state);
        if (!isMovie)
        {
            var parts = requests.Select(r => r.Scope).Distinct().OrderBy(s => s.Season).ThenBy(s => s.Episode).ToList();
            Line(
                Text("Stagioni", "Seasons"),
                parts.Exists(p => p.Season is null)
                    ? Text("tutte", "all")
                    : string.Join(", ", parts.Select(p => p.Episode is null ? $"{p.Season}" : $"{p.Season}x{p.Episode:00}")));
        }

        if (link is not null)
        {
            var id = request.TitleId.ToString(CultureInfo.InvariantCulture);
            message.Append(CultureInfo.InvariantCulture, $"\n<a href=\"{Html(link)}/web/#/title?{(isMovie ? "tmdbId" : "tvdbId")}={id}\">{Text("Apri in Jellyfish", "Open in Jellyfish")}</a>");
        }

        return message.ToString();

        void Line(string label, string value) => message.Append(CultureInfo.InvariantCulture, $"<b>{Html(label)}:</b> {Html(value)}\n");
    }

    private static string? Shorten(string? plot)
    {
        if (string.IsNullOrWhiteSpace(plot) || plot.Length <= MaxPlot)
        {
            return string.IsNullOrWhiteSpace(plot) ? null : plot.Trim();
        }

        var end = plot.LastIndexOf(' ', MaxPlot - 1);
        return plot[..(end > 0 ? end : MaxPlot - 1)].TrimEnd() + "…";
    }

    private static string Html(string text) => text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);

    private string Text(string italian, string english) => IsItalian ? italian : english;
}
