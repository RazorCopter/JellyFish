using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using DryIoc;
using DryIoc.Microsoft.DependencyInjection;
using Jellyfish.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NLog;
using NLog.Config;
using NzbDrone.Common.Composition.Extensions;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Extensions;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Common.Instrumentation.Extensions;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Datastore.Extensions;
using NzbDrone.Core.Instrumentation;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;

namespace Jellyfish.Engine;

/// <summary>
/// Runs the core of an Arr application without its web host. Mirrors Bootstrap/Startup/AppLifetime of
/// NzbDrone.Host, leaving out Kestrel, firewall, pid file, single instance check, Sentry and process handlers.
/// This file is compiled into every engine adapter, against that engine's own NzbDrone assemblies.
/// </summary>
public abstract class ArrEngineBase : IEngine
{
    // Less than what the server gives to who has to close (30 s).
    private static readonly TimeSpan LongestMove = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan BackupPatience = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DatabaseCheckInterval
        = int.TryParse(Environment.GetEnvironmentVariable("JELLYFISH_DATABASE_SECONDS"), out var seconds) && seconds > 0 ? TimeSpan.FromSeconds(seconds) : TimeSpan.FromMinutes(1); // Only the tests set it.

    // The code is loaded once per process and used again at every restart of Jellyfin (EngineLoader), and the Arr keep
    // some of their state in static fields, such as the token that ends the command threads: one engine at a time.
    // Of the whole process: another copy of this code would open the same database with another SQLite library (docs/decisioni/0011).
    private readonly SemaphoreSlim _lifecycle;
    private readonly string _activeKey;

    // Tells this copy of the code, with its own SQLite library, from the others in the process.
    private static readonly object Copy = new();
    private static string _ownerKey;

    private IHost _host;
    private volatile IContainer _container;
    private volatile EngineHealth _health = new(EngineState.Stopped);
    private volatile string _databaseProblem;
    private int _checkingDatabase;

    protected ArrEngineBase()
    {
        _lifecycle = ProcessWide.Gate("Jellyfish.Engine.Lifecycle." + GetType().FullName);
        _activeKey = "Jellyfish.Engine.Active." + GetType().FullName;
        if (Interlocked.CompareExchange(ref _ownerKey, "Jellyfish.Engine.Owner." + GetType().FullName, null) is null)
        {
            SQLiteConnection.Changed += RefuseIfReplaced;
        }
    }

    public abstract string Name { get; }

    public string Version => BuildInfo.Version.ToString();

    public EngineHealth Health
    {
        get => _health is { State: EngineState.Running } running && _databaseProblem is { } problem ? running with { Error = problem } : _health;
        private set => _health = value;
    }

    /// <summary>Every exception that a class of the engine writes in its log, on the thread and in the context that write it.</summary>
    protected virtual void OnLoggedError(string logger, Exception error)
    {
    }

    /// <summary>Gets the name of the engine's core assembly, e.g. Radarr.Core.</summary>
    protected abstract string CoreAssembly { get; }

    /// <summary>Gets or sets how to stop the engine that is open, maybe of another copy of this code. Only inside the gate.</summary>
    private Func<CancellationToken, Task> Active
    {
        get => AppDomain.CurrentDomain.GetData(_activeKey) as Func<CancellationToken, Task>;
        set => AppDomain.CurrentDomain.SetData(_activeKey, value);
    }

