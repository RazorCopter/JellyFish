using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using FluentValidation.Results;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Movies;
using NzbDrone.Core.RemotePathMappings;
using NzbDrone.Core.ThingiProvider;
using NzbDrone.Core.Validation;
using Jellyfish.Contracts;
using NzbDrone.Core.DecisionEngine;
using NzbDrone.Core.Download;
using NzbDrone.Core.Download.Clients.QBittorrent;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Torznab;
using NzbDrone.Core.MediaFiles.Events;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.RootFolders;

namespace Jellyfish.Engine.Radarr;

/// <summary>Search, grab and import: the same services Radarr's own API controllers call.</summary>
public sealed partial class RadarrEngine
{
    private static readonly TimeSpan ReleaseLifetime = TimeSpan.FromMinutes(30);

    private static readonly int[] Refused = [(int)FailDownloads.Executables, (int)FailDownloads.PotentiallyDangerous];

    // Keyed by an id of ours: the indexer's guid may hold a passkey, and two searches may share it.
    private readonly ConcurrentDictionary<string, (RemoteMovie Movie, DateTime Expires)> _releases = new();

    public void Configure(JellyfishMovieSetup setup)
    {
        var container = Running();
        var mappings = setup.PathMappings ?? [];

        PathMappings.Check(mappings);
        AddRootFolder(container, setup.RootFolder);
        SaveIndexer(container, setup.Indexer);
        SaveDownloadClient(container, setup.DownloadClient);
        PathMappings.Add(container, setup.DownloadClient.Host, mappings);
    }

    public string MapDownloadPath(string host, string path)
        => Running().Resolve<IRemotePathMappingService>().RemapRemoteToLocal(host, new OsPath(path)).FullPath;

    private static void SaveIndexer(IContainer container, JellyfishTorznabIndexer torznab)
    {
        var indexers = container.Resolve<IIndexerFactory>();
        var name = torznab?.Name ?? TrackerIndexer.IndexerName;
        var indexer = indexers.All().FirstOrDefault(d => d.Name == name) ?? new IndexerDefinition { Name = name };

        if (torznab is null)
        {
            indexer.Implementation = nameof(TrackerIndexer);
            // Radarr rejects releases without seeders only when the settings are torrent settings.
            indexer.ConfigContract = nameof(TorznabSettings);
            indexer.Settings = IndexerSettings("http://jellyfish-tracker.invalid");
        }
        else
        {
            indexer.Implementation = "Torznab";
            indexer.ConfigContract = nameof(TorznabSettings);
            indexer.Settings = IndexerSettings(torznab.Url, torznab.ApiKey);
        }

        indexer.EnableRss = true;
        indexer.EnableAutomaticSearch = true;
        indexer.EnableInteractiveSearch = true;
        Test(indexers.Test(indexer), "Indexer");
        Save(indexers.Create, indexers.Update, indexer, indexer.Id);

        // The internal tracker and an external indexer are alternatives: the other one is switched off, not removed.
        foreach (var other in indexers.All().Where(d => d.Name != name && (d.Implementation == nameof(TrackerIndexer)) != (torznab is null)))
        {
            other.EnableRss = other.EnableAutomaticSearch = other.EnableInteractiveSearch = false;
            indexers.Update(other);
        }
    }

    private static TorznabSettings IndexerSettings(string url, string apiKey = null) => new()
    {
        BaseUrl = url,
        ApiKey = apiKey,
        MinimumSeeders = 1,

        // As for the series: what holds a program is thrown away, and another release is searched.
        FailDownloads = Refused
    };

    /// <summary>The internal tracker saved by an earlier version of this plugin did not refuse anything.</summary>
    private static void CompleteIndexer(IContainer container)
    {
        var indexers = container.Resolve<IIndexerFactory>();
        foreach (var own in indexers.All().Where(d => d.Implementation == nameof(TrackerIndexer)))
        {
            if (own.Settings is TorznabSettings settings && !settings.FailDownloads.Any())
            {
                settings.FailDownloads = Refused;
                indexers.Update(own);
            }
        }
    }

    private static void AddRootFolder(IContainer container, string path)
    {
        if (!Path.IsPathFullyQualified(path ?? string.Empty))
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Root folder: a full path is needed");
        }

        try
        {
            Directory.CreateDirectory(path);
            var roots = container.Resolve<IRootFolderService>();
            if (!roots.All().Any(r => SameFolder(r.Path, path)))
            {
                roots.Add(new RootFolder { Path = path });
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Root folder: it cannot be created or written", e);
        }
    }

