using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>Hands the tracker engine to the other engines, whenever it is running.</summary>
public sealed class TrackerProxy : ITrackerGateway
{
    private readonly Func<ITrackerEngine?> _tracker;

    public TrackerProxy(Func<ITrackerEngine?> tracker) => _tracker = tracker;

    public Task<IReadOnlyList<JellyfishTrackerRelease>> SearchMoviesAsync(JellyfishMovieQuery query, CancellationToken cancellationToken)
        => Running().SearchMoviesAsync(query, cancellationToken);

    public Task<IReadOnlyList<JellyfishTrackerRelease>> SearchEpisodesAsync(JellyfishEpisodeQuery query, CancellationToken cancellationToken)
        => Running().SearchEpisodesAsync(query, cancellationToken);

    public Task<JellyfishDownload> DownloadAsync(int indexerId, string link, CancellationToken cancellationToken)
        => Running().DownloadAsync(indexerId, link, cancellationToken);

    private ITrackerEngine Running()
        => _tracker() ?? throw new JellyfishEngineException(JellyfishError.ExternalService, "The tracker module is not running");
}