    public Task StartAsync(EngineOptions options, CancellationToken cancellationToken)
        => Task.Run(
            async () =>
            {
                await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    Exception failed = null;
                    if (Active is { } stopPrevious && stopPrevious.Target != this)
                    {
                        // Jellyfin gave up waiting for its stop. Now, or its stop would end the threads of this one.
                        try
                        {
                            await stopPrevious(cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception e)
                        {
                            // It is closed all the same: no reason to leave this one off.
                            failed = e;
                        }
                    }

                    AppDomain.CurrentDomain.SetData(_ownerKey, Copy);
                    Start(options, cancellationToken);
                    if (failed is not null)
                    {
                        LogManager.GetLogger(nameof(ArrEngineBase)).Warn(failed, "The engine before this one did not stop as it should");
                    }

                    Active = Stop;
                }
                finally
                {
                    _lifecycle.Release();
                }
            },
            cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // A start in progress ends first: it must not bring back to life a stopped engine.
        // The start sees the cancellation between its phases, so this does not use the token.
        await _lifecycle.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await Stop(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task Stop(CancellationToken cancellationToken)
    {
        if (_host is null)
        {
            return;
        }

        Health = new(EngineState.Stopped);
        try
        {
            await EndCommands(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Also after a failure: whoever starts next must not find the database still open.
            if (Active?.Target == this)
            {
                Active = null;
            }

            Close();
            LogManager.Shutdown();
        }
    }

    private async Task EndCommands(CancellationToken cancellationToken)
    {
        // IsExiting must be set after publishing: the aggregator drops lifecycle events while exiting.
        // This event ends the command threads that are waiting for work.
        _container.Resolve<IEventAggregator>().PublishEvent(new ApplicationShutdownRequested(false));
        _container.Resolve<IRuntimeInfo>().IsExiting = true;

        // The command threads end on their own once the token is cancelled.
        // Even when the server stops waiting, the engine is closed.
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Longer only for who is moving files, e.g. an import from a slow disk: a search does not matter, it is done again.
        var commands = _container.Resolve<IManageCommandQueue>();
        var end = Environment.TickCount64 + (long)LongestMove.TotalMilliseconds;
        while (!cancellationToken.IsCancellationRequested && Environment.TickCount64 < end && commands.GetStarted().Exists(c => MovesFiles(c.Name)))
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// A command may outlive its engine, e.g. waiting for a service, and then go back to the database. Once another copy of this
    /// code has started an engine, this one would open its files with another SQLite library (docs/decisioni/0011).
    /// </summary>
    private static void RefuseIfReplaced(object sender, ConnectionEventArgs e)
    {
        if (e.EventType == SQLiteConnectionEventType.Opening && AppDomain.CurrentDomain.GetData(_ownerKey) is { } owner && owner != Copy)
        {
            throw new InvalidOperationException("The engine has been replaced by another copy: its database is no longer opened from here");
        }
    }

    private static bool MovesFiles(string command)
        => command is "ProcessMonitoredDownloads" or "ManualImport"
            || command.StartsWith("Downloaded", StringComparison.Ordinal)
            || command.Contains("Move", StringComparison.Ordinal)
            || command.Contains("Rename", StringComparison.Ordinal);

    private void Close()
    {
        try
        {
            _host?.Dispose();
        }
        finally
        {
            _host = null;
            _container = null;
            SQLiteConnection.ClearAllPools();
        }
    }

    public async Task<string> RunCommandAsync(string commandName, CancellationToken cancellationToken)
    {
        var queue = Running().Resolve<IManageCommandQueue>();
        // The queue looks commands up by class name.
        var id = queue.Push(commandName + "Command", null, null, CommandPriority.High, CommandTrigger.Manual).Id;

        while (true)
        {
            var status = queue.Get(id).Status;
            if (status is not (CommandStatus.Queued or CommandStatus.Started))
            {
                return status.ToString();
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task BackupDatabaseAsync(string source, string target, CancellationToken cancellationToken)
        => Task.Run(
            () =>
            {
                // On a locked database the library stops without an error, and leaves an empty file: only this callback knows, which is not called at the end of a copy.
                var hasGivenUp = false;
                using (var from = DatabaseCheck.Open(source))
                using (var to = DatabaseCheck.Open(target, true))
                {
                    var clock = Stopwatch.StartNew();
                    from.BackupDatabase(to, "main", "main", -1, (_, _, _, _, _, _, _, retry) => !(hasGivenUp = cancellationToken.IsCancellationRequested || (retry && clock.Elapsed >= BackupPatience)), 200);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (hasGivenUp)
                {
                    throw new IOException("The database has not been copied: somebody else kept it locked");
                }

                if (!DatabaseCheck.HasTables(target))
                {
                    throw new IOException("The copy of the database is empty");
                }

                if (DatabaseCheck.Problem(target) is { } problem)
                {
                    throw new IOException("The copy of the database is not usable: " + problem);
                }
            },
            cancellationToken);

    /// <summary>Registers the services an adapter needs, before the engine starts.</summary>
    protected virtual void Register(IContainer container, EngineOptions options)
    {
    }

    /// <summary>What an adapter has to put right in the data of its engine, before the commands left in the queue begin to use it.</summary>
    protected virtual void Repair(IContainer container)
    {
    }

    /// <summary>What an adapter has to put right in its engine, once it is running.</summary>
    protected virtual void Started(IContainer container)
    {
    }

    protected IContainer Running()
        => _container is { } container && Health.State == EngineState.Running ? container : throw new InvalidOperationException($"{Name} is not running");

    private void Start(EngineOptions options, CancellationToken cancellationToken)
    {
        // Until the engine says which one it is: only its folder matters.
        var database = Path.Combine(options.DataFolder, Name + ".db");
        Health = new(EngineState.Starting);
        try
        {
            _databaseProblem = null;
            ConfigureLogging(options.Log);
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            Directory.CreateDirectory(options.DataFolder);
            WriteInitialConfig(Path.Combine(options.DataFolder, "config.xml"));

            var startupContext = new StartupContext("nobrowser", "nosingleinstancecheck", "data=" + options.DataFolder);

            _host = new HostBuilder()
                .UseServiceProviderFactory(new DryIocServiceProviderFactory(new Container(rules => rules.WithNzbDroneRules())))
                .ConfigureContainer<IContainer>(c => c
                    .AutoAddServices(new List<string> { CoreAssembly })
                    .AddNzbDroneLogger()
                    .AddDatabase()
                    .AddStartupContext(startupContext)
                    .AddLogDatabase())
                .Build();
            cancellationToken.ThrowIfCancellationRequested();
            _container = _host.Services.GetRequiredService<IContainer>();
            Register(_container, options);

            _container.Resolve<InitializeLogger>().Initialize();
            _container.Resolve<IAppFolderFactory>().Register();
            _container.Resolve<IConfigFileProvider>().EnsureDefaultConfigFile();
            _container.Resolve<ReconfigureLogging>().Reconfigure();

            // Before the engine migrates or writes a file that is already damaged.
            database = _container.Resolve<IAppFolderInfo>().GetDatabase();
            if (File.Exists(database) && DatabaseCheck.Problem(database) is { } problem)
            {
                throw new InvalidDataException($"Database {Path.GetFileName(database)} non utilizzabile ({DatabaseCheck.Describe(problem, database)}): non e' stato modificato. {(problem is nameof(SQLiteErrorCode.CantOpen) or nameof(SQLiteErrorCode.ReadOnly) or nameof(SQLiteErrorCode.Full) ? Remedy(problem) : "Rimettere una copia, a Jellyfin fermo")}");
            }

            _ = _container.Resolve<Lazy<IMainDatabase>>().Value;
            _ = _container.Resolve<Lazy<ILogDatabase>>().Value;

            // Last chance to give up: the command threads start with the events below.
            cancellationToken.ThrowIfCancellationRequested();
            var events = _container.Resolve<IEventAggregator>();
            events.PublishEvent(new ApplicationStartingEvent());

            var runtime = _container.Resolve<IRuntimeInfo>();
            runtime.IsStarting = false;
            runtime.IsExiting = false;
            Try(Repair);
            events.PublishEvent(new ApplicationStartedEvent());
            Try(Started);

            Health = new(EngineState.Running);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The server is closing: nothing is wrong with the engine.
            Health = new(EngineState.Stopped);
            Close();
            throw;
        }
        catch (Exception e)
        {
            // The engine says only that it could not open its database: the reason is further in.
            Health = new(EngineState.Failed, ForwardTarget.Clean(e.Message) + (DatabaseCheck.Code(e, database) is { } code ? $" ({code}). {Remedy(code)}" : null));
            Close();
            throw;
        }

        void Try(Action<IContainer> complete)
        {
            try
            {
                complete(_container);
            }
            catch (Exception e)
            {
                LogManager.GetLogger(nameof(ArrEngineBase)).Warn(e, "Settings of the engine not completed");
            }
        }
    }

    /// <summary>
    /// An engine whose database fails goes on, and every task fails on its own: says it once, and keeps it in the state of
    /// the module until a new connection can read the whole database again.
    /// </summary>
    private void OnFailure(string logger, Exception error)
    {
        OnLoggedError(logger, error);
        if (DatabaseCheck.Code(error) is not { } code || _container is not { } container || Interlocked.Exchange(ref _checkingDatabase, 1) == 1)
        {
            return;
        }

        // Not in the thread that is writing the log.
        _ = Task.Run(async () =>
        {
            var log = LogManager.GetLogger("Database");
            try
            {
                var file = container.Resolve<IAppFolderInfo>().GetDatabase();
                var reported = false;
                while (ReferenceEquals(container, _container) && Health.State is EngineState.Starting or EngineState.Running)
                {
                    var problem = DatabaseCheck.Problem(file) ?? DatabaseCheck.WriteProblem(file, code);
                    if (problem is null)
                    {
                        _databaseProblem = null;
                        log.Warn(reported ? "Il database {0} e' di nuovo leggibile, integro e scrivibile" : "Errore {1} su un database, ma {0} e' leggibile, integro e scrivibile", Path.GetFileName(file), code);
                        return;
                    }

                    if (!reported)
                    {
                        reported = true;
                        _databaseProblem = $"Database {Path.GetFileName(file)}: {DatabaseCheck.Describe(problem, file)}. {Remedy(problem)}";
                        log.Fatal(_databaseProblem);
                    }

                    await Task.Delay(DatabaseCheckInterval).ConfigureAwait(false);
                }
            }
            catch (Exception e)
            {
                // The engine has been closed meanwhile.
                log.Warn("Controllo del database non riuscito: {0}", e.GetType().Name);
            }
            finally
            {
                Volatile.Write(ref _checkingDatabase, 0);
            }
        });
    }

    private static string Remedy(string problem) => problem switch
    {
        nameof(SQLiteErrorCode.Full) => "Il disco e' pieno: liberare spazio",
        nameof(SQLiteErrorCode.ReadOnly) or nameof(SQLiteErrorCode.CantOpen) => "Controllare proprietario e permessi del file, di quelli accanto (-wal, -shm) e della cartella",
        _ => "Riavviare Jellyfin; se resta, rimettere una copia"
    };

    private void ConfigureLogging(Action<string, string, string, Exception> log)
    {
        // NzbDroneLogger's static constructor replaces the NLog configuration: let it run before ours.
        _ = NzbDroneLogger.GetLogger(typeof(ArrEngineBase));

        var configuration = new LoggingConfiguration();
        configuration.AddRule(LogLevel.Info, LogLevel.Fatal, new ForwardTarget(log, OnFailure));

        LogManager.Configuration = configuration;
    }

    // Only for a new data folder: an imported config.xml is left as it is.
    // External: the engines expose no web interface, so they must not create a user (Sonarr would log its password).
    private static void WriteInitialConfig(string path)
    {
        // The engine writes over its file: a crash, or a full disk, in that moment leaves one that it refuses at every start.
        // Nothing in it is needed here (addresses and access of a web interface that is not there): a new one does.
        if (File.Exists(path) && !IsConfig(path))
        {
            File.Move(path, path + ".guasto", true);
            LogManager.GetLogger(nameof(ArrEngineBase)).Warn("config.xml could not be read: a new one takes its place");
        }

        if (!File.Exists(path))
        {
            File.WriteAllText(path + ".parte", "<Config>\n  <AnalyticsEnabled>False</AnalyticsEnabled>\n  <LaunchBrowser>False</LaunchBrowser>\n  <UpdateAutomatically>False</UpdateAutomatically>\n  <AuthenticationMethod>External</AuthenticationMethod>\n</Config>\n");
            File.Move(path + ".parte", path);
        }
    }

    private static bool IsConfig(string path)
    {
        try
        {
            return XDocument.Load(path).Descendants("Config").Count() == 1;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