    // On Linux two folders may differ only by case.
    private static bool SameFolder(string one, string other)
        => string.Equals(
            Path.TrimEndingDirectorySeparator(one),
            Path.TrimEndingDirectorySeparator(other),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static DownloadClientDefinition FindDownloadClient(IContainer container)
    {
        var known = container.Resolve<IDownloadClientFactory>().All();
        return known.FirstOrDefault(d => d.Name == "qBittorrent") ?? known.FirstOrDefault(d => d.Settings is QBittorrentSettings);
    }

    // The settings that this module does not manage, such as TLS or the priority, are left as they are.
    private static void SaveDownloadClient(IContainer container, JellyfishQBittorrent qbittorrent)
    {
        var clients = container.Resolve<IDownloadClientFactory>();
        var client = FindDownloadClient(container) ?? new DownloadClientDefinition { Name = "qBittorrent" };
        var settings = client.Settings as QBittorrentSettings ?? new QBittorrentSettings();
        settings.Host = qbittorrent.Host;
        settings.Port = qbittorrent.Port;
        settings.Username = qbittorrent.Username;
        settings.MovieCategory = qbittorrent.Category;
        if (!string.IsNullOrEmpty(qbittorrent.Password))
        {
            settings.Password = qbittorrent.Password;
        }

        client.Implementation = "QBittorrent";
        client.ConfigContract = nameof(QBittorrentSettings);
        client.Settings = settings;
        client.Enable = true;
        Test(Limit.Within(() => clients.Test(client), "Download client"), "Download client");
        Save(clients.Create, clients.Update, client, client.Id);
    }

    // Only the messages of the failed checks travel out: they never contain the credentials.
    private static void Test(ValidationResult result, string what)
    {
        var errors = result.Errors.Where(e => e is not NzbDroneValidationFailure { IsWarning: true }).ToList();
        if (errors.Count > 0)
        {
            throw new JellyfishEngineException(JellyfishError.ExternalService, $"{what}: {ForwardTarget.Clean(string.Join("; ", errors.Select(e => e.ErrorMessage)))}");
        }
    }

    public async Task<IReadOnlyList<JellyfishRelease>> SearchAsync(int movieId, CancellationToken cancellationToken)
    {
        var container = Running();
        if (container.Resolve<IMovieService>().GetAllMovies().All(m => m.Id != movieId))
        {
            throw new JellyfishEngineException(JellyfishError.NotFound, "Movie not found");
        }

        var decisions = await container.Resolve<ISearchForReleases>()
            .MovieSearch(movieId, userInvokedSearch: true, interactiveSearch: true)
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        return ToReleases(container, decisions);
    }

    public async Task GrabAsync(string releaseId, CancellationToken cancellationToken)
    {
        var release = FindRelease(releaseId);

        // A release found for a title that is not followed goes through GrabTitleReleaseAsync.
        if (release.Movie is not { Id: > 0 })
        {
            throw ReleaseNotFound();
        }

        await SendAsync(Running(), release, cancellationToken).ConfigureAwait(false);
    }

    private RemoteMovie FindRelease(string releaseId)
        => _releases.TryGetValue(releaseId, out var found) && found.Expires >= DateTime.UtcNow ? found.Movie : throw ReleaseNotFound();

    private static JellyfishEngineException ReleaseNotFound() => new(JellyfishError.NotFound, "Release not found: search again");

    private static async Task SendAsync(IContainer container, RemoteMovie release, CancellationToken cancellationToken)
    {
        try
        {
            await container.Resolve<IDownloadService>().DownloadReport(release, null).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            throw new JellyfishEngineException(JellyfishError.ExternalService, $"Grab failed: {e.GetType().Name}");
        }
    }

    public async Task ProcessDownloadsAsync(CancellationToken cancellationToken)
    {
        await RunCommandAsync("RefreshMonitoredDownloads", cancellationToken).ConfigureAwait(false);
        await RunCommandAsync("ProcessMonitoredDownloads", cancellationToken).ConfigureAwait(false);
    }

    private static void Save<T>(Func<T, T> create, Action<T> update, T definition, int id)
    {
        if (id == 0)
        {
            create(definition);
        }
        else
        {
            update(definition);
        }
    }

    /// <summary>The best one first, as Radarr would choose.</summary>
    private List<JellyfishRelease> ToReleases(IContainer container, List<DownloadDecision> decisions)
        => container.Resolve<IPrioritizeDownloadDecision>().PrioritizeDecisionsForMovies(decisions).Select(ToRelease).ToList();

    private JellyfishRelease ToRelease(DownloadDecision decision)
    {
        var release = decision.RemoteMovie.Release;
        var id = Guid.NewGuid().ToString("N");
        foreach (var expired in _releases.Where(r => r.Value.Expires < DateTime.UtcNow).Select(r => r.Key).ToList())
        {
            _releases.TryRemove(expired, out _);
        }

        _releases[id] = (decision.RemoteMovie, DateTime.UtcNow + ReleaseLifetime);

        return new JellyfishRelease(
            id,
            release.Title,
            decision.RemoteMovie.ParsedMovieInfo?.Quality?.Quality?.Name ?? "Unknown",
            release.Size,
            decision.Approved,
            decision.Rejections.Select(r => r.Message).ToList());
    }

    private sealed class MediaListener : IHandle<MovieFileImportedEvent>
    {
        private readonly Action<string> _changed;

        public MediaListener(Action<string> changed) => _changed = changed;

        public void Handle(MovieFileImportedEvent message)
            => _changed?.Invoke(Path.Combine(message.MovieInfo.Movie.Path, message.ImportedMovie.RelativePath));
    }
}
