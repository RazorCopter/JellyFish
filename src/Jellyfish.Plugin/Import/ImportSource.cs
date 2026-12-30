using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace Jellyfish.Plugin;

/// <summary>
/// A database of a previous installation. The original is only read, byte by byte, into a private copy: opening a SQLite
/// file, even for reading, may write next to it. The copy holds secrets and is deleted as soon as it is closed.
/// </summary>
public sealed class ImportSource : IDisposable
{
    /// <summary>How many tables there are: for SQLite an empty file is a sound database.</summary>
    internal const string HasTables = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table'";

    private readonly SqliteConnection _connection;
    private readonly string _folder;

    private ImportSource(SqliteConnection connection, string folder)
    {
        _connection = connection;
        _folder = folder;
    }

    /// <param name="workFolder">Private folder of the plugin, for the copy.</param>
    public static ImportSource Open(string file, string workFolder)
    {
        var folder = Path.Combine(workFolder, Guid.NewGuid().ToString("N"));
        SqliteConnection? connection = null;
        try
        {
            PrivateFiles.CreateFolder(workFolder);
            PrivateFiles.CreateFolder(folder);

            var copy = Path.Combine(folder, "copy.db");
            Copy(file, copy);

            // What the program had not yet merged into the main file.
            if (File.Exists(file + "-wal"))
            {
                Copy(file + "-wal", copy + "-wal");
            }

            PrivateFiles.RestrictFiles(folder);

            connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString());
            connection.Open();
            var source = new ImportSource(connection, folder);
            return source.Query("PRAGMA quick_check(1)", r => r.Text("quick_check")).FirstOrDefault() == "ok"
                ? source
                : throw new ImportSourceException(ImportReason.Damaged);
        }
        catch (Exception e)
        {
            connection?.Dispose();
            Delete(folder);
            throw e switch
            {
                ImportSourceException => e,
                SqliteException => new ImportSourceException(ImportReason.Damaged),
                FileNotFoundException or DirectoryNotFoundException => new ImportSourceException(ImportReason.SourceNotFound),
                IOException or UnauthorizedAccessException => new ImportSourceException(ImportReason.Unreadable),
                _ => e
            };
        }
    }

    /// <summary>The original programs may also use PostgreSQL: then the SQLite file is an old one.</summary>
    public static void RefusePostgres(string configFile)
    {
        if (!File.Exists(configFile))
        {
            return;
        }

        try
        {
            using var reader = XmlReader.Create(configFile, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            if (!string.IsNullOrWhiteSpace(XDocument.Load(reader).Root?.Element("PostgresHost")?.Value))
            {
                throw new ImportSourceException(ImportReason.Postgres);
            }
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            throw new ImportSourceException(ImportReason.Unreadable, "config.xml");
        }
    }

    public bool HasTable(string table)
        => Query("SELECT 1 AS Found FROM sqlite_master WHERE type = 'table' AND name = $name", r => r.Number("Found"), ("$name", table)).Count > 0;

    public bool HasColumn(string table, string column)
        => Query("SELECT 1 AS Found FROM pragma_table_info($table) WHERE name = $name", r => r.Number("Found"), ("$table", table), ("$name", column)).Count > 0;

    /// <param name="table">A name written in this plugin, never one read from outside.</param>
    public int Count(string table)
    {
        // Every installation has one collection for each saga even if nobody follows it.
        var where = table switch { "Collections" => " WHERE Monitored = 1", _ => string.Empty };
        return HasTable(table) ? Query($"SELECT COUNT(*) AS Found FROM \"{table}\"{where}", r => r.Number("Found"))[0] : 0;
    }

    public List<T> Query<T>(string sql, Func<ImportRow, T> read, params (string Name, object Value)[] values)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
        {
            command.Parameters.AddWithValue(name, value);
        }

        using var rows = command.ExecuteReader();
        var row = new ImportRow(rows);
        var result = new List<T>();
        while (rows.Read())
        {
            result.Add(read(row));
        }

        return result;
    }

    public void Dispose()
    {
        _connection.Dispose();
        Delete(_folder);
    }

    /// <summary>
    /// Copies a database that is in use, with what is still in its journal, and checks the copy. Never for the database of an
    /// engine that was loaded in this process: see <see cref="Module{T}.BackupDatabaseAsync"/>.
    /// </summary>
    public static void Backup(string file, string copy)
    {
        using var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        using var to = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString());
        from.Open();
        to.Open();

        // Who is using it may be writing right now: unlike a command, a copy does not try again on its own.
        using var wait = from.CreateCommand();
        wait.CommandText = "PRAGMA busy_timeout = 30000";
        wait.ExecuteNonQuery();
        from.BackupDatabase(to);

        using var check = to.CreateCommand();
        check.CommandText = HasTables;
        if (check.ExecuteScalar() is not > 0L)
        {
            throw new InvalidDataException("The copy of the database is empty");
        }

        check.CommandText = "PRAGMA quick_check";
        using var rows = check.ExecuteReader();
        while (rows.Read())
        {
            // A value that a column should not hold is an old flaw of the data, not a damaged file.
            var line = rows.GetString(0);
            if (line != "ok" && !line.Contains(" value in ", StringComparison.Ordinal) && !line.Contains("constraint failed in ", StringComparison.Ordinal))
            {
                throw new InvalidDataException("The copy of the database is damaged");
            }
        }
    }

    /// <summary>Also for what a crash left behind.</summary>
    public static void Delete(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    private static void Copy(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
        source.CopyTo(target);
    }
}

/// <summary>SQLite does not enforce the type of its columns: a value of another type counts as missing, or is converted.</summary>
public sealed class ImportRow(SqliteDataReader reader)
{
    public string? Text(string column)
    {
        var value = Value(column);
        return value is null or byte[] ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    public int? OptionalNumber(string column) => Long(column) is { } value and >= int.MinValue and <= int.MaxValue ? (int)value : null;

    public int Number(string column) => OptionalNumber(column) ?? 0;

    public long? Long(string column) => Value(column) switch
    {
        long number => number,
        double number and > -9e18 and < 9e18 => (long)number,
        string text when long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number,
        _ => null
    };

    public double? Real(string column) => Value(column) switch
    {
        double number => number,
        long number => number,
        string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
        _ => null
    };

    public bool Flag(string column) => Number(column) != 0;

    /// <summary>All these programs write UTC dates, with or without saying so.</summary>
    public DateTime? Date(string column)
        => DateTime.TryParse(Text(column), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
            && date.Year > 1
                ? date
                : null;

    private object? Value(string column)
    {
        var value = reader.GetValue(reader.GetOrdinal(column));
        return value is DBNull ? null : value;
    }
}

/// <summary>Why a whole source cannot be imported.</summary>
public sealed class ImportSourceException(string reason, string? detail = null) : Exception(reason)
{
    public string Reason { get; } = reason;

    public string? Detail { get; } = detail;
}
