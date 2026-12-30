using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Jellyfish.Contracts;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Copies the databases of Jellyfish once a day, checks each copy and deletes the old ones (docs/decisioni/0012). A copy is a folder of
/// data/jellyfish/copie, and has its final name only once it is complete and sound. It holds the keys and passwords of the modules, as the originals do.
/// Putting one back is up to deploy/prod/aggiorna.sh, with the server closed.
/// </summary>
public sealed class CopyService : BackgroundService
{
    public const string FolderName = "copie";
    private const string PartSuffix = ".parte";
    private const string ListName = "copia.json";

    // How small a file must have become to be told: less than half, and not for a few pages.
    private const long SmallDifference = 256 << 10;

    // Never the last space of the disk: the databases need it more than their copies.
    private const long SpaceToLeave = 500L << 20;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly EngineManager _engines;
    private readonly ILogger<CopyService> _logger;
    private readonly string _data;
    private readonly string _folder;

    // Not only of this service: after a restart from the interface the one before may still be ending its copy.
    private readonly SemaphoreSlim _running;

    // The start of the server is heavy enough by itself.
    private readonly TimeSpan _first = TimeSpan.FromMinutes(10);
    private readonly TimeSpan _look = TimeSpan.FromHours(1);
    private volatile JellyfishCopyFailure? _failure;

    public CopyService(EngineManager engines, IApplicationPaths paths, ILogger<CopyService> logger)
    {
        _engines = engines;
        _logger = logger;
        _data = Path.Combine(paths.DataPath, "jellyfish");
        _folder = Path.Combine(_data, FolderName);
        _running = ProcessWide.Gate("Jellyfish.Copies." + _folder);

        // For the tests only: how many seconds to wait. The rest is the same.
        if (int.TryParse(Environment.GetEnvironmentVariable("JELLYFISH_COPIES_SECONDS"), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            _first = _look = TimeSpan.FromSeconds(seconds);
        }
    }

    /// <summary>Gets or sets how to know the free bytes of the disk of a folder: the checks make it full.</summary>
    internal Func<string, long> FreeSpace { get; set; } = folder => new DriveInfo(folder).AvailableFreeSpace;

    /// <summary>The partial ones too, the last first.</summary>
    public JellyfishCopies List()
    {
        try
        {
            return new(
                Copies().Select(c => (Moment: c, Folder: FolderOf(c))).Concat(PartialCopies().Select(c => (Moment: c, Folder: FolderOf(c) + CopyRules.Partial)))
                    .OrderByDescending(c => c.Moment).Select(c => Read(c.Folder)).OfType<JellyfishCopy>().ToList(),
                _failure);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new([], new JellyfishCopyFailure(DateTime.UtcNow, Reason(e)));
        }
    }

    /// <summary>Makes a copy now. A database that cannot be copied does not stop the others: the copy is then a partial one.</summary>
    /// <param name="accept">Nothing to warn about: this one is what the next ones are compared with.</param>
    public async Task<JellyfishCopy> MakeAsync(CancellationToken cancellationToken, bool accept = false)
    {
        if (!_engines.Started.IsCompleted)
        {
            throw new JellyfishRequestException(StatusCodes.Status409Conflict, "The modules are still starting");
        }

        if (!await _running.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
        {
            throw new JellyfishRequestException(StatusCodes.Status409Conflict, "A copy is already being made");
        }

        try
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _engines.Stopping);
            var whole = LastWhole();
            var copy = await CopyAsync(accept ? null : whole, ending.Token).ConfigureAwait(false);
            if (copy.Missing is { Count: > 0 } missing)
            {
                var reason = string.Join("; ", missing.Select(m => m.Reason));
                _failure = new JellyfishCopyFailure(DateTime.UtcNow, reason);
                _logger.LogError("Databases copied only in part, {Name}: {Reason}", copy.Name, reason);
            }
            else
            {
                _failure = null;
                _logger.LogInformation("Databases copied and checked: {Name}, {Size} MB", copy.Name, copy.Size >> 20);
            }

            foreach (var warning in copy.Warnings ?? [])
            {
                _logger.LogWarning("Copy {Name}: {Warning}. The last whole copy, {Whole}, is kept", copy.Name, warning, whole?.Name);
            }

            Rotate();
            return copy;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Tell(e);
            throw;
        }
        finally
        {
            _running.Release();
        }
    }

