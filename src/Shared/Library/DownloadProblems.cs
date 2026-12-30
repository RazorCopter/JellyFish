using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DryIoc;
using Jellyfish.Contracts;
using NLog;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.TrackedDownloads;
using NzbDrone.Core.Localization;
using NzbDrone.Core.Queue;

namespace Jellyfish.Engine;

/// <summary>Tells the downloads that need somebody from those that are only slow (docs/decisioni/0006), and removes them.</summary>
internal static class DownloadProblems
{
    // A torrent without peers may still find some: it is a problem only when it was sent a while ago.
    private static readonly TimeSpan StalledAfter = TimeSpan.FromHours(1);

    // An attempt to import what cannot be imported is short: one that lasts is copying a file.
    private static readonly TimeSpan ImportTimeout = TimeSpan.FromSeconds(15);

    // By download, whoever asked for it.
    private static readonly ConcurrentDictionary<string, bool> Removing = new();

    /// <summary>Null while the download goes on by itself.</summary>
    public static JellyfishProblem? Of(IContainer container, Queue download)
    {
        if (download.TrackedDownloadState is TrackedDownloadState.Imported or TrackedDownloadState.Ignored)
        {
            return null;
        }

        if (download.Status == QueueStatus.Failed
            || download.TrackedDownloadStatus == TrackedDownloadStatus.Error
            || download.TrackedDownloadState is TrackedDownloadState.FailedPending or TrackedDownloadState.Failed)
        {
            return JellyfishProblem.Client;
        }

        // The engine tries the import again at every reading of the client: the warning stays until it works,
        // also while an attempt is running.
        if (download.Status == QueueStatus.Completed)
        {
            return download.TrackedDownloadStatus == TrackedDownloadStatus.Warning ? JellyfishProblem.Import : null;
        }

        // The engines report a stalled torrent, a disk error and missing files in the same way: only the message changes.
        if (download.Status == QueueStatus.Warning)
        {
            return Says(container, download, "DownloadClientQbittorrentTorrentStatePathError") ? JellyfishProblem.Import
                : !Says(container, download, "DownloadClientQbittorrentTorrentStateStalled") ? JellyfishProblem.Client
                : download.Added is { } added && DateTime.UtcNow - added.ToUniversalTime() < StalledAfter ? null
                : JellyfishProblem.Stalled;
        }

        return null;
    }

    /// <summary>The reasons given by the engine and by the client. They may hold paths, never keys.</summary>
    public static IReadOnlyList<string> Details(Queue download)
        => new[] { download.ErrorMessage }
            .Concat((download.StatusMessages ?? []).SelectMany(m => m.Messages is { Count: > 0 } ? m.Messages.Select(text => $"{m.Title}: {text}") : [m.Title]))
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Distinct()
            .Select(ForwardTarget.Clean)
            .ToList();

    /// <summary>Deletes the download from its client, with its files, and keeps the same release from being taken again.</summary>
    public static void Remove(IContainer container, Queue download)
    {
        if (!Removing.TryAdd(download.DownloadId, true))
        {
            throw NotFound();
        }

        try
        {
            RemoveOnce(container, download);
        }
        finally
        {
            Removing.TryRemove(download.DownloadId, out _);
        }
    }

    private static void RemoveOnce(IContainer container, Queue download)
    {
        var tracking = container.Resolve<ITrackedDownloadService>();
        var tracked = tracking.Find(download.DownloadId) ?? throw NotFound();
        if (Of(container, download) is null
            || !SpinWait.SpinUntil(() => tracked.State != TrackedDownloadState.Importing, ImportTimeout)
            || tracked.State == TrackedDownloadState.Imported)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "This download has no problem: it goes on by itself");
        }

        try
        {
            var client = container.Resolve<IProvideDownloadClient>().Get(tracked.DownloadClient);
            client.RemoveItem(tracked.DownloadItem, true);
        }
        catch (Exception e)
        {
            LogManager.GetLogger(nameof(DownloadProblems)).Warn(e, "Download not removed");
            throw new JellyfishEngineException(JellyfishError.ExternalService, "Download client: the download was not removed");
        }

        // The new search, if any, is asked by the caller, once the queue no longer holds this download.
        container.Resolve<IFailedDownloadService>().MarkAsFailed(tracked, skipRedownload: true);
        tracking.StopTracking(download.DownloadId);
    }

    public static JellyfishEngineException NotFound() => new(JellyfishError.NotFound, "Download not found");

    private static bool Says(IContainer container, Queue download, string phrase)
        => download.ErrorMessage == container.Resolve<ILocalizationService>().GetLocalizedString(phrase);
}
