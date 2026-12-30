using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Jellyfish.Plugin;

/// <summary>What the plugin's own databases share: one connection, one command at a time. user_version is the version of their tables.</summary>
public abstract class SqliteStore : IDisposable
{
    private readonly SqliteConnection _connection;

    protected SqliteStore(string path, int schemaVersion)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try
        {
            _connection.Open();
            var version = Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture);
            if (version > schemaVersion)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} has version {version}, this plugin knows up to {schemaVersion}");
            }

            Upgrade(version);
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>Held by every command; to be taken for more than one that belong together.</summary>
    protected Lock Lock { get; } = new();

    /// <summary>Reads all of it and writes a page, with the same content. Null: it can be used.</summary>
    public string? Problem()
    {
        try
        {
            lock (Lock)
            {
                foreach (var line in Query("PRAGMA quick_check", r => r.GetString(0)))
                {
                    // A value that a column should not hold is an old flaw of the data, not a damaged file.
                    if (line != "ok" && !line.Contains(" value in ", StringComparison.Ordinal) && !line.Contains("constraint failed in ", StringComparison.Ordinal))
                    {
                        return "damaged";
                    }
                }

                Execute($"PRAGMA user_version = {Convert.ToInt32(Scalar("PRAGMA user_version"), CultureInfo.InvariantCulture)}");
                return null;
            }
        }
        catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6)
        {
            return null; // Someone is copying it.
        }
        catch (SqliteException e)
        {
            return e.Message;
        }
    }

    public void Dispose()
    {
        lock (Lock)
        {
            _connection.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Brings the tables from this version (0: a new file) to the current one, and writes it. Called by the constructor.</summary>
    protected abstract void Upgrade(int version);

    protected static string Key(Guid user) => user.ToString("N", CultureInfo.InvariantCulture);

    protected static long ToNumber(DateTime utc) => new DateTimeOffset(utc).ToUnixTimeMilliseconds();

    protected static DateTime ToDate(long number) => DateTimeOffset.FromUnixTimeMilliseconds(number).UtcDateTime;

    protected static int? Number(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetInt32(column);

    protected static string? Text(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetString(column);

    protected SqliteTransaction BeginTransaction() => _connection.BeginTransaction();

    protected List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params (string Name, object? Value)[] values)
    {
        lock (Lock)
        {
            using var command = Command(sql, values);
            using var rows = command.ExecuteReader();
            var result = new List<T>();
            while (rows.Read())
            {
                result.Add(read(rows));
            }

            return result;
        }
    }

    protected object? Scalar(string sql, params (string Name, object? Value)[] values) => Scalar(null, sql, values);

    protected object? Scalar(SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] values)
    {
        lock (Lock)
        {
            using var command = Command(sql, values);
            command.Transaction = transaction;
            return command.ExecuteScalar();
        }
    }

    protected void Execute(string sql, params (string Name, object? Value)[] values) => Execute(null, sql, values);

    protected int Execute(SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] values)
    {
        lock (Lock)
        {
            using var command = Command(sql, values);
            command.Transaction = transaction;
            return command.ExecuteNonQuery();
        }
    }

    protected SqliteCommand Command(string sql, (string Name, object? Value)[] values)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}