    /// <summary>Looks every hour whether a copy is due: so one that failed is tried again, and restarts do not count.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _engines.Started.WaitAsync(stoppingToken).ConfigureAwait(false);
        await Task.Delay(_first, stoppingToken).ConfigureAwait(false);
        while (true)
        {
            try
            {
                if (CopyRules.IsDue(Copies(), PartialCopies(), DateTime.UtcNow) && Sources().Count > 0)
                {
                    await MakeAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                // Whatever escaped from here would close the server. The same words as MakeAsync, which may have told already: here its folder could not even be read.
                if (_failure?.Reason != Reason(e))
                {
                    Tell(e);
                }
            }

            await Task.Delay(_look, stoppingToken).ConfigureAwait(false);
        }
    }

    private static string Reason(Exception e) => e switch
    {
        JellyfishRequestException known => known.Message,
        UnauthorizedAccessException => $"The folder {FolderName} cannot be read or written: check its owner and permissions",
        _ => e.GetType().Name
    };

    private void Tell(Exception e)
    {
        var reason = Reason(e);
        _failure = new JellyfishCopyFailure(DateTime.UtcNow, reason);
        _logger.LogError("Databases NOT copied, the copies made before are kept: {Reason}", reason);
    }

    private static void CopyFile(string from, string to)
    {
        using var source = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var target = new FileStream(to, FileMode.CreateNew, FileAccess.ReadWrite);
        source.CopyTo(target);
        target.Flush(true);
    }

    /// <summary>Reads all of a copy, and leaves it as one file, without a journal next to it.</summary>
    private static void Check(string copy, string name)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode = DELETE";
            command.ExecuteNonQuery();
            command.CommandText = ImportSource.HasTables;
            if (command.ExecuteScalar() is not > 0L)
            {
                throw new JellyfishRequestException(StatusCodes.Status500InternalServerError, $"The copy of {name} is empty");
            }

            command.CommandText = "PRAGMA integrity_check(100000)";
            using var rows = command.ExecuteReader();
            var isSound = true;
            while (rows.Read())
            {
                // A value that a column should not hold is an old flaw of the data, not a damaged file.
                var line = rows.GetString(0);
                isSound &= line == "ok" || line.Contains(" value in ", StringComparison.Ordinal) || line.Contains("constraint failed in ", StringComparison.Ordinal);
            }

