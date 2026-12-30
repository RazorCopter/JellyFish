using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DryIoc;
using FluentValidation.Results;
using NzbDrone.Core.Download;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.IndexerProxies;
using NzbDrone.Core.IndexerProxies.FlareSolverr;
using NzbDrone.Core.Tags;
using NzbDrone.Core.Validation;
using Jellyfish.Contracts;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Indexers.Torznab;
using NzbDrone.Core.Parser.Model;
using NzbDrone.Core.Profiles;

namespace Jellyfish.Engine.Prowlarr;

public sealed partial class ProwlarrEngine : ArrEngineBase, ITrackerEngine
{
    public override string Name => "Prowlarr";

    protected override string CoreAssembly => "Prowlarr.Core";

    private const string FlareSolverrName = nameof(FlareSolverr);
    private const string FlareSolverrTag = "flaresolverr";
    private static readonly TimeSpan IndexerTimeout = TimeSpan.FromSeconds(45);

    public void SaveTorznabIndexer(JellyfishTorznabIndexer indexer, bool useFlareSolverr = false)
    {
        var container = Running();
        var factory = container.Resolve<IIndexerFactory>();
        var definition = container.Resolve<IIndexerRepository>().All().FirstOrDefault(d => string.Equals(d.Name, indexer.Name, StringComparison.OrdinalIgnoreCase))
            ?? new IndexerDefinition { Name = indexer.Name, Added = DateTime.UtcNow };
        if (definition.Id != 0 && definition.Implementation != "Torznab")
        {
            // Its settings would be lost.
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Name: must be unique");
        }

        definition.Implementation = "Torznab";
        definition.ConfigContract = nameof(TorznabSettings);
        var settings = new TorznabSettings { BaseUrl = indexer.Url, ApiPath = "/api", ApiKey = indexer.ApiKey };
        settings.BaseSettings.GrabLimit = indexer.GrabLimit;
        definition.Settings = settings;
        definition.Protocol = DownloadProtocol.Torrent;
        definition.Privacy = IndexerPrivacy.Public;
        definition.SupportsRss = true;
        definition.SupportsSearch = true;
        definition.Enable = true;
        definition.AppProfileId = container.Resolve<IAppProfileService>().All().First().Id;
        definition.Tags = useFlareSolverr ? [SolverTag(container)] : [];

        // Testing reads the capabilities through the proxy, so it must come after the tags.
        Test(factory.Test(definition), "Indexer");

        if (definition.Id == 0)
        {
            factory.Create(definition);
        }
        else
        {
            factory.Update(definition);
        }
    }

