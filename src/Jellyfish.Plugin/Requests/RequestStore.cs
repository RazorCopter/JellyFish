using System.Globalization;
using System.Text.Json;
using Jellyfish.Contracts;
using Microsoft.Data.Sqlite;

namespace Jellyfish.Plugin;

/// <summary>The plugin's own database (jellyfish.db): requests and what each user may ask. Never Jellyfin's one.</summary>
public sealed class RequestStore : SqliteStore
{
    private const int SchemaVersion = 2;
    private const string DefaultPolicy = "";
    private const string Columns = "Id, UserId, Type, TitleId, Season, Episode, Title, Year, PosterUrl, Rating, Tags, Units, Status, CreatedUtc, DecidedUtc, DecidedBy";

    public RequestStore(string path)
        : base(path, SchemaVersion)
    {
    }

    protected override void Upgrade(int version)
    {
        if (version == 0)
        {
            Execute("""
                BEGIN;
                CREATE TABLE Requests (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, Type TEXT NOT NULL, TitleId INTEGER NOT NULL,
                    Season INTEGER, Episode INTEGER, Title TEXT NOT NULL, Year INTEGER NOT NULL, PosterUrl TEXT, Rating TEXT, Tags TEXT NOT NULL,
                    Units INTEGER NOT NULL, Status TEXT NOT NULL, CreatedUtc INTEGER NOT NULL, DecidedUtc INTEGER, DecidedBy TEXT);
                CREATE INDEX RequestsByUser ON Requests (UserId, CreatedUtc);
                CREATE INDEX RequestsByStatus ON Requests (Status, CreatedUtc);
                CREATE TABLE Policies (
                    UserId TEXT PRIMARY KEY, CanRequest INTEGER NOT NULL, AutoApprove INTEGER NOT NULL,
                    MovieLimit INTEGER, MovieDays INTEGER NOT NULL, SeasonLimit INTEGER, SeasonDays INTEGER NOT NULL);
                PRAGMA user_version = 1;
                COMMIT;
                """);
        }

        // Remembers what was imported, even once deleted or changed here: importing again must not bring it back.
        if (version < 2)
        {
            Execute($"""
                BEGIN;
                CREATE TABLE Imported (
                    UserId TEXT NOT NULL, Type TEXT NOT NULL, TitleId INTEGER NOT NULL, Season INTEGER NOT NULL, CreatedUtc INTEGER NOT NULL,
                    PRIMARY KEY (UserId, Type, TitleId, Season, CreatedUtc)) WITHOUT ROWID;
                PRAGMA user_version = {SchemaVersion};
                COMMIT;
                """);
        }
    }

    public long Add(StoredRequest request) => Add(request, null);

    private long Add(StoredRequest request, SqliteTransaction? transaction)
        => (long)Scalar(
            transaction,
            """
            INSERT INTO Requests (UserId, Type, TitleId, Season, Episode, Title, Year, PosterUrl, Rating, Tags, Units, Status, CreatedUtc)
            VALUES ($user, $type, $title, $season, $episode, $name, $year, $poster, $rating, $tags, $units, $status, $created) RETURNING Id
            """,
            ("$user", Key(request.UserId)),
            ("$type", request.Type),
            ("$title", request.TitleId),
            ("$season", request.Scope.Season),
            ("$episode", request.Scope.Episode),
            ("$name", request.Title),
            ("$year", request.Year),
            ("$poster", request.PosterUrl),
            ("$rating", request.Rating),
            ("$tags", JsonSerializer.Serialize(request.Tags)),
            ("$units", request.Units),
            ("$status", request.Status),
            ("$created", ToNumber(request.CreatedUtc)))!;

    /// <summary>
    /// True when the request was imported before, or the user already has the same one here. A declined one does not count,
    /// as when asking again.
    /// </summary>
    public bool IsKnown(StoredRequest request)
        => Scalar(
            """
            SELECT 1 WHERE EXISTS (SELECT 1 FROM Imported WHERE UserId = $user AND Type = $type AND TitleId = $title AND Season = $key AND CreatedUtc = $created)
                OR EXISTS (SELECT 1 FROM Requests WHERE UserId = $user AND Type = $type AND TitleId = $title AND Season IS $season AND Episode IS NULL AND Status <> 'declined')
            """,
            ImportKey(request)) is not null;

    /// <summary>Adds a request of a previous installation as it was, already decided if so. False: it is known.</summary>
    public bool Import(StoredRequest request)
    {
        lock (Lock)
        {
            if (IsKnown(request))
            {
                return false;
            }

            using var transaction = BeginTransaction();
            var id = Add(request, transaction);
            using var decision = Command(
                "UPDATE Requests SET DecidedUtc = $decided, DecidedBy = $by WHERE Id = $id",
                [("$decided", request.DecidedUtc is { } decided ? ToNumber(decided) : null), ("$by", request.DecidedBy is { } by ? Key(by) : null), ("$id", id)]);
            decision.Transaction = transaction;
            decision.ExecuteNonQuery();
            using var memory = Command("INSERT INTO Imported VALUES ($user, $type, $title, $key, $created)", ImportKey(request)[..^1]);
            memory.Transaction = transaction;
            memory.ExecuteNonQuery();
            transaction.Commit();
            return true;
        }
    }

    public StoredRequest? Find(long id) => Read("WHERE Id = $id", ("$id", id)).FirstOrDefault();

    public IReadOnlyList<StoredRequest> OfUser(Guid user, int limit)
        => Read("WHERE UserId = $user ORDER BY CreatedUtc DESC, Id DESC LIMIT $limit", ("$user", Key(user)), ("$limit", limit));

