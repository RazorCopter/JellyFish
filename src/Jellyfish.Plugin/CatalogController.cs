using Jellyfish.Contracts;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// The catalog of the interface (docs/decisioni/0003 and 0004): what movies and series share, and the movies.
/// What every user can read holds no path, no indexer and no release name.
/// </summary>
[ApiController]
[Route("Jellyfish/Catalog")]
[Authorize]
[EngineErrorFilter]
public sealed class CatalogController : ControllerBase
{
    private const int MaxQueryLength = 200;

    private readonly EngineManager _engines;
    private readonly CatalogLibrary _library;
    private readonly RequestService _requests;
    private readonly ILogger<CatalogController> _logger;

    public CatalogController(EngineManager engines, CatalogLibrary library, RequestService requests, ILogger<CatalogController> logger)
    {
        _engines = engines;
        _library = library;
        _requests = requests;
        _logger = logger;
    }

    private IMovieEngine? Movies => _engines.Movies.Running;

    private ISeriesEngine? Series => _engines.Series.Running;

    private bool IsAdministrator => User.IsInRole("Administrator");

    private static string? RootFolder => Settings.Current?.MoviesRootFolder;

    private static string? SeriesRootFolder => Settings.Current?.SeriesRootFolder;

    [HttpGet("Capabilities")]
    public ActionResult<JellyfishCatalogCapabilities> GetCapabilities()
    {
        var (movies, series) = (Movies is not null, Series is not null);
        return new JellyfishCatalogCapabilities(
            movies,
            series,
            _engines.Tracker.Running is not null,
            (movies || series) && _requests.IsActive,
            IsAdministrator || ((movies || series) && _requests.MayRequest(_library.UserOf(User), false)),
            IsAdministrator);
    }

    /// <summary>Titles that cannot be played yet: Jellyfin's own search finds the others.</summary>
    /// <param name="language">Of titles and plots, here and below: without it, the one the server uses for its metadata.</param>
    [HttpGet("Search")]
    public async Task<ActionResult<IEnumerable<JellyfishCatalogTitle>>> Search([FromQuery] string? query, [FromQuery] string? language, CancellationToken cancellationToken)
    {
        var (movies, series) = (Movies, Series);
        if (movies is null && series is null)
        {
            return Unavailable();
        }

        query = query?.Trim();
        if (string.IsNullOrEmpty(query) || query.Length > MaxQueryLength || query.Any(char.IsControl))
        {
            return BadRequest(new { Error = $"The query must have from 1 to {MaxQueryLength} characters" });
        }

        var user = _library.UserOf(User);
        language = _library.Language(language);
        var searches = await Task.WhenAll(
            Try(async () => movies is null ? [] : _library.Movies(await movies.SearchTitlesAsync(query, language, cancellationToken).ConfigureAwait(false), user)),
            Try(async () => series is null ? [] : _library.Series(await series.SearchTitlesAsync(query, language, cancellationToken).ConfigureAwait(false), user, false)))
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // Each list has its best results first: they take turns.
        var titles = searches
            .SelectMany(s => s.Titles.Where(t => t.ItemId is null).Select((title, place) => (title, place)))
            .OrderBy(t => t.place)
            .Select(t => t.title)
            .ToList();

        // One service that does not answer must not hide what the other one found.
        return titles.Count == 0 && searches.Select(s => s.Error).FirstOrDefault(e => e is not null) is { } error ? throw error : Ok(_requests.Mark(titles, user));
    }

    [HttpGet("Titles/{tmdbId:int:min(1)}")]
    public async Task<ActionResult<JellyfishCatalogTitle>> GetTitle([FromRoute] int tmdbId, [FromQuery] string? language, CancellationToken cancellationToken)
    {
        if (Movies is not { } engine)
        {
            return Unavailable();
        }

        return await FindAsync(engine, tmdbId, language, cancellationToken).ConfigureAwait(false) is { } title
            ? _requests.Mark([title], _library.UserOf(User)).First()
            : NotFound();
    }

