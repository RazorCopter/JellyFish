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
using NzbDrone.Core.Tv;

namespace Jellyfish.Engine.Sonarr;

internal sealed class TrackerAccess
{
    public TrackerAccess(ITrackerGateway gateway) => Gateway = gateway;

    public ITrackerGateway Gateway { get; }
}

/// <summary>The internal tracker seen by Sonarr as an indexer: a direct call instead of Torznab over HTTP.</summary>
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

    public IEnumerable<FailDownloads> DefaultFailDownloads => [FailDownloads.Executables, FailDownloads.PotentiallyDangerous];

    public object RequestAction(string stage, IDictionary<string, string> query) => null;

    public Task<IList<ReleaseInfo>> FetchRecent() => Search([new JellyfishEpisodeQuery(string.Empty)]);

    public Task<IList<ReleaseInfo>> Fetch(SingleEpisodeSearchCriteria searchCriteria)
        => Search(Queries(searchCriteria).Select(q => q with { Season = searchCriteria.SeasonNumber, Episode = searchCriteria.EpisodeNumber }));

    public Task<IList<ReleaseInfo>> Fetch(SeasonSearchCriteria searchCriteria)
        => Search(Queries(searchCriteria).Select(q => q with { Season = searchCriteria.SeasonNumber }));

    public Task<IList<ReleaseInfo>> Fetch(DailyEpisodeSearchCriteria searchCriteria)
        => Search(Queries(searchCriteria).Select(q => q with { AirDate = DateOnly.FromDateTime(searchCriteria.AirDate) }));

    public Task<IList<ReleaseInfo>> Fetch(DailySeasonSearchCriteria searchCriteria)
        => Search(Queries(searchCriteria).Select(q => q with { AirYear = searchCriteria.Year }));

    public Task<IList<ReleaseInfo>> Fetch(AnimeEpisodeSearchCriteria searchCriteria)
        => Search(Queries(searchCriteria).Select(q => q with
        {
            // An unknown absolute number arrives as 0.
            AbsoluteEpisode = searchCriteria.AbsoluteEpisodeNumber > 0 ? searchCriteria.AbsoluteEpisodeNumber : null,
            Season = searchCriteria.SeasonNumber > 0 ? searchCriteria.SeasonNumber : null,
            Episode = searchCriteria.SeasonNumber > 0 ? searchCriteria.EpisodeNumber : null
        }));

    public Task<IList<ReleaseInfo>> Fetch(AnimeSeasonSearchCriteria searchCriteria)
        => Search(Queries(searchCriteria).Select(q => q with { Season = searchCriteria.SeasonNumber }));

    // Specials are searched by "series + episode title", without ids: these would match the whole series.
    public Task<IList<ReleaseInfo>> Fetch(SpecialEpisodeSearchCriteria searchCriteria)
        => Search(
            searchCriteria.EpisodeQueryTitles.Select(t => new JellyfishEpisodeQuery(t.Replace('+', ' '), Anime: IsAnime(searchCriteria))),
            all: true);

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

    private static bool IsAnime(SearchCriteriaBase criteria) => criteria.Series.SeriesType == SeriesTypes.Anime;

    // One query for each name of the series, the main one first.
    private static IEnumerable<JellyfishEpisodeQuery> Queries(SearchCriteriaBase criteria)
    {
        var series = criteria.Series;
        return criteria.SceneTitles
            .Distinct(StringComparer.InvariantCultureIgnoreCase)
            .OrderByDescending(t => string.Equals(t, series.Title, StringComparison.InvariantCultureIgnoreCase))
            .Select(t => new JellyfishEpisodeQuery(
                t,
                TvdbId: series.TvdbId > 0 ? series.TvdbId : null,
                TmdbId: series.TmdbId > 0 ? series.TmdbId : null,
                ImdbId: string.IsNullOrEmpty(series.ImdbId) ? null : series.ImdbId,
                Anime: IsAnime(criteria)));
    }

    /// <summary>Tries the queries in order until one finds something, or sends them all.</summary>
    private async Task<IList<ReleaseInfo>> Search(IEnumerable<JellyfishEpisodeQuery> queries, bool all = false)
    {
        var releases = new List<ReleaseInfo>();

        // As Sonarr's own indexers do, a failure is logged and yields no release.
        try
        {
            using var timeout = new CancellationTokenSource(Timeout);
            foreach (var query in queries)
            {
                var found = await _tracker.Gateway.SearchEpisodesAsync(query, timeout.Token).ConfigureAwait(false);
                releases.AddRange(found.Select(ToRelease));
                if (releases.Count > 0 && !all)
                {
                    break;
                }
            }
        }
        catch (Exception e)
        {
            NLog.LogManager.GetLogger(nameof(TrackerIndexer)).Warn(e, "Search on the internal tracker failed");
        }

        return releases;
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