            if (isSound)
            {
                return;
            }
        }
        catch (SqliteException e) when (e.SqliteErrorCode is 11 or 26)
        {
            // SQLITE_CORRUPT, SQLITE_NOTADB: the same answer as above.
        }

        throw new JellyfishRequestException(StatusCodes.Status500InternalServerError, $"{name} is damaged: put back a copy made before");
    }

    private static JellyfishRequestException NoSpace() => new(StatusCodes.Status507InsufficientStorage, "Not enough space on the disk");

    /// <summary>Whether an error, of the system or of any SQLite library, says that the disk is full.</summary>
    private static bool IsDiskFull(Exception? error)
    {
        const int SqliteFull = 13;
        for (; error is not null; error = error.InnerException)
        {
            // Each engine has its own exceptions, but all of them derive from the one of the framework. ENOSPC; ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL.
            if (error is SqliteException { SqliteErrorCode: SqliteFull }
                || (error is System.Data.Common.DbException other and not SqliteException && (other.ErrorCode & 0xff) == SqliteFull)
                || (error is IOException && (OperatingSystem.IsWindows() ? error.HResult is unchecked((int)0x80070027) or unchecked((int)0x80070070) : error.HResult == 28)))
            {
                return true;
            }
        }

        return false;
    }

    private static JellyfishCopyFile Describe(string file)
    {
        using var stream = File.OpenRead(file);
        return new JellyfishCopyFile(Path.GetFileName(file), stream.Length, Convert.ToHexStringLower(SHA256.HashData(stream)));
    }

    private IEnumerable<DateTime> Copies() => Moments(CopyRules.Moment);

    private IEnumerable<DateTime> PartialCopies() => Moments(CopyRules.PartialMoment);

    private IEnumerable<DateTime> Moments(Func<string, DateTime?> read)
        => Directory.Exists(_folder) ? Directory.EnumerateDirectories(_folder).Select(f => read(Path.GetFileName(f))).OfType<DateTime>() : [];

    /// <summary>The last copy that lacks nothing, and in which nothing had become small.</summary>
    private JellyfishCopy? LastWhole()
        => Copies().Where(c => CopyRules.IsPast(c, DateTime.UtcNow)).OrderDescending().Select(c => Read(FolderOf(c))).FirstOrDefault(c => c is { Warnings: null or { Count: 0 } });

    /// <summary>What a database deleted, or emptied, by mistake looks like: by itself its copy is sound.</summary>
    private static List<string> Compare(JellyfishCopy before, IReadOnlyList<JellyfishCopyFile> files, IEnumerable<string> known)
        => before.Files.ExceptBy(known, f => f.Name).Select(f =>
        {
            var now = files.FirstOrDefault(n => n.Name == f.Name);
            return now is null ? f.Name + " is no longer there"
                : now.Size < f.Size / 2 && f.Size - now.Size >= SmallDifference ? $"{f.Name} was {f.Size >> 10} KB and is now {now.Size >> 10}"
                : null;
        }).OfType<string>().ToList();

    private string FolderOf(DateTime moment) => Path.Combine(_folder, moment.ToString(CopyRules.Format, CultureInfo.InvariantCulture));

    /// <summary>The databases there are, each with who may open it: the module for its own (docs/decisioni/0011), this library for ours.</summary>
    private List<(string File, Func<string, string, CancellationToken, Task> Copy)> Sources()
    {
        static Task Ours(string file, string copy, CancellationToken cancellationToken) => Task.Run(() => ImportSource.Backup(file, copy), cancellationToken);
        return new (string File, Func<string, string, CancellationToken, Task> Copy)[]
        {
            (Path.Combine("radarr", "radarr.db"), _engines.Movies.BackupDatabaseAsync),
            (Path.Combine("sonarr", "sonarr.db"), _engines.Series.BackupDatabaseAsync),
            (Path.Combine("prowlarr", "prowlarr.db"), _engines.Tracker.BackupDatabaseAsync),
            ("jellyfish.db", Ours),
            (Preferences.FileName, Ours)
        }.Where(s => File.Exists(Path.Combine(_data, s.File))).ToList();
    }

    private async Task<JellyfishCopy> CopyAsync(JellyfishCopy? before, CancellationToken cancellationToken)
    {
        if (!PrivateFiles.CreateFolder(_folder))
        {
            _logger.LogWarning("The permissions of the folder {Name}, which holds keys and passwords, cannot be changed: check its owner", FolderName);
        }

        foreach (var rest in Directory.EnumerateDirectories(_folder, "*" + PartSuffix).ToList())
        {
            Directory.Delete(rest, true);
        }

        var sources = Sources();
        if (sources.Count == 0)
        {
            throw new JellyfishRequestException(StatusCodes.Status409Conflict, "There is nothing to copy");
        }

        var needed = sources.Sum(s => new[] { string.Empty, "-wal" }.Select(e => new FileInfo(Path.Combine(_data, s.File + e))).Where(f => f.Exists).Sum(f => f.Length));
        if (FreeSpace(_folder) < needed + SpaceToLeave)
        {
            throw NoSpace();
        }

        var now = DateTime.UtcNow;
        while (Directory.Exists(FolderOf(now)) || Directory.Exists(FolderOf(now) + CopyRules.Partial))
        {
            // The name goes by seconds: another copy has just been made.
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            now = DateTime.UtcNow;
        }

        var folder = FolderOf(now);
        var part = folder + PartSuffix;
        var missing = new List<JellyfishCopyMissing>();
        try
        {
            PrivateFiles.CreateFolder(part);
            foreach (var (file, copyTo) in sources)
            {
                var name = Path.GetFileName(file);
                var to = Path.Combine(part, name);
                try
                {
                    await copyTo(Path.Combine(_data, file), to, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    // Each engine has its own SQLite library, and its own exceptions.
                    GiveUp(name, $"{name} is damaged or cannot be copied ({e.GetType().Name})", e);
                    continue;
                }

                try
                {
                    // Only the copy, which nobody else has open.
                    await Task.Run(() => Check(to, name), cancellationToken).ConfigureAwait(false);
                }
                catch (JellyfishRequestException e)
                {
                    GiveUp(name, e.Message, e);
                }
                catch (SqliteException e)
                {
                    GiveUp(name, $"The copy of {name} cannot be checked (SQLite error {e.SqliteErrorCode})", e);
                }
            }

            // With the server closed the settings are no longer there to be asked.
            cancellationToken.ThrowIfCancellationRequested();
            if (Settings.Current?.File is { } settings && File.Exists(settings))
            {
                CopyFile(settings, Path.Combine(part, Path.GetFileName(settings)));
            }

            // Something else may have filled the disk meanwhile.
            if (FreeSpace(_folder) < SpaceToLeave)
            {
                throw NoSpace();
            }

            if (missing.Count > 0)
            {
                if (missing.Count == sources.Count)
                {
                    throw new JellyfishRequestException(StatusCodes.Status500InternalServerError, string.Join("; ", missing.Select(m => m.Reason)));
                }

                folder += CopyRules.Partial;
            }

            var files = Directory.EnumerateFiles(part).Order(StringComparer.Ordinal).Select(Describe).ToList();
            var warnings = before is null ? [] : Compare(before, files, missing.Select(m => m.Name));
            var copy = new JellyfishCopy(
                Path.GetFileName(folder),
                CopyRules.Moment(now.ToString(CopyRules.Format, CultureInfo.InvariantCulture))!.Value,
                typeof(Plugin).Assembly.GetName().Version?.ToString(),
                files,
                missing,
                warnings);
            await File.WriteAllTextAsync(Path.Combine(part, ListName), JsonSerializer.Serialize(copy, Json), cancellationToken).ConfigureAwait(false);
            PrivateFiles.RestrictFiles(part);
            Directory.Move(part, folder);
            return copy;
        }
        catch (Exception e)
        {
            TryDelete(part);
            if (IsDiskFull(e))
            {
                throw NoSpace();
            }

            throw;
        }

        void GiveUp(string name, string reason, Exception error)
        {
            // Before deleting anything: that gives back the space whose lack was the reason.
            if (IsDiskFull(error) || FreeSpace(_folder) < SpaceToLeave)
            {
                throw NoSpace();
            }

            foreach (var rest in Directory.EnumerateFiles(part, name + "*").ToList())
            {
                File.Delete(rest);
            }

            missing.Add(new JellyfishCopyMissing(name, reason));
        }
    }

    private void Rotate()
    {
        var now = DateTime.UtcNow;
        foreach (var old in CopyRules.Expired(Copies(), now, LastWhole()?.CreatedUtc))
        {
            TryDelete(FolderOf(old));
        }

        foreach (var old in CopyRules.ExpiredPartial(PartialCopies(), now))
        {
            TryDelete(FolderOf(old) + CopyRules.Partial);
        }
    }

    private void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Old copy not deleted: {Name}, {Error}", Path.GetFileName(folder), e.GetType().Name);
        }
    }

    private static JellyfishCopy? Read(string folder)
    {
        try
        {
            return JsonSerializer.Deserialize<JellyfishCopy>(File.ReadAllText(Path.Combine(folder, ListName)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}

/// <param name="Failure">Why the last copy was not made, or not of everything; null after a complete one.</param>
public sealed record JellyfishCopies(IReadOnlyList<JellyfishCopy> Copies, JellyfishCopyFailure? Failure);

/// <param name="Version">Of the plugin that made it: an earlier one may not be able to open it.</param>
/// <param name="Missing">The databases that could not be copied. If there are any the copy is a partial one, apart from the others.</param>
/// <param name="Warnings">What is missing, or has become much smaller, since the last copy that had none.</param>
public sealed record JellyfishCopy(
    string Name, DateTime CreatedUtc, string? Version, IReadOnlyList<JellyfishCopyFile> Files, IReadOnlyList<JellyfishCopyMissing>? Missing = null, IReadOnlyList<string>? Warnings = null)
{
    public long Size => Files.Sum(f => f.Size);
}

public sealed record JellyfishCopyFile(string Name, long Size, string Sha256);

public sealed record JellyfishCopyMissing(string Name, string Reason);

public sealed record JellyfishCopyFailure(DateTime AtUtc, string Reason);
