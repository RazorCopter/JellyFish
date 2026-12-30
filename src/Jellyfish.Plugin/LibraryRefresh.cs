using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Adds an imported file to the library at once. Jellyfin's monitor waits LibraryMonitorDelay (60 s by
/// default) because a watched file may still be growing; an imported one is already complete.
/// </summary>
public sealed class LibraryRefresh
{
    private readonly ILibraryManager _library;
    private readonly ILibraryMonitor _monitor;
    private readonly ILogger _logger;

    public LibraryRefresh(ILibraryManager library, ILibraryMonitor monitor, ILogger logger)
    {
        _library = library;
        _monitor = monitor;
        _logger = logger;
    }

    public void Imported(string path)
    {
        try
        {
            // The monitor also drops the cached content of the folder; its own refresh stays as a safety net.
            _monitor.ReportFileSystemChanged(path);

            // The closest folder that is already in the library, as the monitor would choose.
            BaseItem? item = null;
            for (var current = path; item is null && !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            {
                item = _library.FindByPath(current, null);
            }

            if (item is not null and not AggregateFolder)
            {
                item.ChangedExternally();
            }
            else
            {
                // A library folder that was still empty is skipped by Jellyfin: only a scan can add it.
                _library.QueueLibraryScan();
            }
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Library refresh after an import failed for {Path}", path);
        }
    }
}
