using Jellyfish.Contracts;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

[ApiController]
[Route("Jellyfish")]
[Authorize(Policy = Policies.RequiresElevation)]
[EngineErrorFilter]
public sealed class JellyfishController : ControllerBase
{
    private readonly EngineManager _engines;
    private readonly RequestService _requests;
    private readonly Preferences _preferences;

    public JellyfishController(EngineManager engines, RequestService requests, Preferences preferences)
    {
        _engines = engines;
        _requests = requests;
        _preferences = preferences;
    }

    [HttpGet("Status")]
    public ActionResult<object> GetStatus()
        => new
        {
            Version = typeof(Plugin).Assembly.GetName().Version?.ToString(),
            RestartRequired = ResidentServices.Outdated,
            Movies = Describe(_engines.Movies.Health, _engines.Movies.EngineVersion),
            Series = Describe(_engines.Series.Health, _engines.Series.EngineVersion),
            Tracker = Describe(_engines.Tracker.Health, _engines.Tracker.EngineVersion),
            Requests = Describe(_requests.Health, null),
            Preferences = Describe(_preferences.Health, null)
        };

    [HttpGet("Tracker/Indexers")]
    public ActionResult<IReadOnlyList<JellyfishIndexerStatus>> GetIndexers()
        => _engines.Tracker.Running is { } tracker ? Ok(tracker.GetIndexers()) : StatusCode(StatusCodes.Status503ServiceUnavailable);

    /// <summary>Torrent indexers the engine knows how to configure (Cardigann and built-in).</summary>
    [HttpGet("Tracker/Catalog")]
    public ActionResult<IReadOnlyList<JellyfishSourceTemplate>> GetIndexerCatalog() => Ok(Tracker().GetIndexerCatalog());

    [HttpGet("Tracker/Catalog/{templateId}")]
    public ActionResult<JellyfishSourceSettings> GetIndexerTemplate([FromRoute] string templateId, [FromQuery] string? language)
        => Tracker().GetIndexerTemplate(templateId, language);

    [HttpPost("Tracker/Catalog/{templateId}")]
    public ActionResult<JellyfishSettingsId> AddIndexer([FromRoute] string templateId, [FromBody] JellyfishSourceChanges changes, [FromQuery] string? language)
        => new JellyfishSettingsId(Tracker().AddIndexer(templateId, changes, language));

    [HttpPost("Tracker/Indexers")]
    public ActionResult SaveIndexer([FromBody] JellyfishTorznabIndexer indexer, [FromQuery] bool useFlareSolverr = false)
    {
        if (_engines.Tracker.Running is not { } tracker)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        tracker.SaveTorznabIndexer(indexer, useFlareSolverr);
        return NoContent();
    }

    [HttpPost("Tracker/FlareSolverr")]
    public ActionResult SaveFlareSolverr([FromBody] JellyfishFlareSolverr proxy)
    {
        if (_engines.Tracker.Running is not { } tracker)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        tracker.SaveFlareSolverr(proxy);
        return NoContent();
    }

    /// <summary>The settings the engine declares for this indexer. Secrets are never told, only whether they are there.</summary>
    [HttpGet("Tracker/Indexers/{id:int:min(1)}")]
    public ActionResult<JellyfishSourceSettings> GetIndexer([FromRoute] int id, [FromQuery] string? language) => Tracker().GetIndexer(id, language);

    [HttpPut("Tracker/Indexers/{id:int:min(1)}")]
    public ActionResult UpdateIndexer([FromRoute] int id, [FromBody] JellyfishSourceChanges changes, [FromQuery] string? language)
    {
        Tracker().SaveIndexer(id, changes, language);
        return NoContent();
    }

    [HttpDelete("Tracker/Indexers/{id:int:min(1)}")]
    public ActionResult DeleteIndexer([FromRoute] int id)
    {
        Tracker().DeleteIndexer(id);
        return NoContent();
    }

    /// <summary>Contacts the indexer. An indexer that does not work is an answer, not an error of this route.</summary>
    [HttpPost("Tracker/Indexers/{id:int:min(1)}/Test")]
    public async Task<ActionResult<JellyfishSourceTest>> TestIndexer([FromRoute] int id, CancellationToken cancellationToken)
        => Result(await Tracker().TestIndexerAsync(id, cancellationToken).ConfigureAwait(false));

    [HttpDelete("Tracker/Indexers/{id:int:min(1)}/Suspension")]
    public ActionResult ResumeIndexer([FromRoute] int id)
    {
        Tracker().ResumeIndexer(id);
        return NoContent();
    }

    /// <summary>204 when there is none.</summary>
    [HttpGet("Tracker/FlareSolverr")]
    public ActionResult<JellyfishSourceSettings> GetFlareSolverr([FromQuery] string? language)
        => Tracker().GetFlareSolverr(language) is { } settings ? settings : NoContent();

