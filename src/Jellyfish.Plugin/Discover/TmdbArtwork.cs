using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>Finds the TMDB title behind an id of the catalog, for its name and pictures. TMDB may always be missing: it is only an addition.</summary>
public sealed class TmdbArtwork
{
    public const string PosterSize = "w300_and_h450_face";
    public const string BackdropSize = "w1920_and_h800_multi_faces";

    // Names and pictures hardly ever change.
    private static readonly TimeSpan Keep = TimeSpan.FromDays(3);

    private readonly TmdbClient _tmdb;

    public TmdbArtwork(TmdbClient tmdb)
    {
        _tmdb = tmdb;
    }

    /// <summary>Null when it is not known, or TMDB does not answer in time.</summary>
    /// <param name="titleId">TMDB id of a movie, TVDB id of a series.</param>
    public async Task<JellyfishArtwork?> FindAsync(string type, int titleId, string language, CancellationToken cancellationToken)
    {
        try
        {
            return await TitleAsync(type, titleId, language, cancellationToken).ConfigureAwait(false) is { } title
                ? new JellyfishArtwork(string.IsNullOrEmpty(title.ShownTitle) ? null : title.ShownTitle, _tmdb.Image(PosterSize, title.PosterPath), _tmdb.Image(BackdropSize, title.BackdropPath))
                : null;
        }
        catch (Exception e) when (e is JellyfishEngineException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <inheritdoc cref="FindAsync"/>
    internal async Task<TmdbTitle?> TitleAsync(string type, int titleId, string language, CancellationToken cancellationToken)
        => type == RequestService.Movie
            ? await _tmdb.GetAsync<TmdbTitle>($"/movie/{titleId}?language={language}", Keep, cancellationToken).ConfigureAwait(false)
            : (await _tmdb.GetAsync<TmdbFound>($"/find/{titleId}?external_source=tvdb_id&language={language}", Keep, cancellationToken).ConfigureAwait(false))?.TvResults?.FirstOrDefault();
}

public sealed record JellyfishArtwork(string? Title, string? PosterUrl, string? BackdropUrl);