    /// <summary>For who may ask (docs/decisioni/0005): sent at once, or left to an administrator.</summary>
    [HttpPost("Titles/{tmdbId:int:min(1)}/Request")]
    public async Task<ActionResult> RequestTitle([FromRoute] int tmdbId, [FromQuery] string? language, CancellationToken cancellationToken)
    {
        await _requests.RequestAsync(_library.UserOf(User), IsAdministrator, RequestService.Movie, tmdbId, new JellyfishEpisodeScope(), language, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("Titles/{tmdbId:int:min(1)}/Releases")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult<IReadOnlyList<JellyfishRelease>>> GetReleases([FromRoute] int tmdbId, CancellationToken cancellationToken)
    {
        if (Movies is not { } engine)
        {
            return Unavailable();
        }

        return await FindAsync(engine, tmdbId, null, cancellationToken).ConfigureAwait(false) is null
            ? NotFound()
            : Ok(await engine.SearchTitleReleasesAsync(tmdbId, RootFolder, cancellationToken).ConfigureAwait(false));
    }

    [HttpPost("Titles/{tmdbId:int:min(1)}/Releases/{releaseId}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> Download([FromRoute] int tmdbId, [FromRoute] string releaseId, CancellationToken cancellationToken)
    {
        if (Movies is not { } engine)
        {
            return Unavailable();
        }

        if (await FindAsync(engine, tmdbId, null, cancellationToken).ConfigureAwait(false) is null)
        {
            return NotFound();
        }

        await engine.GrabTitleReleaseAsync(tmdbId, releaseId, RootFolder, cancellationToken).ConfigureAwait(false);
        await _requests.SettleAsync(RequestService.Movie, tmdbId, _library.UserOf(User)?.Id).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet("Downloads")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<IEnumerable<JellyfishCatalogDownload>> GetDownloads([FromQuery] string? language)
    {
        language = _library.Language(language);
        var (movies, series) = (Movies, Series);
        if (movies is null && series is null)
        {
            return Unavailable();
        }

        return Ok((movies?.GetDownloads(language) ?? [])
            .Select(d => new JellyfishCatalogDownload("movie", d.Id, d.TmdbId, null, d.Title, null, null, d.Quality, d.Progress, CatalogLibrary.Name(d.Problem), d.Details))
            .Concat((series?.GetDownloads(language) ?? [])
                .Select(d => new JellyfishCatalogDownload("series", d.Id, null, d.TvdbId, d.Title, d.Season, d.Episodes, d.Quality, d.Progress, CatalogLibrary.Name(d.Problem), d.Details))));
    }

    /// <summary>Gives up a download that has a problem: its files are deleted, its release is not taken again, its title is no longer followed.</summary>
    [HttpDelete("Downloads/{type:regex(^(movie|series)$)}/{id:int}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> RemoveDownload([FromRoute] string type, [FromRoute] int id, CancellationToken cancellationToken)
        => RemoveAsync(type, id, false, cancellationToken);

    /// <summary>As above, but the engine looks for another release.</summary>
    [HttpPost("Downloads/{type:regex(^(movie|series)$)}/{id:int}/Retry")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public Task<ActionResult> RetryDownload([FromRoute] string type, [FromRoute] int id, CancellationToken cancellationToken)
        => RemoveAsync(type, id, true, cancellationToken);

    /// <summary>The saved download client, never its password; 204 when there is none.</summary>
    [HttpGet("DownloadClient")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<JellyfishCatalogDownloadClient> GetDownloadClient()
    {
        if (Movies is null && Series is null)
        {
            return Unavailable();
        }

        var movies = Movies?.GetDownloadClient(RootFolder);
        var series = Series?.GetDownloadClient(SeriesRootFolder);
        return (movies ?? series) is { } client
            ? new JellyfishCatalogDownloadClient(client.Host, client.Port, client.Username, movies?.Category, movies?.RootFolder, series?.Category, series?.RootFolder, client.PathMappings)
            : NoContent();
    }

    /// <summary>One download client, with a category and a folder for each module. A module without a folder is left as it is.</summary>
    [HttpPut("DownloadClient")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult SaveDownloadClient([FromBody] JellyfishDownloadClientDraft draft)
    {
        var (movies, series) = (Movies, Series);
        if (movies is null && series is null)
        {
            return Unavailable();
        }

        var forMovies = movies is not null && !string.IsNullOrWhiteSpace(draft.RootFolder);
        var forSeries = series is not null && !string.IsNullOrWhiteSpace(draft.SeriesRootFolder);
        if (!forMovies && !forSeries)
        {
            return BadRequest(new { Error = "Root folder: at least one is needed" });
        }

        // With the same category, or folder, each module would import the files of the other one.
        var savedMovies = movies?.GetDownloadClient(RootFolder);
        var savedSeries = series?.GetDownloadClient(SeriesRootFolder);
        var movieCategory = (forMovies ? draft.Category : savedMovies?.Category)?.Trim() ?? string.Empty;
        var seriesCategory = (forSeries ? draft.SeriesCategory : savedSeries?.Category)?.Trim() ?? string.Empty;
        var movieRoot = forMovies ? draft.RootFolder!.Trim() : savedMovies?.RootFolder;
        var seriesRoot = forSeries ? draft.SeriesRootFolder!.Trim() : savedSeries?.RootFolder;
        if ((forMovies || savedMovies is not null) && (forSeries || savedSeries is not null))
        {
            if (movieCategory.Length == 0 || seriesCategory.Length == 0 || string.Equals(movieCategory, seriesCategory, StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { Error = "Movies and series need two different categories" });
            }

            if (movieRoot is not null && seriesRoot is not null
                && string.Equals(Path.TrimEndingDirectorySeparator(movieRoot), Path.TrimEndingDirectorySeparator(seriesRoot), StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { Error = "Movies and series need two different root folders" });
            }
        }

        JellyfishQBittorrent Client(string category, JellyfishQBittorrent? own, JellyfishQBittorrent? other)
        {
            var client = new JellyfishQBittorrent(draft.Host.Trim(), draft.Port, draft.Username ?? string.Empty, draft.Password ?? string.Empty, category);

            // "Keep the saved password" must also hold for a module that has none yet, if the client is the same.
            return client.Password.Length == 0 && own is null && other is not null
                && string.Equals(other.Host, client.Host, StringComparison.OrdinalIgnoreCase) && other.Port == client.Port && other.Username == client.Username
                    ? client with { Password = other.Password }
                    : client;
        }

        var configuration = Settings.Current;
        var (movieSecret, seriesSecret) = (movies?.GetDownloadClientSecret(), series?.GetDownloadClientSecret());
        if (forMovies)
        {
            movies!.SaveDownloadClient(Client(movieCategory, movieSecret, seriesSecret), movieRoot!, draft.PathMappings);
            configuration?.MoviesRootFolder = movieRoot;
            Settings.Current?.Save();
        }

        if (forSeries)
        {
            series!.SaveDownloadClient(Client(seriesCategory, seriesSecret, movieSecret), seriesRoot!, draft.PathMappings);
            configuration?.SeriesRootFolder = seriesRoot;
            Settings.Current?.Save();
        }

        return NoContent();
    }

    private async Task<ActionResult> RemoveAsync(string type, int id, bool searchAgain, CancellationToken cancellationToken)
    {
        if (type == RequestService.Movie ? Movies is null : Series is null)
        {
            return Unavailable();
        }

        await (type == RequestService.Movie
            ? Movies!.RemoveDownloadAsync(id, searchAgain, cancellationToken)
            : Series!.RemoveDownloadAsync(id, searchAgain, cancellationToken)).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>Null when the title is unknown, or when this user may not know about it.</summary>
    private async Task<JellyfishCatalogTitle?> FindAsync(IMovieEngine engine, int tmdbId, string? language, CancellationToken cancellationToken)
        => await engine.GetTitleAsync(tmdbId, _library.Language(language), cancellationToken).ConfigureAwait(false) is { } title
            ? _library.Movies([title], _library.UserOf(User)).FirstOrDefault()
            : null;

    private async Task<(IReadOnlyList<JellyfishCatalogTitle> Titles, JellyfishEngineException? Error)> Try(Func<Task<IReadOnlyList<JellyfishCatalogTitle>>> search)
    {
        try
        {
            return (await search().ConfigureAwait(false), null);
        }
        catch (JellyfishEngineException e)
        {
            _logger.LogWarning("Catalog search incomplete: {Message}", e.Message);
            return ([], e);
        }
    }

    private StatusCodeResult Unavailable() => StatusCode(StatusCodes.Status503ServiceUnavailable);
}

/// <param name="Requests">Users may ask, and an administrator approves.</param>
public sealed record JellyfishCatalogCapabilities(bool Movies, bool Series, bool Tracker, bool Requests, bool CanRequest, bool CanManage);

/// <param name="Type">movie or series.</param>
/// <param name="Id">Names the download, together with its type, while it is on its way.</param>
/// <param name="Problem">client, stalled or import (docs/decisioni/0006); null while it goes on by itself.</param>
/// <param name="Details">The reasons given by the engine and by the download client: they may hold paths.</param>
public sealed record JellyfishCatalogDownload(
    string Type,
    int Id,
    int? TmdbId,
    int? TvdbId,
    string Title,
    int? Season,
    IReadOnlyList<int>? Episodes,
    string Quality,
    double Progress,
    string? Problem,
    IReadOnlyList<string> Details);

public sealed record JellyfishCatalogDownloadClient(
    string Host,
    int Port,
    string Username,
    string? Category,
    string? RootFolder,
    string? SeriesCategory,
    string? SeriesRootFolder,
    IReadOnlyList<JellyfishPathMapping> PathMappings);

/// <param name="Password">Empty keeps the saved one. It is never returned.</param>
/// <param name="PathMappings">All of them; null leaves the saved ones.</param>
public sealed record JellyfishDownloadClientDraft(
    string Host,
    int Port,
    string? Username,
    string? Password,
    string? Category,
    string? RootFolder,
    string? SeriesCategory = null,
    string? SeriesRootFolder = null,
    IReadOnlyList<JellyfishPathMapping>? PathMappings = null);