    [HttpPut("Tracker/FlareSolverr")]
    public ActionResult UpdateFlareSolverr([FromBody] JellyfishSourceChanges changes, [FromQuery] string? language)
    {
        Tracker().SaveFlareSolverr(changes, language);
        return NoContent();
    }

    [HttpDelete("Tracker/FlareSolverr")]
    public ActionResult DeleteFlareSolverr()
    {
        Tracker().DeleteFlareSolverr();
        return NoContent();
    }

    [HttpPost("Tracker/FlareSolverr/Test")]
    public async Task<ActionResult<JellyfishSourceTest>> TestFlareSolverr(CancellationToken cancellationToken)
        => Result(await Tracker().TestFlareSolverrAsync(cancellationToken).ConfigureAwait(false));

    [HttpGet("Tracker/Search")]
    public async Task<ActionResult<IEnumerable<object>>> SearchTracker([FromQuery] string query, CancellationToken cancellationToken)
    {
        if (_engines.Tracker.Running is not { } tracker)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // Links and guids of private trackers hold the user's passkey: they stay on the server.
        var releases = await tracker.SearchMoviesAsync(new JellyfishMovieQuery(query), cancellationToken).ConfigureAwait(false);
        return Ok(releases.Select(r => new { r.IndexerId, r.Indexer, r.Title, r.Size, r.Seeders, r.Peers, r.PublishDate }));
    }

    [HttpGet("Movies")]
    public ActionResult<IReadOnlyList<JellyfishMovie>> GetMovies()
        => Ready() is { } engine ? Ok(engine.GetMovies()) : StatusCode(StatusCodes.Status503ServiceUnavailable);

    [HttpPost("Movies")]
    public ActionResult<JellyfishMovie> AddMovie([FromBody] JellyfishMovieDraft draft)
        => Ready() is { } engine ? engine.AddMovie(draft) : StatusCode(StatusCodes.Status503ServiceUnavailable);

    [HttpPost("Movies/Setup")]
    public ActionResult Setup([FromBody] JellyfishMovieSetup setup)
    {
        if (Ready() is not { } engine)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        engine.Configure(setup);
        return NoContent();
    }

    [HttpGet("Movies/{movieId}/Releases")]
    public async Task<ActionResult<IReadOnlyList<JellyfishRelease>>> Search([FromRoute] int movieId, CancellationToken cancellationToken)
        => Ready() is { } engine
            ? Ok(await engine.SearchAsync(movieId, cancellationToken).ConfigureAwait(false))
            : StatusCode(StatusCodes.Status503ServiceUnavailable);

    [HttpPost("Movies/Grab")]
    public async Task<ActionResult> Grab([FromQuery] string releaseId, CancellationToken cancellationToken)
    {
        if (Ready() is not { } engine)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        await engine.GrabAsync(releaseId, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>Shows where the server looks for a path reported by the download client.</summary>
    [HttpGet("Movies/Downloads/Path")]
    public ActionResult<object> MapPath([FromQuery] string host, [FromQuery] string path)
        => Ready() is { } engine
            ? new { Path = engine.MapDownloadPath(host, path) }
            : StatusCode(StatusCodes.Status503ServiceUnavailable);

    [HttpPost("Movies/Downloads/Process")]
    public async Task<ActionResult> ProcessDownloads(CancellationToken cancellationToken)
    {
        if (Ready() is not { } engine)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        await engine.ProcessDownloadsAsync(cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpPost("Movies/Commands/{name}")]
    public async Task<ActionResult<object>> RunCommand([FromRoute] string name, CancellationToken cancellationToken)
    {
        if (!Commands.Contains(name))
        {
            return BadRequest(new { Error = "Unknown command" });
        }

        return Ready() is { } engine
            ? new { Status = await engine.RunCommandAsync(name, cancellationToken).ConfigureAwait(false) }
            : StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    // Only maintenance tasks: the engine also has commands, such as its updater, that must not run here.
    private static readonly HashSet<string> Commands = new(StringComparer.Ordinal)
    {
        "CheckHealth", "Housekeeping", "ProcessMonitoredDownloads", "RefreshMonitoredDownloads", "RefreshMovie", "RssSync"
    };

    private static object Describe(EngineHealth health, string? version)
        => new { State = health.State.ToString(), health.Error, Engine = version };

    private static JellyfishSourceTest Result(JellyfishSourceProblem? problem) => new(problem is null, problem);

    private ITrackerEngine Tracker()
        => _engines.Tracker.Running ?? throw new JellyfishRequestException(StatusCodes.Status503ServiceUnavailable, "The module is off");

    private IMovieEngine? Ready() => _engines.Movies.Running;
}

public sealed record JellyfishSourceTest(bool Ok, JellyfishSourceProblem? Problem);
