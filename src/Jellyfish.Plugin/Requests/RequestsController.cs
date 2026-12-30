using Jellyfin.Data.Events.Users;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Events;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>The requests of the users (docs/decisioni/0005). Making one is part of the catalog. With the module off every route answers 503.</summary>
[ApiController]
[Route("Jellyfish/Requests")]
[Authorize]
[EngineErrorFilter]
public sealed class RequestsController : ControllerBase
{
    private readonly RequestService _requests;
    private readonly CatalogLibrary _library;

    public RequestsController(RequestService requests, CatalogLibrary library)
    {
        _requests = requests;
        _library = library;
    }

    private User? Viewer => _library.UserOf(User);

    private bool IsAdministrator => User.IsInRole("Administrator");

    /// <summary>The latest requests of who asks, with what is left of the limits.</summary>
    [HttpGet("Mine")]
    public async Task<ActionResult<JellyfishOwnRequests>> GetOwnRequests([FromQuery] string? language, CancellationToken cancellationToken)
        => await _requests.OwnAsync(Viewer, IsAdministrator, language, cancellationToken).ConfigureAwait(false);

    /// <summary>The requests of everybody: those to decide, the oldest first, or the latest decided ones.</summary>
    [HttpGet]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult<IEnumerable<JellyfishRequestEntry>>> GetRequests([FromQuery] bool pending, [FromQuery] string? language, CancellationToken cancellationToken)
        => Ok(await _requests.AllAsync(pending, Viewer, language, cancellationToken).ConfigureAwait(false));

    [HttpPost("{id:long}/Approve")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> ApproveRequest([FromRoute] long id)
    {
        await _requests.ApproveAsync(id, Viewer?.Id).ConfigureAwait(false);
        return NoContent();
    }

    [HttpPost("{id:long}/Decline")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult DeclineRequest([FromRoute] long id)
    {
        _requests.Decline(id, Viewer?.Id);
        return NoContent();
    }

    [HttpDelete("{id:long}")]
    public ActionResult DeleteRequest([FromRoute] long id)
    {
        _requests.Delete(id, Viewer, IsAdministrator);
        return NoContent();
    }

    [HttpGet("Policies")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult<JellyfishRequestPolicies> GetRequestPolicies() => _requests.Policies();

    [HttpPut("Policies/Default")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult SaveDefaultRequestPolicy([FromBody] JellyfishRequestPolicy policy)
    {
        _requests.SavePolicy(null, policy);
        return NoContent();
    }

    [HttpPut("Policies/{userId:guid}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult SaveRequestPolicy([FromRoute] Guid userId, [FromBody] JellyfishRequestPolicy policy)
    {
        _requests.SavePolicy(userId, policy);
        return NoContent();
    }

    /// <summary>The user goes back to the default policy.</summary>
    [HttpDelete("Policies/{userId:guid}")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult DeleteRequestPolicy([FromRoute] Guid userId)
    {
        _requests.DeletePolicy(userId);
        return NoContent();
    }
}

/// <summary>A deleted user leaves no requests and no preferences behind.</summary>
public sealed class RequestUserDeleted(RequestService requests, Preferences preferences) : IEventConsumer<UserDeletedEventArgs>
{
    public Task OnEvent(UserDeletedEventArgs eventArgs)
    {
        requests.Forget(eventArgs.Argument.Id);
        preferences.Forget(eventArgs.Argument.Id);
        return Task.CompletedTask;
    }
}

/// <param name="CanRequest">False: the user sees the catalog, but cannot ask.</param>
/// <param name="AutoApprove">Requests do not wait for an administrator.</param>
/// <param name="MovieLimit">Most movies in MovieDays days; null for no limit.</param>
/// <param name="SeasonLimit">Most seasons in SeasonDays days; null for no limit.</param>
public sealed record JellyfishRequestPolicy(bool CanRequest, bool AutoApprove, int? MovieLimit, int MovieDays, int? SeasonLimit, int SeasonDays);

public sealed record JellyfishRequestPolicies(JellyfishRequestPolicy Default, IReadOnlyList<JellyfishRequestUser> Users);

/// <param name="Policy">Null when the user follows the default one.</param>
public sealed record JellyfishRequestUser(Guid UserId, string Name, JellyfishRequestPolicy? Policy);

/// <param name="Movies">Null when there is no limit.</param>
/// <param name="Seasons">Null when there is no limit.</param>
public sealed record JellyfishOwnRequests(IReadOnlyList<JellyfishRequestEntry> Items, JellyfishRequestQuota? Movies, JellyfishRequestQuota? Seasons);

public sealed record JellyfishRequestQuota(int Limit, int Days, int Used);

/// <param name="Season">Null with a series: all of it.</param>
/// <param name="Status">pending, approved or declined.</param>
/// <param name="State">Of an approved request, as in the catalog; null when it is not known now.</param>
/// <param name="UserName">Only for administrators.</param>
/// <param name="Problem">Of a failed one, as in the catalog.</param>
public sealed record JellyfishRequestEntry(
    long Id,
    string Type,
    int? TmdbId,
    int? TvdbId,
    string Title,
    int Year,
    string? PosterUrl,
    string? BackdropUrl,
    int? Season,
    int? Episode,
    string Status,
    string? State,
    double? Progress,
    Guid? ItemId,
    DateTime CreatedUtc,
    DateTime? DecidedUtc,
    string? UserName,
    string? Problem);
