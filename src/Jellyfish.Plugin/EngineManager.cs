using Jellyfish.Contracts;
using Jellyfish.Host;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Starts and stops the modules with the server. A failing module is reported and left off:
/// it never stops or delays Jellyfin.
/// </summary>
public sealed class EngineManager : IHostedService
{
    // Of the server that is running: a command of an engine may end after the server that started it.
    private static volatile LibraryRefresh? _library;

    private readonly ILogger<EngineManager> _logger;
    private readonly CancellationTokenSource _stopping = new();
    private Task _starting = Task.CompletedTask;

    public EngineManager(IApplicationPaths paths, ILoggerFactory loggers, ILibraryMonitor libraryMonitor, ILibraryManager libraryManager)
    {
        _logger = loggers.CreateLogger<EngineManager>();
        Tracker = new Module<ITrackerEngine>("Tracker", "prowlarr", "Jellyfish.Engine.Prowlarr.dll", paths, loggers, null, null);
        _library = new LibraryRefresh(libraryManager, libraryMonitor, _logger);
        var tracker = new TrackerProxy(() => Tracker.Running);
        Movies = new Module<IMovieEngine>("Film", "radarr", "Jellyfish.Engine.Radarr.dll", paths, loggers, Imported, tracker);
        Series = new Module<ISeriesEngine>("Serie", "sonarr", "Jellyfish.Engine.Sonarr.dll", paths, loggers, Imported, tracker);
    }

    public Module<IMovieEngine> Movies { get; }

    public Module<ISeriesEngine> Series { get; }

    public Module<ITrackerEngine> Tracker { get; }

    /// <summary>Gets the start of the modules: it completes when each one is running or has failed.</summary>
    public Task Started => _starting;

    /// <summary>
    /// Gets what tells that the modules are being closed. By then the server has already waited for the requests in progress:
    /// one that goes on would end in the next server, which in a restart from the interface is in this same process.
    /// </summary>
    public CancellationToken Stopping => _stopping.Token;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var configuration = Settings.Current;
        if (ResidentServices.Outdated)
        {
            _logger.LogError("Jellyfish e' stato aggiornato ma e' ancora in uso la versione di prima: riavviare il contenitore (il processo di Jellyfin), non basta il riavvio dall'interfaccia");
        }

        // One after the other: their first start is heavy on the disk. The tracker first: the others search through it,
        // also on their own as soon as they start, for the commands that a restart had left in their queue.
        _starting = Task.Run(
            async () =>
            {
                foreach (var (isOn, start) in new (bool, Func<CancellationToken, Task>)[]
                {
                    (configuration?.EnableTracker == true, Tracker.StartAsync),
                    (configuration?.EnableMovies == true, Movies.StartAsync),
                    (configuration?.EnableSeries == true, Series.StartAsync)
                })
                {
                    if (_stopping.IsCancellationRequested)
                    {
                        return;
                    }

                    if (isOn)
                    {
                        await start(_stopping.Token).ConfigureAwait(false);
                    }
                }
            },
            CancellationToken.None);

        return Task.CompletedTask;
    }

    private static void Imported(string path) => _library?.Imported(path);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        try
        {
            await _starting.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Avvio dei moduli interrotto dall'arresto");
        }

        await Task.WhenAll(Movies.StopAsync(cancellationToken), Series.StopAsync(cancellationToken), Tracker.StopAsync(cancellationToken)).ConfigureAwait(false);
    }
}
