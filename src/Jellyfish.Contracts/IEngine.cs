namespace Jellyfish.Contracts;

/// <summary>
/// Boundary between the plugin and an engine. Only BCL types and DTOs declared here may cross it.
/// </summary>
public interface IEngine
{
    string Name { get; }

    string Version { get; }

    EngineHealth Health { get; }

    Task StartAsync(EngineOptions options, CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Copies a database of this engine, whatever its state, with the engine's own SQLite library, and checks the copy.
    /// On Linux the locks of a file belong to the process: a second library that closes the same file believes it is the
    /// last one and deletes the journal in use. From then on the engine only gets "disk I/O error" (docs/decisioni/0011).
    /// </summary>
    Task BackupDatabaseAsync(string source, string target, CancellationToken cancellationToken);
}

/// <param name="DataFolder">Folder that holds the engine database and configuration.</param>
/// <param name="Log">Receives engine log lines: level, logger, message, exception.</param>
/// <param name="MediaChanged">Called with the path of every media file the engine adds to a library.</param>
public sealed record EngineOptions(string DataFolder, Action<string, string, string, Exception?>? Log = null, Action<string>? MediaChanged = null, ITrackerGateway? Tracker = null);

/// <param name="Error">Why it failed, or what is wrong with the database of an engine that is running.</param>
public sealed record EngineHealth(EngineState State, string? Error = null);

public enum EngineState
{
    Stopped,
    Starting,
    Running,
    Failed
}
