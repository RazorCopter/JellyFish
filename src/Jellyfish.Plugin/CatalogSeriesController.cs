using Jellyfish.Contracts;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>The series of the catalog (docs/decisioni/0004), known by TVDB id. Same rules as the movies.</summary>
[ApiController]
[Route("Jellyfish/Catalog/Series/{tvdbId:int:min(1)}")]
[Authorize]
[EngineErrorFilter]
public sealed class CatalogSeriesController : ControllerBase
{
    private readonly EngineManager _engines;
    private readonly CatalogLibrary _library;
    private readonly RequestService _requests;

    public CatalogSeriesController(EngineManager engines, CatalogLibrary library, RequestService requests)
    {
        _engines = engines;
        _library = library;
        _requests = requests;
    }

    private ISeriesEngine? Engine => _engines.Series.Running;

    private static string? RootFolder => Settings.Current?.SeriesRootFolder;

    [HttpGet]
    public async Task<ActionResult<JellyfishCatalogTitle>> GetSeriesTitle([FromRoute] int tvdbId, [FromQuery] string? language, CancellationToken cancellationToken)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        return await FindAsync(engine, tvdbId, language, cancellationToken).ConfigureAwait(false) is { } title
            ? _requests.Mark(_library.Series([title], _library.UserOf(User), true), _library.UserOf(User)).First()
            : NotFound();
    }

    /// <summary>Requests the whole series without its specials, a season, or (administrators only) an episode.</summary>
    [HttpPost("Request")]
    public async Task<ActionResult> RequestSeriesTitle([FromRoute] int tvdbId, [FromQuery] int? season, [FromQuery] int? episode, [FromQuery] string? language, CancellationToken cancellationToken)
    {
        if (episode is not null && season is null)
        {
            return SeasonNeeded();
        }

        await _requests.RequestAsync(_library.UserOf(User), User.IsInRole("Administrator"), RequestService.SeriesType, tvdbId, new JellyfishEpisodeScope(season, episode), language, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("Releases")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult<IReadOnlyList<JellyfishRelease>>> GetSeriesReleases([FromRoute] int tvdbId, [FromQuery] int? season, [FromQuery] int? episode, CancellationToken cancellationToken)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        if (season is null)
        {
            return SeasonNeeded();
        }

        return await FindAsync(engine, tvdbId, null, cancellationToken).ConfigureAwait(false) is null
            ? NotFound()
            : Ok(await engine.SearchTitleReleasesAsync(tvdbId, new JellyfishEpisodeScope(season, episode), RootFolder, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("Releases/{releaseId}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> DownloadSeriesRelease([FromRoute] int tvdbId, [FromRoute] string releaseId, CancellationToken cancellationToken)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        if (await FindAsync(engine, tvdbId, null, cancellationToken).ConfigureAwait(false) is null)
        {
            return NotFound();
        }

        await engine.GrabTitleReleaseAsync(tvdbId, releaseId, cancellationToken).ConfigureAwait(false);
        await _requests.SettleAsync(RequestService.SeriesType, tvdbId, _library.UserOf(User)?.Id).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>Null when the series is unknown, or when this user may not know about it.</summary>
    private async Task<JellyfishSeriesDetails?> FindAsync(ISeriesEngine engine, int tvdbId, string? language, CancellationToken cancellationToken)
        => await engine.GetTitleAsync(tvdbId, _library.Language(language), cancellationToken).ConfigureAwait(false) is { } title
            && _library.Series([title with { Episodes = [] }], _library.UserOf(User), false).Count > 0
                ? title
                : null;

    private BadRequestObjectResult SeasonNeeded() => BadRequest(new { Error = "A season is needed" });

    private StatusCodeResult Unavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable);
}