    public IReadOnlyList<StoredRequest> PendingOfUser(Guid user)
        => Read("WHERE Status = 'pending' AND UserId = $user", ("$user", Key(user)));

    public IReadOnlyList<StoredRequest> PendingOfTitle(string type, int titleId)
        => Read("WHERE Status = 'pending' AND Type = $type AND TitleId = $title", ("$type", type), ("$title", titleId));

    /// <summary>The oldest first: who asked before is answered before.</summary>
    public IReadOnlyList<StoredRequest> Pending(int limit)
        => Read("WHERE Status = 'pending' ORDER BY CreatedUtc, Id LIMIT $limit", ("$limit", limit));

    public IReadOnlyList<StoredRequest> Approved() => Read("WHERE Status = 'approved'");

    public IReadOnlyList<StoredRequest> Decided(int limit)
        => Read("WHERE Status <> 'pending' ORDER BY DecidedUtc DESC, Id DESC LIMIT $limit", ("$limit", limit));

    public void Decide(long id, string status, Guid? by)
        => Execute(
            "UPDATE Requests SET Status = $status, DecidedUtc = $now, DecidedBy = $by WHERE Id = $id",
            ("$status", status),
            ("$now", ToNumber(DateTime.UtcNow)),
            ("$by", by is { } user ? Key(user) : null),
            ("$id", id));

    public void Delete(long id) => Execute("DELETE FROM Requests WHERE Id = $id", ("$id", id));

    /// <summary>What the user asked since a moment: movies, or seasons. A declined request does not count.</summary>
    public int Used(Guid user, string type, DateTime sinceUtc)
        => Convert.ToInt32(
            Scalar(
                "SELECT COALESCE(SUM(Units), 0) FROM Requests WHERE UserId = $user AND Type = $type AND Status <> 'declined' AND CreatedUtc > $since",
                ("$user", Key(user)),
                ("$type", type),
                ("$since", ToNumber(sinceUtc))),
            CultureInfo.InvariantCulture);

    /// <param name="user">Null stands for who has no policy of their own.</param>
    public JellyfishRequestPolicy? FindPolicy(Guid? user)
        => Query(
            "SELECT CanRequest, AutoApprove, MovieLimit, MovieDays, SeasonLimit, SeasonDays FROM Policies WHERE UserId = $user",
            r => new JellyfishRequestPolicy(r.GetBoolean(0), r.GetBoolean(1), Number(r, 2), r.GetInt32(3), Number(r, 4), r.GetInt32(5)),
            ("$user", PolicyKey(user))).FirstOrDefault();

    public void SavePolicy(Guid? user, JellyfishRequestPolicy policy)
        => Execute(
            "INSERT OR REPLACE INTO Policies VALUES ($user, $can, $auto, $movies, $movieDays, $seasons, $seasonDays)",
            ("$user", PolicyKey(user)),
            ("$can", policy.CanRequest),
            ("$auto", policy.AutoApprove),
            ("$movies", policy.MovieLimit),
            ("$movieDays", policy.MovieDays),
            ("$seasons", policy.SeasonLimit),
            ("$seasonDays", policy.SeasonDays));

    public void DeletePolicy(Guid user) => Execute("DELETE FROM Policies WHERE UserId = $user", ("$user", Key(user)));

    public void DeleteUser(Guid user)
        => Execute("DELETE FROM Requests WHERE UserId = $user; DELETE FROM Policies WHERE UserId = $user; DELETE FROM Imported WHERE UserId = $user", ("$user", Key(user)));

    /// <summary>The whole series, which has no season, is -1 in the key: the specials are 0.</summary>
    private static (string Name, object? Value)[] ImportKey(StoredRequest request)
        =>
        [
            ("$user", Key(request.UserId)),
            ("$type", request.Type),
            ("$title", request.TitleId),
            ("$key", request.Scope.Season ?? -1),
            ("$created", ToNumber(request.CreatedUtc)),
            ("$season", request.Scope.Season)
        ];

    private static string PolicyKey(Guid? user) => user is { } id ? Key(id) : DefaultPolicy;

    private List<StoredRequest> Read(string where, params (string Name, object? Value)[] values)
        => Query(
            $"SELECT {Columns} FROM Requests {where}",
            r => new StoredRequest(
                r.GetInt64(0),
                Guid.Parse(r.GetString(1)),
                r.GetString(2),
                r.GetInt32(3),
                new JellyfishEpisodeScope(Number(r, 4), Number(r, 5)),
                r.GetString(6),
                r.GetInt32(7),
                Text(r, 8),
                Text(r, 9),
                JsonSerializer.Deserialize<string[]>(r.GetString(10)) ?? [],
                r.GetInt32(11),
                r.GetString(12),
                ToDate(r.GetInt64(13)),
                r.IsDBNull(14) ? null : ToDate(r.GetInt64(14)),
                Text(r, 15) is { } by ? Guid.Parse(by) : null),
            values);
}

/// <param name="TitleId">TMDB id of a movie, TVDB id of a series.</param>
/// <param name="Rating">As it was when asked, with the tags: the parental limits also hold for the list.</param>
/// <param name="Units">What it takes from the limit: movies, or seasons.</param>
/// <param name="Status">pending, approved or declined.</param>
public sealed record StoredRequest(
    long Id,
    Guid UserId,
    string Type,
    int TitleId,
    JellyfishEpisodeScope Scope,
    string Title,
    int Year,
    string? PosterUrl,
    string? Rating,
    IReadOnlyList<string> Tags,
    int Units,
    string Status,
    DateTime CreatedUtc,
    DateTime? DecidedUtc = null,
    Guid? DecidedBy = null);