    public void SaveFlareSolverr(JellyfishFlareSolverr proxy)
    {
        var container = Running();
        var factory = container.Resolve<IIndexerProxyFactory>();
        var definition = factory.All().FirstOrDefault(d => d.Implementation == nameof(FlareSolverr))
            ?? new IndexerProxyDefinition { Name = "FlareSolverr" };

        definition.Implementation = nameof(FlareSolverr);
        definition.ConfigContract = nameof(FlareSolverrSettings);
        definition.Settings = new FlareSolverrSettings { Host = proxy.Url, RequestTimeout = proxy.TimeoutSeconds };

        // An imported one keeps its tags: they tie it to its indexers.
        definition.Tags.Add(TagId(container, FlareSolverrTag));

        var validation = definition.Settings.Validate();
        if (!validation.IsValid)
        {
            throw new JellyfishEngineException(JellyfishError.InvalidRequest, "FlareSolverr: " + string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)));
        }

        if (definition.Id == 0)
        {
            factory.Create(definition);
        }
        else
        {
            factory.Update(definition);
        }
    }

    public Task<IReadOnlyList<JellyfishTrackerRelease>> SearchMoviesAsync(JellyfishMovieQuery query, CancellationToken cancellationToken)
        => Search(caps => Request(query, caps), cancellationToken);

    public Task<IReadOnlyList<JellyfishTrackerRelease>> SearchEpisodesAsync(JellyfishEpisodeQuery query, CancellationToken cancellationToken)
        => Search(caps => Request(query, caps), cancellationToken);

    private async Task<IReadOnlyList<JellyfishTrackerRelease>> Search(Func<IndexerCapabilities, NewznabRequest> request, CancellationToken cancellationToken)
    {
        var container = Running();
        var factory = container.Resolve<IIndexerFactory>();
        var search = container.Resolve<IReleaseSearchService>();

        // Prowlarr skips an indexer that is asked for something it does not support:
        // each one gets its own request, with only what it declares.
        var requests = factory.All()
            .Where(d => d.Enable)
            .Select(d => SearchOne(factory, search, request, d, cancellationToken));
        var results = await Task.WhenAll(requests).ConfigureAwait(false);

        return results
            .SelectMany(result => result.Releases)
            .Select(r =>
            {
                var torrent = r as TorrentInfo;
                return new JellyfishTrackerRelease(
                    r.IndexerId, r.Indexer, r.Guid, r.Title, r.Size ?? 0, torrent?.Seeders, torrent?.Peers,
                    Text(r.DownloadUrl), Text(torrent?.MagnetUrl), Text(torrent?.InfoHash), r.PublishDate);
            })
            .ToList();
    }

    // A slow, broken or paused indexer must not hide the results of the others.
    private async Task<NewznabResults> SearchOne(
        IIndexerFactory factory,
        IReleaseSearchService search,
        Func<IndexerCapabilities, NewznabRequest> request,
        IndexerDefinition definition,
        CancellationToken cancellationToken)
    {
        var attempt = SourceProblems.Watch(definition);
        try
        {
            // Reading the capabilities may be a blocking call to the indexer.
            var found = await Task.Run(() => search.Search(request(factory.GetInstance(definition).GetCapabilities()), [definition.Id], interactiveSearch: true), cancellationToken)
                .WaitAsync(IndexerTimeout, cancellationToken)
                .ConfigureAwait(false);
            Note(definition, found.Releases?.Count > 0 ? null : attempt.Error);
            return found;
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            Note(definition, attempt.Error ?? e);
            NLog.LogManager.GetLogger(nameof(ProwlarrEngine)).Warn("Search on indexer {0} failed: {1}: {2}", definition.Name, e.GetType().Name, ForwardTarget.Clean(e.Message));
            return new NewznabResults { Releases = [] };
        }
    }

    private static string Text(string value) => string.IsNullOrEmpty(value) ? null : value;

    private static NewznabRequest Request(JellyfishMovieQuery query, IndexerCapabilities caps)
    {
        var year = caps.MovieSearchYearAvailable ? query.Year : null;
        var text = year is null && query.Year is > 0 && query.Title.Length > 0 ? $"{query.Title} {query.Year}" : query.Title;

        return new NewznabRequest
        {
            t = "movie",
            cat = "2000",
            q = text,
            year = year,
            tmdbid = caps.MovieSearchTmdbAvailable && query.TmdbId is > 0 ? query.TmdbId : null,
            imdbid = caps.MovieSearchImdbAvailable && !string.IsNullOrEmpty(query.ImdbId) ? query.ImdbId : null
        };
    }

    private static NewznabRequest Request(JellyfishEpisodeQuery query, IndexerCapabilities caps)
    {
        var text = query.Title;
        int? season = query.AirYear ?? query.AirDate?.Year ?? query.Season;
        var episode = query.AirDate?.ToString("MM'/'dd", CultureInfo.InvariantCulture)
            ?? query.Episode?.ToString(CultureInfo.InvariantCulture);

        // Anime releases are numbered from the first episode of the series.
        if (query.Anime && query.AbsoluteEpisode is > 0)
        {
            text = $"{text} {query.AbsoluteEpisode:00}".Trim();
            season = null;
            episode = null;
        }

        // Prowlarr skips an indexer asked for a parameter it does not declare: the numbers then go in the text.
        var structured = season is null || (caps.TvSearchSeasonAvailable && (episode is null || caps.TvSearchEpAvailable));
        if (!structured)
        {
            var number = query.AirDate is { } day ? day.ToString("yyyy MM dd", CultureInfo.InvariantCulture)
                : query.AirYear is { } year ? year.ToString(CultureInfo.InvariantCulture)
                : query.Episode is { } e ? $"S{query.Season:00}E{e:00}"
                : $"S{query.Season:00}";
            text = $"{text} {number}".Trim();
            season = null;
            episode = null;
        }

        return new NewznabRequest
        {
            t = caps.TvSearchAvailable ? "tvsearch" : "search",
            cat = query.Anime ? "5000,5070" : "5000",
            q = text,
            season = season,
            ep = season is null ? null : episode
        };
    }

    public async Task<JellyfishDownload> DownloadAsync(int indexerId, string link, CancellationToken cancellationToken)
    {
        var container = Running();

        // A release found before the indexer was deleted may be asked for later.
        var definition = Indexer(container, indexerId);
        if (container.Resolve<IIndexerLimitService>().AtDownloadLimit(definition))
        {
            throw new JellyfishEngineException(JellyfishError.ExternalService, "The indexer's download limit is reached");
        }

        byte[] data;
        var attempt = SourceProblems.Watch(definition);
        try
        {
            // Prowlarr's own download: it keeps the history that the limits count, and the indexer's status.
            data = await container.Resolve<IDownloadService>()
                .DownloadReport(link, indexerId, "Jellyfish", "localhost", "Jellyfish")
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            if (Suspension(container, indexerId) is not null)
            {
                Note(definition, attempt.Error ?? e);
            }

            // Prowlarr's exception types stay on this side of the boundary.
            throw new JellyfishEngineException(JellyfishError.ExternalService, $"Download from the indexer failed: {e.GetType().Name}");
        }

        // A link that leads to a magnet yields the text of the magnet.
        return data.AsSpan().StartsWith("magnet:"u8)
            ? new JellyfishDownload(null, System.Text.Encoding.UTF8.GetString(data))
            : new JellyfishDownload(data, null);
    }

    private static int TagId(IContainer container, string label)
    {
        var tags = container.Resolve<ITagService>();
        return tags.All().FirstOrDefault(t => t.Label == label)?.Id ?? tags.Add(new Tag { Label = label }).Id;
    }

    private static void Test(ValidationResult result, string what)
    {
        var errors = result.Errors.Where(e => e is not NzbDroneValidationFailure { IsWarning: true }).ToList();
        if (errors.Count > 0)
        {
            throw new JellyfishEngineException(JellyfishError.ExternalService, $"{what}: {ForwardTarget.Clean(string.Join("; ", errors.Select(e => e.ErrorMessage)))}");
        }
    }
}
