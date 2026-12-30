using System.Globalization;
using System.Text.Json;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>Reads the users, the limits and the requests of Seerr (and of Jellyseerr, its previous name).</summary>
internal static class SeerrReader
{
    // Bits of server/lib/permissions.ts.
    private const long Admin = 2;
    private const long ManageUsers = 8;
    private const long ManageRequests = 16;
    private const long Request = 32;
    private const long AutoApprove = 128;
    private const long AutoApproveMovie = 256;
    private const long AutoApproveSeries = 512;
    private const long RequestMovie = 262144;
    private const long RequestSeries = 524288;

    private const int MaxLimit = 1000;
    private const int MaxDays = 365;
    private const int InitialDays = 7;

    /// <summary>Last migrations of the versions compared with the original sources: Jellyseerr 2.7.3, then Seerr from 3.0.</summary>
    private static readonly string[] Schemas =
    [
        "UpdateWebPush1745492372230", "RenameBlacklistToBlocklist1771080196816", "AddForeignKeyIndexes1771259394105",
        "RecoveryLinkExpirationDateTime1771337037917", "AddMediaTypeToUniqueConstraints1772047972752", "UpgradeConnectTypeORM1777045861167",
        "AddDiscordIdsColumn1779783365432", "AddIgnoreQuotaToMediaRequest1781732036510", "DropPushSubscriptionAuthUnique1786619443939",
        "RemapOverseerrDeletedStatus1789257612345", "AddMediaPlexRatingKeys1794666022028", "DeleteFarFutureSessions1797443991789"
    ];

    public static string Schema(ImportSource source)
    {
        if (!source.HasTable("migrations") || !new[] { "user", "media", "media_request", "season_request" }.All(source.HasTable))
        {
            throw new ImportSourceException(ImportReason.UnknownSchema);
        }

        var last = source.Query("SELECT name FROM migrations ORDER BY timestamp DESC, id DESC LIMIT 1", r => r.Text("name") ?? string.Empty).FirstOrDefault();
        return Schemas.Contains(last) ? last! : throw new ImportSourceException(ImportReason.UnknownSchema, last);
    }

    public static List<SeerrUser> Users(ImportSource source)
        => source.Query(
            "SELECT id, username, jellyfinUsername, jellyfinUserId, permissions, movieQuotaLimit, movieQuotaDays, tvQuotaLimit, tvQuotaDays FROM user ORDER BY id",
            r => new SeerrUser(
                r.Number("id"),
                // Never the mail address, that Seerr uses when there is no name.
                r.Text("username") is { Length: > 0 } name ? name : r.Text("jellyfinUsername") is { Length: > 0 } other ? other : $"#{r.Number("id").ToString(CultureInfo.InvariantCulture)}",
                Guid.TryParse(r.Text("jellyfinUserId"), out var id) && id != Guid.Empty ? id : null,
                r.Long("permissions") ?? 0,
                new SeerrQuota(r.OptionalNumber("movieQuotaLimit"), r.OptionalNumber("movieQuotaDays")),
                new SeerrQuota(r.OptionalNumber("tvQuotaLimit"), r.OptionalNumber("tvQuotaDays"))));

    /// <summary>The oldest first, one for each season.</summary>
    public static List<SeerrRequest> Requests(ImportSource source)
    {
        var ignored = source.HasColumn("media_request", "ignoreQuota") ? "r.ignoreQuota" : "0";
        return source.Query(
            $"""
            SELECT r.id, r.status, r.type, r.is4k, r.createdAt, r.updatedAt, r.requestedById, r.modifiedById, {ignored} AS ignoreQuota, m.tmdbId, m.tvdbId, s.seasonNumber
            FROM media_request r JOIN media m ON m.id = r.mediaId LEFT JOIN season_request s ON s.requestId = r.id AND r.type = 'tv'
            ORDER BY r.createdAt, r.id, s.seasonNumber
            """,
            r => new SeerrRequest(
                r.Number("id"),
                r.Number("status"),
                r.Text("type") == "movie",
                r.Flag("is4k"),
                r.Date("createdAt"),
                r.Date("updatedAt"),
                r.Number("requestedById"),
                r.OptionalNumber("modifiedById"),
                r.Flag("ignoreQuota"),
                r.Number("tmdbId"),
                r.OptionalNumber("tvdbId"),
                r.OptionalNumber("seasonNumber")));
    }

