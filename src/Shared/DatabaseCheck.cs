using System;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Jellyfish.Engine;

/// <summary>
/// Looks at a database of the engine with the engine's own SQLite library. No other library of this process may open these
/// files, and nothing may read them byte by byte: closing them would drop the locks of the engine (docs/decisioni/0011).
/// </summary>
internal static class DatabaseCheck
{
    private const long AlmostNothing = 4 << 20;

    /// <summary>Gets or sets how to know the free bytes of the disk of a folder: the checks make it full.</summary>
    internal static Func<string, long> FreeSpace { get; set; } = folder => new DriveInfo(folder).AvailableFreeSpace;

    /// <summary>Gets or sets how to know whether somebody deleted the -wal of a database in use: the checks say so.</summary>
    internal static Func<string, bool> IsJournalDeleted { get; set; } = JournalDeleted;

    public static SQLiteConnection Open(string file, bool isNew = false)
    {
        var connection = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = file, Pooling = false, FailIfMissing = !isNew, BusyTimeout = 5000 }.ConnectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>Gets what is wrong with a database, or null. One that is only busy is not a problem.</summary>
    public static string Problem(string file)
    {
        try
        {
            using var connection = Open(file);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check";
            using var rows = command.ExecuteReader();
            string problem = null;
            while (problem is null && rows.Read())
            {
                // A value that a column should not hold is an old flaw of the data, not a damaged file.
                var line = rows.GetString(0);
                problem = line == "ok" || line.Contains(" value in ", StringComparison.Ordinal) || line.Contains("constraint failed in ", StringComparison.Ordinal) ? null : "illeggibile o danneggiato";
            }

            return problem;
        }
        catch (SQLiteException e)
        {
            return Code(e, file);
        }
    }

    /// <summary>The problem, for who reads: the remedy is chosen from the problem alone.</summary>
    public static string Describe(string problem, string file)
        => IsJournalDeleted(file) ? problem + ", il suo file -wal e' stato cancellato mentre era in uso" : problem;

    /// <summary>Whether there is anything in it: for SQLite an empty file is a sound database.</summary>
    public static bool HasTables(string file)
    {
        using var connection = Open(file);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table'";
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>
    /// Writes a page of a database, with the same content. Null: it could. One that can be read may still have no room, or no permission.
    /// </summary>
    /// <param name="known">The error that made it look. It is also the answer while someone else is writing: nothing has been learned.</param>
    public static string WriteProblem(string file, string known)
    {
        try
        {
            using var connection = Open(file);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            command.CommandText = "PRAGMA user_version = " + Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            command.ExecuteNonQuery();

            // One page may still fit in the journal when nothing else does.
            return known is nameof(SQLiteErrorCode.Full) or nameof(SQLiteErrorCode.IoErr) && IsDiskFull(file) ? nameof(SQLiteErrorCode.Full) : null;
        }
        catch (SQLiteException e)
        {
            return Code(e, file) ?? known;
        }
    }

    /// <summary>Gets the SQLite error of an exception, if it says that the file, or its disk, cannot be used.</summary>
    public static string Code(Exception error)
    {
        for (; error is not null; error = error.InnerException)
        {
            // The low byte is the error, the rest its detail.
            if (error is SQLiteException sqlite && (SQLiteErrorCode)((int)sqlite.ResultCode & 0xff) is var code
                && code is SQLiteErrorCode.IoErr or SQLiteErrorCode.Corrupt or SQLiteErrorCode.NotADb or SQLiteErrorCode.Full or SQLiteErrorCode.ReadOnly or SQLiteErrorCode.CantOpen)
            {
                return code.ToString();
            }
        }

        return null;
    }

    /// <summary>The same, for a known file: on a full disk SQLite may fail with a plain I/O error, for which the remedy would be another.</summary>
    public static string Code(Exception error, string file)
        => Code(error) is { } code ? code == nameof(SQLiteErrorCode.IoErr) && IsDiskFull(file) ? nameof(SQLiteErrorCode.Full) : code : null;

    private static bool IsDiskFull(string file)
    {
        try
        {
            return FreeSpace(Path.GetDirectoryName(Path.GetFullPath(file))) < AlmostNothing;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    // Linux only: the files this process still holds open after somebody deleted them.
    private static bool JournalDeleted(string file)
    {
        try
        {
            return OperatingSystem.IsLinux()
                && Directory.EnumerateFileSystemEntries("/proc/self/fd").Any(f => new FileInfo(f).LinkTarget == file + "-wal (deleted)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
