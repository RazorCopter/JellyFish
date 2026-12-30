using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation.Results;
using Jellyfish.Contracts;
using NzbDrone.Common.Http;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Torznab;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.ThingiProvider;

namespace Jellyfish.Engine.Radarr;

internal sealed class TrackerAccess
{
    public TrackerAccess(ITrackerGateway gateway) => Gateway = gateway;

    public ITrackerGateway Gateway { get; }
}

/// <summary>The internal tracker seen by Radarr as an indexer: a direct call instead of Torznab over HTTP.</summary>
internal sealed class TrackerIndexer : IIndexer, ITorrentContentSource
{
    public const string IndexerName = "Jellyfish Tracker";
    private const string Scheme = "jellyfish-tracker:";
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private readonly TrackerAccess _tracker;

    public TrackerIndexer(TrackerAccess tracker) => _tracker = tracker;

    public string Name => IndexerName;

    public Type ConfigContract => typeof(TorznabSettings);

    public ProviderMessage Message => null;

    public IEnumerable<ProviderDefinition> DefaultDefinitions => [];

    public ProviderDefinition Definition { get; set; }

    public bool SupportsRss => true;

    public bool SupportsSearch => true;

    public DownloadProtocol Protocol => DownloadProtocol.Torrent;

    public ValidationResult Test() => _tracker.Gateway is null
        ? new ValidationResult([new ValidationFailure(string.Empty, "The internal tracker is not available")])
        : new ValidationResult();

    public object RequestAction(string stage, IDictionary<string, string> query) => null;

    public Task<IList<ReleaseInfo>> FetchRecent() => Search(new JellyfishMovieQuery(string.Empty));

    public Task<IList<ReleaseInfo>> Fetch(MovieSearchCriteria searchCriteria)
    {
        var movie = searchCriteria.Movie.MovieMetadata.Value;
        return Search(new JellyfishMovieQuery(movie.Title, movie.Year, movie.TmdbId, movie.ImdbId));
    }

    public HttpRequest GetDownloadRequest(string link) => new(link);

    public async Task<TorrentContent> GetTorrentAsync(string link)
    {
        if (!link.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return null;
        }

        var parts = link[Scheme.Length..].Split('/', 2);
        using var timeout = new CancellationTokenSource(Timeout);
        var download = await _tracker.Gateway
            .DownloadAsync(int.Parse(parts[0]), Encoding.UTF8.GetString(Convert.FromBase64String(parts[1])), timeout.Token)
            .ConfigureAwait(false);
        return new TorrentContent(download.Torrent, download.Magnet);
    }

    private async Task<IList<ReleaseInfo>> Search(JellyfishMovieQuery query)
    {
        // As Radarr's own indexers do, a failure is logged and yields no release.
        try
        {
            using var timeout = new CancellationTokenSource(Timeout);
            var found = await _tracker.Gateway.SearchMoviesAsync(query, timeout.Token).ConfigureAwait(false);
            return found.Select(ToRelease).ToList();
        }
        catch (Exception e)
        {
            NLog.LogManager.GetLogger(nameof(TrackerIndexer)).Warn(e, "Search on the internal tracker failed");
            return [];
        }
    }

    private ReleaseInfo ToRelease(JellyfishTrackerRelease release) => new TorrentInfo
    {
        Guid = release.Guid,
        Title = release.Title,
        Size = release.Size,
        Seeders = release.Seeders,
        Peers = release.Peers,
        InfoHash = release.InfoHash,
        MagnetUrl = release.MagnetUrl,
        PublishDate = release.PublishDate,
        IndexerId = Definition.Id,
        Indexer = release.Indexer,
        IndexerPriority = ((IndexerDefinition)Definition).Priority,
        DownloadProtocol = DownloadProtocol.Torrent,

        // A .torrent link may need the indexer's credentials: it is fetched back through the tracker.
        DownloadUrl = release.DownloadUrl is null || release.DownloadUrl.StartsWith("magnet:", StringComparison.Ordinal)
            ? release.DownloadUrl
            : $"{Scheme}{release.IndexerId}/{Convert.ToBase64String(Encoding.UTF8.GetBytes(release.DownloadUrl))}"
    };
}
