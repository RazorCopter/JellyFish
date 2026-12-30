using System.Globalization;
using System.Text.Json;

namespace Jellyfish.Plugin;

/// <summary>Reads the notifications and the Discover page of Seerr (docs/decisioni/0010). What it returns may hold the token of the bot: it goes nowhere but in preferences.db.</summary>
internal static class SeerrPreferences
{
    // Values of server/constants/discover.ts: the types of DiscoverRows, from 1 on.
    private static readonly IReadOnlyList<string> RowTypes = [.. DiscoverRows.BuiltIn, .. DiscoverRows.Own];

    /// <summary>What settings.json says, not checked yet. Without a bot there is no Telegram.</summary>
    public static (TelegramSettings? Telegram, JellyfishDiscoverSettings Discover) Settings(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var main = document.RootElement.GetProperty("main");
            var languages = Text(main, "originalLanguage");
            var discover = new JellyfishDiscoverSettings(Text(main, "discoverRegion"), Text(main, "streamingRegion"), languages == "all" ? null : languages);
            var agent = Child(Child(Child(document.RootElement, "notifications"), "agents"), "telegram");
            var options = Child(agent, "options");
            return Text(options, "botAPI") is not { } token
                ? (null, discover)
                : (new TelegramSettings(
                    Flag(agent, "enabled"),
                    token,
                    Text(options, "botUsername"),
                    Text(options, "chatId"),
                    Text(options, "messageThreadId"),
                    Flag(options, "sendSilently"),
                    !agent.TryGetProperty("embedPoster", out _) || Flag(agent, "embedPoster"),
                    Events(agent, "types"),
                    null), discover);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ImportSourceException(ImportReason.SourceNotFound, "settings.json");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            throw new ImportSourceException(ImportReason.Unreadable, "settings.json");
        }
    }

    /// <summary>The users who gave their chat.</summary>
    public static List<(int UserId, TelegramChat Chat)> Chats(ImportSource source)
    {
        if (!source.HasTable("user_settings") || !source.HasColumn("user_settings", "telegramChatId"))
        {
            return [];
        }

        var thread = source.HasColumn("user_settings", "telegramMessageThreadId") ? "telegramMessageThreadId" : "NULL";
        return source.Query(
            $"SELECT userId, telegramChatId, {thread} AS thread, telegramSendSilently, notificationTypes FROM user_settings WHERE userId IS NOT NULL AND telegramChatId <> '' ORDER BY userId",
            r => (r.Number("userId"), new TelegramChat(r.Text("telegramChatId")!, r.Text("thread"), r.Flag("telegramSendSilently"), UserEvents(r.Text("notificationTypes")))));
    }

    /// <summary>How many users had a region or a language of their own: here they are the same for everybody.</summary>
    public static int OwnRegions(ImportSource source)
    {
        var columns = !source.HasTable("user_settings") ? [] : new[] { "discoverRegion", "streamingRegion", "originalLanguage" }.Where(c => source.HasColumn("user_settings", c)).ToList();
        return columns.Count == 0 ? 0 : source.Query($"SELECT COUNT(*) AS n FROM user_settings WHERE {string.Join(" OR ", columns.Select(c => $"{c} <> ''"))}", r => r.Number("n"))[0];
    }

    /// <summary>The oldest first.</summary>
    public static List<SeerrWatch> Watchlist(ImportSource source)
        => !source.HasTable("watchlist") ? [] : source.Query(
            "SELECT w.mediaType, w.tmdbId, w.title, w.requestedById, w.createdAt, m.tvdbId FROM watchlist w LEFT JOIN media m ON m.id = w.mediaId ORDER BY w.createdAt, w.id",
            r => new SeerrWatch(r.Text("mediaType") == "movie", r.Number("tmdbId"), r.OptionalNumber("tvdbId"), r.Text("title") ?? string.Empty, r.OptionalNumber("requestedById"), r.Date("createdAt")));

    /// <summary>In their order. A null type is one that is not known.</summary>
    public static List<DiscoverRow> Rows(ImportSource source)
        => !source.HasTable("discover_slider") ? [] : source.Query(
            "SELECT type, enabled, title, data FROM discover_slider ORDER BY \"order\", id",
            r =>
            {
                var type = RowTypes.ElementAtOrDefault(r.Number("type") - 1) ?? string.Empty;
                return DiscoverRows.BuiltIn.Contains(type)
                    ? new DiscoverRow(0, type, r.Flag("enabled"), null, null)
                    : new DiscoverRow(0, type, r.Flag("enabled"), r.Text("title")?.Trim(), r.Text("data")?.Trim());
            });

    private static RequestEvents UserEvents(string? json)
    {
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrEmpty(json) ? "{}" : json);
            return Events(document.RootElement, "telegram");
        }
        catch (JsonException)
        {
            return RequestEvents.None;
        }
    }

    private static RequestEvents Events(JsonElement json, string name)
        => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var bits)
            ? (RequestEvents)bits & RequestEvents.All
            : RequestEvents.None;

    private static JsonElement Child(JsonElement json, string name)
        => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) ? value : default;

    private static bool Flag(JsonElement json, string name) => Child(json, name).ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement json, string name)
    {
        var value = Child(json, name);
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim().ToString(CultureInfo.InvariantCulture);
    }
}

internal sealed record SeerrWatch(bool IsMovie, int TmdbId, int? TvdbId, string Title, int? UserId, DateTime? CreatedUtc);
