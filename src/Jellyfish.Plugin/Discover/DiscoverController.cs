using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>What there is to ask for (docs/decisioni/0008), for every user within their parental limits. Asking stays in the catalog.</summary>
[ApiController]
[Route("Jellyfish/Discover")]
[Authorize]
[EngineErrorFilter]
public sealed class DiscoverController : ControllerBase
{
    private const string Types = "{type:regex(^(movie|series)$)}";
    private const int MaxQueryLength = 200;

    private readonly DiscoverService _discover;
    private readonly CatalogLibrary _library;
    private readonly Preferences _preferences;

    public DiscoverController(DiscoverService discover, CatalogLibrary library, Preferences preferences)
    {
        _discover = discover;
        _library = library;
        _preferences = preferences;
    }

    /// <param name="list">trending, search, watchlist, recently-added, row (one that the administrator added), movies or series; and these two with -upcoming, -recommended, -similar, -genre, movies-studio, series-network.</param>
    /// <param name="id">For the lists that depend on something: the id that TMDB gives it.</param>
    /// <param name="filter">Only for the lists movies and series.</param>
    [HttpGet("Lists/{list}")]
    public async Task<ActionResult<JellyfishDiscoverPage>> GetDiscoverList(
        [FromRoute] string list, [FromQuery] int? id, [FromQuery] string? query, [FromQuery] string? language, [FromQuery] JellyfishDiscoverFilter filter, CancellationToken cancellationToken, [FromQuery] int page = 1)
        => page is < 1 or > 500 || query?.Length > MaxQueryLength
            ? BadRequest(new { Error = $"Pages go from 1 to 500, and the query has up to {MaxQueryLength} characters" })
            : await _discover.ListAsync(list, id, query, filter, page, language, _library.UserOf(User), cancellationToken).ConfigureAwait(false);

    /// <summary>The rows of the page, in their order, for this user.</summary>
    [HttpGet("Rows")]
    public ActionResult<IEnumerable<JellyfishDiscoverRow>> GetDiscoverRows() => Ok(_discover.Rows());

    /// <summary>All of them, to be changed.</summary>
    [HttpGet("Rows/All")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<IEnumerable<JellyfishDiscoverRowDraft>> GetAllDiscoverRows()
        => Ok(_preferences.Rows.Select(r => new JellyfishDiscoverRowDraft(r.Id, r.Type, r.Enabled, r.Title, r.Data)));

    [HttpPut("Rows")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult SaveDiscoverRows([FromBody] IReadOnlyList<JellyfishDiscoverRowDraft> rows)
    {
        _preferences.Store.SaveRows(DiscoverRows.Check(rows));
        return NoContent();
    }

    /// <summary>As they were at the beginning, without those that were added.</summary>
    [HttpDelete("Rows")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult ResetDiscoverRows()
    {
        _preferences.Store.DeleteRows();
        return NoContent();
    }

    /// <summary>To choose what a new row holds, or how to filter a list.</summary>
    /// <param name="kind">keyword or studio, by their name; streaming-movie or streaming-series, by country.</param>
    [HttpGet("Choices/{kind:regex(^(keyword|studio|streaming-movie|streaming-series)$)}")]
    public async Task<ActionResult<IEnumerable<JellyfishDiscoverCompany>>> GetDiscoverChoices(
        [FromRoute] string kind, [FromQuery] string? query, [FromQuery] string? region, CancellationToken cancellationToken)
        => query?.Length > MaxQueryLength ? BadRequest() : Ok(await _discover.ChoicesAsync(kind, query, region, cancellationToken).ConfigureAwait(false));

    [HttpGet("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<JellyfishDiscoverSettings> GetDiscoverSettings() => _preferences.Discover;

    [HttpPut("Settings")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult SaveDiscoverSettings([FromBody] JellyfishDiscoverSettings settings)
    {
        _preferences.SaveDiscover(settings.Check());
        return NoContent();
    }

    [HttpGet("Genres/" + Types)]
    public async Task<ActionResult<IEnumerable<JellyfishDiscoverGenre>>> GetDiscoverGenres([FromRoute] string type, [FromQuery] string? language, CancellationToken cancellationToken)
        => Ok(await _discover.GenresAsync(type, language, _library.UserOf(User), cancellationToken).ConfigureAwait(false));

    [HttpGet("Companies/" + Types)]
    public ActionResult<IEnumerable<JellyfishDiscoverCompany>> GetDiscoverCompanies([FromRoute] string type) => Ok(_discover.Companies(type));

    /// <param name="id">As in the catalog: TMDB id of a movie, TVDB id of a series.</param>
    [HttpGet("Titles/" + Types + "/{id:int:min(1)}")]
    public async Task<ActionResult<JellyfishDiscoverDetails>> GetDiscoverTitle([FromRoute] string type, [FromRoute] int id, [FromQuery] string? language, CancellationToken cancellationToken)
        => await _discover.DetailsAsync(type, id, language, _library.UserOf(User), cancellationToken).ConfigureAwait(false) is { } title ? title : NotFound();
}
