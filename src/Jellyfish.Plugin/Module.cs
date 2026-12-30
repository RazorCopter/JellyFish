using Jellyfish.Contracts;
using Jellyfish.Host;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>One engine and its life cycle. Its failures are kept here and never reach Jellyfin.</summary>
public sealed class Module<T>
    where T : class, IEngine
{
    private readonly string _name;
    private readonly string _folder;
    private readonly string _adapter;
    private readonly IApplicationPaths _paths;
    private readonly ILoggerFactory _loggers;
    private readonly Action<string>? _mediaChanged;
    private readonly ITrackerGateway? _tracker;
    private T? _engine;
    private string? _error;

    public Module(string name, string folder, string adapter, IApplicationPaths paths, ILoggerFactory loggers, Action<string>? mediaChanged, ITrackerGateway? tracker)
    {
        _tracker = tracker;
        _name = name;
        _folder = folder;
        _adapter = adapter;
        _paths = paths;
        _loggers = loggers;
        _mediaChanged = mediaChanged;
    }

    /// <summary>Gets the engine, only while it is running.</summary>
    public T? Running => _engine is { Health.State: EngineState.Running } engine ? engine : null;

    /// <summary>Gets the state of the engine, or why it did not even begin to start.</summary>
    public EngineHealth Health => _engine?.Health is { State: not EngineState.Stopped } own
        ? own
        : new EngineHealth(_error is null ? EngineState.Stopped : EngineState.Failed, _error);

    public string? EngineVersion => _engine?.Version;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var log = _loggers.CreateLogger("Jellyfish." + _name);
        try
        {
            var pluginFolder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!;
            _engine = (T)EngineLoader.Load(Path.Combine(pluginFolder, "engines", _folder, _adapter));

            // From here on only this library may open its database, also once this module is gone: see BackupDatabaseAsync.
            AppDomain.CurrentDomain.SetData(OwnerKey, (Func<string, string, CancellationToken, Task>)_engine.BackupDatabaseAsync);

            var options = new EngineOptions(
                Path.Combine(_paths.DataPath, "jellyfish", _folder),
                (level, logger, message, exception) => log.Log(ToLogLevel(level), exception, "{Source}: {Message}", logger, message),
                // Jellyfin rescans only the folder that changed, after its usual monitor delay.
                _mediaChanged,
                _tracker);

            await _engine.StartAsync(options, cancellationToken).ConfigureAwait(false);
            log.LogInformation("Modulo {Module} avviato, motore {Version}", _name, _engine.Version);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            log.LogInformation("Modulo {Module}: avvio interrotto, il server si chiude", _name);
        }
        catch (Exception e)
        {
            _error = e.Message;
            if (_engine is not null && !cancellationToken.IsCancellationRequested && !IsExternal(e))
            {
                EngineLoader.Forget(_engine);
            }

            log.LogError(e, "Modulo {Module} disattivato: avvio non riuscito", _name);
        }
    }

    /// <summary>
    /// A damaged database, a folder without rights, a full disk: the code of the engine has nothing to do with it, and loading
    /// it again at every attempt would only cost memory. The subclasses of IOException also say that a library is missing.
    /// </summary>
    private static bool IsExternal(Exception e) => e is InvalidDataException or UnauthorizedAccessException || e.GetType() == typeof(IOException);

    // Of the process, not of this class: a restart from the interface of Jellyfin stays in the same process, but loads the plugin again.
    private string OwnerKey => "Jellyfish.DatabaseOwner." + Path.Combine(_paths.DataPath, _folder);

    /// <summary>
    /// Copies the database of the module. If its engine was ever loaded in this process, even before a restart from the interface,
    /// only its own SQLite library may open the file, in any state: it may still hold it open.
    /// </summary>
    public Task BackupDatabaseAsync(string file, string copy, CancellationToken cancellationToken = default)
        => _engine is { } engine ? engine.BackupDatabaseAsync(file, copy, cancellationToken)
            : AppDomain.CurrentDomain.GetData(OwnerKey) is Func<string, string, CancellationToken, Task> owner ? owner(file, copy, cancellationToken)
            : Task.Run(() => ImportSource.Backup(file, copy), cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_engine is null)
        {
            return;
        }

        try
        {
            await _engine.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            EngineLoader.Forget(_engine);
            _loggers.CreateLogger("Jellyfish." + _name).LogError(e, "Errore durante l'arresto del modulo {Module}", _name);
        }
    }

    private static LogLevel ToLogLevel(string level) => level switch
    {
        "Fatal" => LogLevel.Critical,
        "Error" => LogLevel.Error,
        "Warn" => LogLevel.Warning,
        _ => LogLevel.Information
    };
}
