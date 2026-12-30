using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;

namespace Jellyfish.Plugin;

/// <summary>
/// preferences.db (docs/decisioni/0010): notifications, watchlists and the Discover page. Apart from jellyfish.db, so that an earlier version of the
/// plugin still opens that one. It holds the token of the Telegram bot, which never leaves the server.
/// </summary>
public sealed class PreferenceStore : SqliteStore
{
    public const int MaxWatched = 2000;
    private const int SchemaVersion = 1;

    public PreferenceStore(string path)
        : base(path, SchemaVersion)
    {
    }

    protected override void Upgrade(int version)
    {
        if (version == 0)
        {
            Execute($"""
                BEGIN;
                CREATE TABLE Settings (Name TEXT PRIMARY KEY, Value TEXT NOT NULL) WITHOUT ROWID;
                CREATE TABLE TelegramChats (UserId TEXT PRIMARY KEY, Value TEXT NOT NULL) WITHOUT ROWID;
                CREATE TABLE Followed (RequestId INTEGER PRIMARY KEY, State TEXT NOT NULL);
                CREATE TABLE Watchlist (
                    UserId TEXT NOT NULL, Type TEXT NOT NULL, TitleId INTEGER NOT NULL, TmdbId INTEGER, Title TEXT NOT NULL, Year INTEGER NOT NULL, CreatedUtc INTEGER NOT NULL,
                    PRIMARY KEY (UserId, Type, TitleId)) WITHOUT ROWID;
                CREATE TABLE Rows (Id INTEGER PRIMARY KEY AUTOINCREMENT, Position INTEGER NOT NULL, Type TEXT NOT NULL, Enabled INTEGER NOT NULL, Title TEXT, Data TEXT);
                CREATE TABLE WatchlistImported (UserId TEXT NOT NULL, Type TEXT NOT NULL, TitleId INTEGER NOT NULL, PRIMARY KEY (UserId, Type, TitleId)) WITHOUT ROWID;
                PRAGMA user_version = {SchemaVersion};
                COMMIT;
                """);
        }
    }

    public T? Find<T>(string name)
        where T : class
        => Scalar("SELECT Value FROM Settings WHERE Name = $name", ("$name", name)) is string value ? JsonSerializer.Deserialize<T>(value) : null;

    public void Save<T>(string name, T value)
        => Execute("INSERT OR REPLACE INTO Settings VALUES ($name, $value)", ("$name", name), ("$value", JsonSerializer.Serialize(value)));

    public void Delete(string name) => Execute("DELETE FROM Settings WHERE Name = $name", ("$name", name));

    public IReadOnlyDictionary<Guid, TelegramChat> Chats()
        => Query("SELECT UserId, Value FROM TelegramChats", r => (Id: Guid.Parse(r.GetString(0)), Chat: JsonSerializer.Deserialize<TelegramChat>(r.GetString(1))!)).ToDictionary(c => c.Id, c => c.Chat);

    public void SaveChat(Guid user, TelegramChat chat)
        => Execute("INSERT OR REPLACE INTO TelegramChats VALUES ($user, $value)", ("$user", Key(user)), ("$value", JsonSerializer.Serialize(chat)));

    public void DeleteChat(Guid user) => Execute("DELETE FROM TelegramChats WHERE UserId = $user", ("$user", Key(user)));

    /// <summary>What was last known of the approved requests, one of the states of <see cref="Follow"/>.</summary>
    public IReadOnlyDictionary<long, string> Followed()
        => Query("SELECT RequestId, State FROM Followed", r => (Id: r.GetInt64(0), State: r.GetString(1))).ToDictionary(f => f.Id, f => f.State);

    public void SetFollowed(long request, string state)
        => Execute("INSERT OR REPLACE INTO Followed VALUES ($id, $state)", ("$id", request), ("$state", state));

    /// <summary>False when it is already known.</summary>
    public bool StartFollowing(long request, string state)
        => Execute(null, "INSERT OR IGNORE INTO Followed VALUES ($id, $state)", ("$id", request), ("$state", state)) > 0;

    /// <summary>False when it is no longer in that state: someone else has already told.</summary>
    public bool Advance(long request, string from, string to)
        => Execute(null, "UPDATE Followed SET State = $to WHERE RequestId = $id AND State = $from", ("$id", request), ("$from", from), ("$to", to)) > 0;

    public void StopFollowing(long request) => Execute("DELETE FROM Followed WHERE RequestId = $id", ("$id", request));

    public void StopFollowing() => Execute("DELETE FROM Followed");

    /// <summary>The last added first.</summary>
    public IReadOnlyList<WatchedTitle> Watchlist(Guid user)
        => Query(
            "SELECT Type, TitleId, TmdbId, Title, Year, CreatedUtc FROM Watchlist WHERE UserId = $user ORDER BY CreatedUtc DESC, Type, TitleId",
            r => new WatchedTitle(r.GetString(0), r.GetInt32(1), Number(r, 2), r.GetString(3), r.GetInt32(4), ToDate(r.GetInt64(5))),
            ("$user", Key(user)));

