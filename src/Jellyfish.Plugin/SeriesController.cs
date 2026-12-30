using Jellyfish.Contracts;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

[ApiController]
[Route("Jellyfish/Series")]
[Authorize(Policy = Policies.RequiresElevation)]
[EngineErrorFilter]
public sealed class SeriesController : ControllerBase
{
    // Only maintenance tasks, as for the movie engine.
    private static readonly HashSet<string> Commands = new(StringComparer.Ordinal)
    {
        "CheckHealth", "Housekeeping", "ProcessMonitoredDownloads", "RefreshMonitoredDownloads", "RefreshSeries", "RssSync"
    };

    private readonly EngineManager _engines;

    public SeriesController(EngineManager engines) => _engines = engines;

    private ISeriesEngine? Engine => _engines.Series.Running;

    [HttpGet]
    public ActionResult<IReadOnlyList<JellyfishSeries>> GetSeries()
        => Engine is { } engine ? Ok(engine.GetSeries()) : Unavailable();

    [HttpPost]
    public ActionResult<JellyfishSeries> AddSeries([FromBody] JellyfishSeriesDraft draft)
        => Engine is { } engine ? engine.AddSeries(draft) : Unavailable();

    [HttpPost("Setup")]
    public ActionResult Setup([FromBody] JellyfishSeriesSetup setup)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        engine.Configure(setup);
        return NoContent();
    }

    [HttpGet("{seriesId}/Episodes")]
    public ActionResult<IReadOnlyList<JellyfishEpisode>> GetEpisodes([FromRoute] int seriesId)
        => Engine is { } engine ? Ok(engine.GetEpisodes(seriesId)) : Unavailable();

    [HttpGet("Calendar")]
    public ActionResult<IReadOnlyList<JellyfishEpisode>> GetCalendar([FromQuery] DateTime from, [FromQuery] DateTime to)
        => Engine is { } engine ? Ok(engine.GetCalendar(from.ToUniversalTime(), to.ToUniversalTime())) : Unavailable();

    [HttpPost("Episodes/Monitored")]
    public ActionResult SetEpisodesMonitored([FromBody] int[] episodeIds, [FromQuery] bool monitored)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        engine.SetEpisodesMonitored(episodeIds, monitored);
        return NoContent();
    }

    [HttpPost("{seriesId}/Seasons/{season}/Monitored")]
    public ActionResult SetSeasonMonitored([FromRoute] int seriesId, [FromRoute] int season, [FromQuery] bool monitored)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        engine.SetSeasonMonitored(seriesId, season, monitored);
        return NoContent();
    }

    [HttpGet("Episodes/{episodeId}/Releases")]
    public async Task<ActionResult<IReadOnlyList<JellyfishRelease>>> SearchEpisode([FromRoute] int episodeId, CancellationToken cancellationToken)
        => Engine is { } engine
            ? Ok(await engine.SearchEpisodeAsync(episodeId, cancellationToken).ConfigureAwait(false))
            : Unavailable();

    [HttpGet("{seriesId}/Seasons/{season}/Releases")]
    public async Task<ActionResult<IReadOnlyList<JellyfishRelease>>> SearchSeason([FromRoute] int seriesId, [FromRoute] int season, CancellationToken cancellationToken)
        => Engine is { } engine
            ? Ok(await engine.SearchSeasonAsync(seriesId, season, cancellationToken).ConfigureAwait(false))
            : Unavailable();

    [HttpPost("Grab")]
    public async Task<ActionResult> Grab([FromQuery] string releaseId, CancellationToken cancellationToken)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        await engine.GrabAsync(releaseId, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpPost("Downloads/Process")]
    public async Task<ActionResult> ProcessDownloads(CancellationToken cancellationToken)
    {
        if (Engine is not { } engine)
        {
            return Unavailable();
        }

        await engine.ProcessDownloadsAsync(cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpPost("Commands/{name}")]
    public async Task<ActionResult<object>> RunCommand([FromRoute] string name, CancellationToken cancellationToken)
    {
        if (!Commands.Contains(name))
        {
            return BadRequest(new { Error = "Unknown command" });
        }

        return Engine is { } engine
            ? new { Status = await engine.RunCommandAsync(name, cancellationToken).ConfigureAwait(false) }
            : Unavailable();
    }

    private StatusCodeResult Unavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable);
}
