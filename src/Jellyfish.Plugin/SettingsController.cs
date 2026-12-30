using System.Net.Mime;
using System.Text.Json;
using Jellyfish.Contracts;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>
/// The settings of the movie and series modules (docs/decisioni/0009). Administrators only. The bodies are those of the
/// engines' v3 API: they go through as they are, and the engine checks them.
/// </summary>
[ApiController]
[Route("Jellyfish/Settings/{type:regex(^(movie|series)$)}")]
[Authorize(Policy = Policies.RequiresElevation)]
[EngineErrorFilter]
public sealed class SettingsController(EngineManager engines) : ControllerBase
{
    [HttpGet("{kind}")]
    public ActionResult GetSettings([FromRoute] string type, [FromRoute] JellyfishSettingsKind kind)
        => Raw(Settings(type).Get(kind));

    /// <summary>What a new profile starts from, or the conditions a format can have.</summary>
    [HttpGet("{kind}/Template")]
    public ActionResult GetSettingsTemplate([FromRoute] string type, [FromRoute] JellyfishSettingsKind kind)
        => Raw(Settings(type).GetTemplate(kind));

    /// <summary>Adds a profile, a format or a delay.</summary>
    [HttpPost("{kind}")]
    public ActionResult<JellyfishSettingsId> AddSettings([FromRoute] string type, [FromRoute] JellyfishSettingsKind kind, [FromBody] JsonElement body)
        => kind is JellyfishSettingsKind.Profiles or JellyfishSettingsKind.Formats or JellyfishSettingsKind.Delays
            ? new JellyfishSettingsId(Settings(type).Save(kind, 0, body.GetRawText()))
            : NotFound();

    [HttpPut("{kind}/{id:int:min(1)}")]
    public ActionResult UpdateSettings([FromRoute] string type, [FromRoute] JellyfishSettingsKind kind, [FromRoute] int id, [FromBody] JsonElement body)
    {
        if (kind is not (JellyfishSettingsKind.Profiles or JellyfishSettingsKind.Formats or JellyfishSettingsKind.Delays))
        {
            return NotFound();
        }

        Settings(type).Save(kind, id, body.GetRawText());
        return NoContent();
    }

    /// <summary>Stores names, files or the changed definitions.</summary>
    [HttpPut("{kind}")]
    public ActionResult SaveSettings([FromRoute] string type, [FromRoute] JellyfishSettingsKind kind, [FromBody] JsonElement body)
    {
        if (kind is not (JellyfishSettingsKind.Naming or JellyfishSettingsKind.Files or JellyfishSettingsKind.Definitions))
        {
            return NotFound();
        }

        Settings(type).Save(kind, 0, body.GetRawText());
        return NoContent();
    }

    [HttpDelete("{kind}/{id:int:min(1)}")]
    public ActionResult DeleteSettings([FromRoute] string type, [FromRoute] JellyfishSettingsKind kind, [FromRoute] int id)
    {
        Settings(type).Delete(kind, id);
        return NoContent();
    }

    /// <summary>Example names for the given rules, without storing them.</summary>
    [HttpPost("Naming/Preview")]
    public ActionResult PreviewNaming([FromRoute] string type, [FromBody] JsonElement body) => Raw(Settings(type).PreviewNaming(body.GetRawText()));

    /// <summary>The profile of the new requests.</summary>
    [HttpGet("Profiles/Default")]
    public ActionResult<JellyfishSettingsId> GetDefaultProfile([FromRoute] string type) => new JellyfishSettingsId(Settings(type).DefaultProfile);

    [HttpPut("Profiles/Default")]
    public ActionResult SetDefaultProfile([FromRoute] string type, [FromBody] JellyfishSettingsId profile)
    {
        Settings(type).DefaultProfile = profile.Id;
        return NoContent();
    }

    /// <summary>Every followed title with its profile.</summary>
    [HttpGet("Titles")]
    public ActionResult<IReadOnlyList<JellyfishTitleProfile>> GetTitleProfiles([FromRoute] string type) => Ok(Settings(type).GetTitleProfiles());

    /// <summary>Gives a profile to one or more titles. Nothing is searched.</summary>
    [HttpPut("Titles")]
    public ActionResult<JellyfishProfileChange> SetTitleProfile([FromRoute] string type, [FromBody] JellyfishTitleSelection selection)
        => new JellyfishProfileChange(Settings(type).SetTitleProfile(selection.ProfileId, selection.TitleIds.ToHashSet()));

    private ILibrarySettings Settings(string type)
        => (type == "movie" ? engines.Movies.Running?.Settings : engines.Series.Running?.Settings)
            ?? throw new JellyfishRequestException(StatusCodes.Status503ServiceUnavailable, "The module is off");

    private ContentResult Raw(string json) => Content(json, MediaTypeNames.Application.Json);
}

public sealed record JellyfishSettingsId(int Id);

/// <param name="TitleIds">Ids given by the list of the titles.</param>
public sealed record JellyfishTitleSelection(int ProfileId, IReadOnlyList<int> TitleIds);

public sealed record JellyfishProfileChange(int Changed);
