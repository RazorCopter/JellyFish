namespace Jellyfish.Plugin;

/// <param name="NextPage">Page to ask for next; null at the end. Pages may be skipped: a title this user may not know about leaves no gap.</param>
public sealed record JellyfishDiscoverPage(IReadOnlyList<JellyfishCatalogTitle> Items, int? NextPage);

/// <param name="ImageUrl">Already in the color of the genre.</param>
/// <param name="Color">Of the tile, without an image.</param>
public sealed record JellyfishDiscoverGenre(int Id, string Name, string? ImageUrl, string Color);

/// <summary>A studio for the movies, a network for the series.</summary>
public sealed record JellyfishDiscoverCompany(int Id, string Name, string? ImageUrl);

/// <summary>What TMDB adds to a title of the catalog, known by the same id as there.</summary>
/// <param name="TmdbId">Of a series too, to ask for similar ones.</param>
/// <param name="Runtime">Minutes; of an episode for a series.</param>
/// <param name="Date">In the region of the settings, if it is known there.</param>
/// <param name="Streaming">Where it can be watched in that country with a subscription, says JustWatch.</param>
/// <param name="Score">From 0 to 10; null without votes.</param>
public sealed record JellyfishDiscoverDetails(
    int TmdbId,
    string Title,
    int Year,
    string? Tagline,
    string? Overview,
    string? PosterUrl,
    string? BackdropUrl,
    string? Date,
    int? Runtime,
    string? Rating,
    double? Score,
    IReadOnlyList<JellyfishDiscoverLink> Genres,
    IReadOnlyList<JellyfishDiscoverLink> Companies,
    IReadOnlyList<string> Authors,
    IReadOnlyList<JellyfishDiscoverPerson> Cast,
    string? StreamingRegion,
    IReadOnlyList<JellyfishDiscoverCompany> Streaming);

public sealed record JellyfishDiscoverLink(int Id, string Name);

public sealed record JellyfishDiscoverPerson(string Name, string? Role, string? ImageUrl);
