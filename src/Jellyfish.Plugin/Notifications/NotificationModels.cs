using System.Text.RegularExpressions;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>What can be told of a request. The numbers are those of Seerr (server/lib/notifications/index.ts), so that its choices are kept.</summary>
[Flags]
public enum RequestEvents
{
    None = 0,
    Pending = 2,
    Approved = 4,
    Available = 8,
    Failed = 16,
    Declined = 64,
    AutoApproved = 128,

    /// <summary>Told to who asked; the others to the administrators.</summary>
    Personal = Approved | Available | Declined,
    All = Pending | Approved | Available | Failed | Declined | AutoApproved
}

/// <param name="Problem">Of a failure, as in the catalog.</param>
public sealed record RequestEvent(RequestEvents Kind, StoredRequest Request, string? Problem = null);

/// <summary>As saved. The token must not be written anywhere else: not even by ToString.</summary>
public sealed record TelegramSettings(bool Enabled, string? Token, string? BotName, string? ChatId, string? ThreadId, bool Silent, bool WithPoster, RequestEvents Events, string? LinkUrl)
{
    public static readonly TelegramSettings Initial = new(false, null, null, null, null, false, true, RequestEvents.All, null);

    public override string ToString() => nameof(TelegramSettings);
}

/// <summary>The chat of a user, with what they want to be told.</summary>
public sealed record TelegramChat(string ChatId, string? ThreadId, bool Silent, RequestEvents Events);

/// <param name="HasToken">The token itself never leaves the server.</param>
/// <param name="ChatId">Where every chosen event is told; null for nowhere.</param>
/// <param name="Events">pending, autoapproved, approved, declined, available, failed.</param>
/// <param name="LinkUrl">Public address of this server, for the link in the messages; null for no link.</param>
public sealed record JellyfishTelegramSettings(
    bool Enabled, bool HasToken, string? BotName, string? ChatId, string? ThreadId, bool Silent, bool WithPoster, IReadOnlyList<string> Events, string? LinkUrl);

/// <param name="Token">Empty: the saved one stays.</param>
public sealed record JellyfishTelegramDraft(
    bool Enabled, string? Token, string? BotName, string? ChatId, string? ThreadId, bool Silent, bool WithPoster, IReadOnlyList<string>? Events, string? LinkUrl);

/// <param name="ChatId">Empty: no messages for this user.</param>
public sealed record JellyfishTelegramChat(string? ChatId, string? ThreadId, bool Silent, IReadOnlyList<string>? Events);

/// <param name="Choices">The events this user may be told.</param>
public sealed record JellyfishTelegramUser(Guid UserId, string Name, JellyfishTelegramChat? Chat, IReadOnlyList<string> Choices);

/// <param name="Enabled">False: nothing is sent, and there is nothing to choose.</param>
/// <param name="BotName">The bot to write to before it can answer.</param>
public sealed record JellyfishOwnTelegram(bool Enabled, string? BotName, JellyfishTelegramChat? Chat, IReadOnlyList<string> Choices);

/// <summary>From what is written in a page, or in Seerr, to what is saved.</summary>
internal static partial class TelegramRules
{
    private static readonly RequestEvents[] Known =
        [RequestEvents.Pending, RequestEvents.AutoApproved, RequestEvents.Approved, RequestEvents.Declined, RequestEvents.Available, RequestEvents.Failed];

    public static IReadOnlyList<string> Names(RequestEvents events) => Known.Where(e => events.HasFlag(e)).Select(e => e.ToString().ToLowerInvariant()).ToList();

    public static RequestEvents Parse(IReadOnlyList<string>? names)
        => (names ?? []).Aggregate(RequestEvents.None, (all, name) => all | (Known.FirstOrDefault(e => e.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)) is var found and not RequestEvents.None
            ? found
            : throw Invalid("Events", "unknown event")));

    public static TelegramSettings Check(TelegramSettings settings)
    {
        settings = settings with
        {
            Token = Clean(settings.Token),
            BotName = Clean(settings.BotName)?.TrimStart('@'),
            ChatId = Clean(settings.ChatId),
            ThreadId = Clean(settings.ThreadId),
            LinkUrl = Clean(settings.LinkUrl)?.TrimEnd('/'),
            Events = settings.Events & RequestEvents.All
        };
        CheckChat(settings.ChatId, settings.ThreadId);
        return settings.Token is { } token && !Token().IsMatch(token) ? throw Invalid("Token", "not a bot token")
            : settings.BotName is { } bot && !BotName().IsMatch(bot) ? throw Invalid("BotName", "not a bot name")
            : settings.LinkUrl is { } link && !IsLink(link) ? throw Invalid("LinkUrl", "not a web address")
            : settings.Enabled && settings.Token is null ? throw Invalid("Token", "must not be empty")
            : settings.Enabled && settings.ChatId is null && settings.Events != RequestEvents.None ? throw Invalid("ChatId", "must not be empty")
            : settings;
    }

    public static TelegramChat Check(TelegramChat chat, bool isAdministrator)
    {
        chat = new TelegramChat(Clean(chat.ChatId) ?? string.Empty, Clean(chat.ThreadId), chat.Silent, chat.Events & Choices(isAdministrator));
        CheckChat(chat.ChatId, chat.ThreadId);
        return chat;
    }

    public static RequestEvents Choices(bool isAdministrator) => isAdministrator ? RequestEvents.All : RequestEvents.Personal;

    private static void CheckChat(string? chatId, string? threadId)
    {
        if (chatId is not null && !Chat().IsMatch(chatId))
        {
            throw Invalid("ChatId", "not a chat");
        }

        if (threadId is not null && !Thread().IsMatch(threadId))
        {
            throw Invalid("ThreadId", "not a topic");
        }
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool IsLink(string link)
        => link.Length <= 500 && Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    private static JellyfishEngineException Invalid(string field, string why) => new(JellyfishError.InvalidRequest, $"{field}: {why}");

    [GeneratedRegex("^[0-9]{1,20}:[A-Za-z0-9_-]{20,100}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    [GeneratedRegex("^[A-Za-z0-9_]{3,64}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex BotName();

    [GeneratedRegex("^(-?[0-9]{1,20}|@[A-Za-z0-9_]{4,64})\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Chat();

    [GeneratedRegex("^[0-9]{1,20}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Thread();
}