    /// <summary>Only the default permissions and limits: the file also holds the keys of the other programs.</summary>
    public static SeerrDefaults Defaults(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var main = document.RootElement.GetProperty("main");
            return new SeerrDefaults(
                main.TryGetProperty("defaultPermissions", out var permissions) && permissions.TryGetInt64(out var bits) ? bits : Request,
                Quota(main, "movie"),
                Quota(main, "tv"));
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

    /// <summary>
    /// Jellyfish has one permission for movies and series: who had only one of them gets a limit of zero for the other,
    /// and approval is automatic only when it was for everything the user may ask.
    /// </summary>
    public static (JellyfishRequestPolicy Policy, IReadOnlyList<string> Notes) ToPolicy(long permissions, SeerrQuota movies, SeerrQuota series, SeerrDefaults defaults)
    {
        bool Has(long bits) => (permissions & (bits | Admin)) != 0;
        var (mayMovies, maySeries) = (Has(Request | RequestMovie), Has(Request | RequestSeries));
        var (autoMovies, autoSeries) = (Has(AutoApprove | AutoApproveMovie | ManageRequests), Has(AutoApprove | AutoApproveSeries | ManageRequests));
        var may = mayMovies || maySeries;
        var isAutomatic = may && (!mayMovies || autoMovies) && (!maySeries || autoSeries);

        var isUnlimited = Has(ManageUsers);
        var (movieLimit, movieDays, movieWhole) = Limit(movies, defaults.Movies, isUnlimited);
        var (seriesLimit, seriesDays, seriesWhole) = Limit(series, defaults.Series, isUnlimited);
        var notes = new List<string>();
        if (Has(ManageRequests | ManageUsers) || (may && !isAutomatic && ((mayMovies && autoMovies) || (maySeries && autoSeries))))
        {
            notes.Add(ImportReason.RightsReduced);
        }

        if (movieWhole || seriesWhole)
        {
            notes.Add(ImportReason.WholePeriod);
        }

        return (new JellyfishRequestPolicy(may, isAutomatic, may && !mayMovies ? 0 : movieLimit, movieDays, may && !maySeries ? 0 : seriesLimit, seriesDays), notes);
    }

    /// <summary>In Seerr a limit of 0 means no limit, and 0 days means since ever: here the longest period is a year.</summary>
    private static (int? Limit, int Days, bool IsWhole) Limit(SeerrQuota own, SeerrQuota initial, bool isUnlimited)
    {
        var limit = isUnlimited ? 0 : own.Limit ?? initial.Limit ?? 0;
        var days = own.Days ?? initial.Days ?? 0;
        return limit <= 0 ? (null, days is > 0 and <= MaxDays ? days : InitialDays, false)
            : (Math.Min(limit, MaxLimit), days is > 0 and <= MaxDays ? days : MaxDays, days is <= 0 or > MaxDays);
    }

    private static SeerrQuota Quota(JsonElement main, string type)
        => main.TryGetProperty("defaultQuotas", out var quotas) && quotas.ValueKind == JsonValueKind.Object && quotas.TryGetProperty(type, out var quota) && quota.ValueKind == JsonValueKind.Object
            ? new SeerrQuota(Number(quota, "quotaLimit"), Number(quota, "quotaDays"))
            : new SeerrQuota(null, null);

    private static int? Number(JsonElement json, string name)
        => json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}

/// <param name="JellyfinId">Null for a user of Seerr alone, or of Plex.</param>
internal sealed record SeerrUser(int Id, string Name, Guid? JellyfinId, long Permissions, SeerrQuota Movies, SeerrQuota Series);

internal sealed record SeerrQuota(int? Limit, int? Days);

internal sealed record SeerrDefaults(long Permissions, SeerrQuota Movies, SeerrQuota Series);

/// <param name="Status">1 pending, 2 approved, 3 declined, 4 failed after the approval, 5 completed.</param>
internal sealed record SeerrRequest(
    int Id,
    int Status,
    bool IsMovie,
    bool Is4k,
    DateTime? CreatedUtc,
    DateTime? UpdatedUtc,
    int UserId,
    int? DeciderId,
    bool IgnoresQuota,
    int TmdbId,
    int? TvdbId,
    int? Season);
