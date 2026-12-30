using Jellyfin.Data;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfish.Contracts;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>Who is told what about the requests (docs/decisioni/0010). With the requests module off every route answers 503.</summary>
[ApiController]
[Route("Jellyfish/Notifications")]
[Authorize]
[EngineErrorFilter]
public sealed class NotificationsController(
    NotificationService notifications, RequestService requests, Preferences preferences, CatalogLibrary library, IUserManager users) : ControllerBase
{
    private bool IsAdministrator => User.IsInRole("Administrator");

    [HttpGet("Telegram")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<JellyfishTelegramSettings> GetTelegramSettings()
    {
        CheckIsOn();
        var saved = preferences.Telegram;
        return new JellyfishTelegramSettings(
            saved.Enabled, saved.Token is not null, saved.BotName, saved.ChatId, saved.ThreadId, saved.Silent, saved.WithPoster, TelegramRules.Names(saved.Events), saved.LinkUrl);
    }

    [HttpPut("Telegram")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult SaveTelegramSettings([FromBody] JellyfishTelegramDraft draft)
    {
        CheckIsOn();
        preferences.SaveTelegram(Read(draft));
        notifications.Wake();
        return NoContent();
    }

    /// <summary>Forgets everything of the bot, its token too. The chats of the users stay.</summary>
    [HttpDelete("Telegram")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult DeleteTelegramSettings()
    {
        CheckIsOn();
        preferences.DeleteTelegram();
        return NoContent();
    }

    /// <summary>Sends a message with what is written in the page, before saving it.</summary>
    [HttpPost("Telegram/Test")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> TestTelegramSettings([FromBody] JellyfishTelegramDraft draft, CancellationToken cancellationToken)
    {
        CheckIsOn();
        var settings = Read(draft with { Enabled = true });
        await notifications.SendTestAsync(settings.Token!, settings.ChatId ?? throw NoChat(), settings.ThreadId, settings.Silent, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("Telegram/Users")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<IEnumerable<JellyfishTelegramUser>> GetTelegramUsers()
    {
        CheckIsOn();
        var chats = preferences.Store.Chats();
        return Ok(users.GetUsers()
            .OrderBy(u => u.Username, StringComparer.CurrentCultureIgnoreCase)
            .Select(u => new JellyfishTelegramUser(u.Id, u.Username, Show(chats.GetValueOrDefault(u.Id)), TelegramRules.Names(TelegramRules.Choices(u.HasPermission(PermissionKind.IsAdministrator))))));
    }

    [HttpPut("Telegram/Users/{userId:guid}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult SaveTelegramUser([FromRoute] Guid userId, [FromBody] JellyfishTelegramChat chat)
    {
        CheckIsOn();
        Save((userId == Guid.Empty ? null : users.GetUserById(userId)) ?? throw new JellyfishEngineException(JellyfishError.NotFound, "User not found"), chat);
        return NoContent();
    }

    [HttpGet("Mine")]
    public ActionResult<JellyfishOwnTelegram> GetOwnTelegram()
    {
        CheckIsOn();
        var settings = preferences.Telegram;
        return library.UserOf(User) is { } user && settings.Enabled
            ? new JellyfishOwnTelegram(true, settings.BotName, Show(preferences.Store.Chats().GetValueOrDefault(user.Id)), TelegramRules.Names(TelegramRules.Choices(IsAdministrator)))
            : new JellyfishOwnTelegram(false, null, null, []);
    }

    [HttpPut("Mine")]
    public ActionResult SaveOwnTelegram([FromBody] JellyfishTelegramChat chat)
    {
        CheckIsOn();
        Save(Sender(), chat);
        return NoContent();
    }

    /// <summary>Sends a message to the chat this user has saved.</summary>
    [HttpPost("Mine/Test")]
    public async Task<ActionResult> TestOwnTelegram(CancellationToken cancellationToken)
    {
        CheckIsOn();
        var user = Sender();
        var chat = preferences.Store.Chats().GetValueOrDefault(user.Id) ?? throw NoChat();
        await notifications.SendOwnTestAsync(user.Id, chat, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    private static JellyfishEngineException NoChat() => new(JellyfishError.InvalidRequest, "ChatId: must not be empty");

    private static JellyfishTelegramChat? Show(TelegramChat? chat)
        => chat is null ? null : new JellyfishTelegramChat(chat.ChatId, chat.ThreadId, chat.Silent, TelegramRules.Names(chat.Events));

    private TelegramSettings Read(JellyfishTelegramDraft draft)
        => TelegramRules.Check(new TelegramSettings(
            draft.Enabled,
            string.IsNullOrWhiteSpace(draft.Token) ? preferences.Telegram.Token : draft.Token,
            draft.BotName,
            draft.ChatId,
            draft.ThreadId,
            draft.Silent,
            draft.WithPoster,
            TelegramRules.Parse(draft.Events),
            draft.LinkUrl));

    /// <summary>Who may choose a chat: a user, and only while the bot is on.</summary>
    private User Sender()
        => preferences.Telegram is { Enabled: true, Token: not null } && library.UserOf(User) is { } user
            ? user
            : throw new JellyfishRequestException(StatusCodes.Status403Forbidden, "Nothing to choose: the notifications are off");

    private void Save(User user, JellyfishTelegramChat chat)
    {
        if (string.IsNullOrWhiteSpace(chat.ChatId))
        {
            preferences.Store.DeleteChat(user.Id);
            return;
        }

        preferences.Store.SaveChat(user.Id, TelegramRules.Check(new TelegramChat(chat.ChatId, chat.ThreadId, chat.Silent, TelegramRules.Parse(chat.Events)), user.HasPermission(PermissionKind.IsAdministrator)));
    }

    private void CheckIsOn()
    {
        if (!requests.IsActive)
        {
            throw new JellyfishRequestException(StatusCodes.Status503ServiceUnavailable, "The module is off");
        }
    }
}