    /// <summary>Adding it again changes nothing.</summary>
    public void Watch(Guid user, WatchedTitle title)
    {
        lock (Lock)
        {
            var isThere = Scalar("SELECT 1 FROM Watchlist WHERE UserId = $user AND Type = $type AND TitleId = $title", ("$user", Key(user)), ("$type", title.Type), ("$title", title.TitleId)) is not null;
            if (!isThere && Convert.ToInt32(Scalar("SELECT COUNT(*) FROM Watchlist WHERE UserId = $user", ("$user", Key(user))), CultureInfo.InvariantCulture) >= MaxWatched)
            {
                throw new JellyfishRequestException(StatusCodes.Status409Conflict, "The list is full");
            }

            Add(null, user, title);
        }
    }

    public void Unwatch(Guid user, string type, int titleId)
        => Execute("DELETE FROM Watchlist WHERE UserId = $user AND Type = $type AND TitleId = $title", ("$user", Key(user)), ("$type", type), ("$title", titleId));

    /// <summary>Whether it is in the list, or was imported and then removed here.</summary>
    public bool IsWatchKnown(Guid user, string type, int titleId)
        => Scalar(
            """
            SELECT 1 FROM Watchlist WHERE UserId = $user AND Type = $type AND TitleId = $title
            UNION ALL SELECT 1 FROM WatchlistImported WHERE UserId = $user AND Type = $type AND TitleId = $title LIMIT 1
            """,
            ("$user", Key(user)),
            ("$type", type),
            ("$title", titleId)) is not null;

    /// <summary>False when it is known: importing again must not bring back what was removed.</summary>
    public bool ImportWatch(Guid user, WatchedTitle title)
    {
        lock (Lock)
        {
            if (IsWatchKnown(user, title.Type, title.TitleId))
            {
                return false;
            }

            using var transaction = BeginTransaction();
            Add(transaction, user, title);
            Execute(transaction, "INSERT INTO WatchlistImported VALUES ($user, $type, $title)", ("$user", Key(user)), ("$type", title.Type), ("$title", title.TitleId));
            transaction.Commit();
            return true;
        }
    }

    /// <summary>The rows of the Discover page in their order; none until somebody changes them.</summary>
    public IReadOnlyList<DiscoverRow> Rows()
        => Query("SELECT Id, Type, Enabled, Title, Data FROM Rows ORDER BY Position", r => new DiscoverRow(r.GetInt32(0), r.GetString(1), r.GetBoolean(2), Text(r, 3), Text(r, 4)));

    /// <summary>Replaces them all. A row that is still there keeps its number, and a number is never used again: a page may have it in its address.</summary>
    public void SaveRows(IReadOnlyList<DiscoverRow> rows)
    {
        lock (Lock)
        {
            var known = Rows().ToDictionary(r => r.Id, r => r.Type);
            using var transaction = BeginTransaction();
            Execute(transaction, "DELETE FROM Rows");
            var used = new HashSet<int>();
            foreach (var (position, row) in rows.Index())
            {
                var keeps = known.GetValueOrDefault(row.Id) == row.Type && used.Add(row.Id);
                Execute(
                    transaction,
                    "INSERT INTO Rows VALUES ($id, $position, $type, $enabled, $title, $data)",
                    ("$id", keeps ? row.Id : null),
                    ("$position", position),
                    ("$type", row.Type),
                    ("$enabled", row.Enabled),
                    ("$title", row.Title),
                    ("$data", row.Data));
            }

            transaction.Commit();
        }
    }

    public void DeleteRows() => Execute("DELETE FROM Rows");

    public void DeleteUser(Guid user)
        => Execute("DELETE FROM TelegramChats WHERE UserId = $user; DELETE FROM Watchlist WHERE UserId = $user; DELETE FROM WatchlistImported WHERE UserId = $user", ("$user", Key(user)));

    private void Add(SqliteTransaction? transaction, Guid user, WatchedTitle title)
        => Execute(
            transaction,
            "INSERT OR IGNORE INTO Watchlist VALUES ($user, $type, $title, $tmdb, $name, $year, $created)",
            ("$user", Key(user)),
            ("$type", title.Type),
            ("$title", title.TitleId),
            ("$tmdb", title.TmdbId),
            ("$name", title.Name),
            ("$year", title.Year),
            ("$created", ToNumber(title.CreatedUtc)));
}

/// <param name="TitleId">TMDB id of a movie, TVDB id of a series.</param>
/// <param name="Name">What to show while TMDB does not answer.</param>
public sealed record WatchedTitle(string Type, int TitleId, int? TmdbId, string Name, int Year, DateTime CreatedUtc);

/// <summary>States of <see cref="PreferenceStore.Followed"/>.</summary>
public static class Follow
{
    public const string Waiting = "waiting";

    // Seen once with a problem: it is told only if it is still there at the next look.
    public const string Failing = "failing";
    public const string Failed = "failed";
    public const string Available = "available";
}
