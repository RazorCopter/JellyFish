using Jellyfin.Database.Implementations.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>The titles a user wants to remember (docs/decisioni/0010). To see them there is the list "watchlist" of the Discover page.</summary>
[ApiController]
[Route("Jellyfish/Watchlist")]
[Authorize]
[EngineErrorFilter]
public sealed class WatchlistController(DiscoverService discover, CatalogLibrary library, Preferences preferences) : ControllerBase
{
    private const string Title = "{type:regex(^(movie|series)$)}/{id:int:min(1)}";

    /// <summary>Only which ones: enough to mark them.</summary>
    [HttpGet]
    public ActionResult<IEnumerable<JellyfishWatchlistEntry>> GetWatchlist()
        => Ok(library.UserOf(User) is { } user ? preferences.Store.Watchlist(user.Id).Select(w => new JellyfishWatchlistEntry(w.Type, w.TitleId)) : []);

    /// <param name="id">As in the catalog: TMDB id of a movie, TVDB id of a series.</param>
    [HttpPut(Title)]
    public async Task<ActionResult> AddToWatchlist([FromRoute] string type, [FromRoute] int id, CancellationToken cancellationToken)
    {
        var user = Owner();
        if (await discover.FindAsync(type, id, user, cancellationToken).ConfigureAwait(false) is not { } found)
        {
            return NotFound();
        }

        preferences.Store.Watch(user.Id, found);
        return NoContent();
    }

    [HttpDelete(Title)]
    public ActionResult RemoveFromWatchlist([FromRoute] string type, [FromRoute] int id)
    {
        preferences.Store.Unwatch(Owner().Id, type, id);
        return NoContent();
    }

    private User Owner() => library.UserOf(User) ?? throw new JellyfishRequestException(StatusCodes.Status403Forbidden, "A list belongs to a user");
}

/// <param name="Type">movie or series.</param>
/// <param name="TitleId">As in the catalog: TMDB id of a movie, TVDB id of a series.</param>
public sealed record JellyfishWatchlistEntry(string Type, int TitleId);
