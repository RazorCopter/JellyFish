using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>The copies of the databases (docs/decisioni/0012). Administrators only; nothing of what they hold goes out.</summary>
[ApiController]
[Route("Jellyfish/Copies")]
[Authorize(Policy = Policies.RequiresElevation)]
[EngineErrorFilter]
public sealed class CopiesController(CopyService copies) : ControllerBase
{
    [HttpGet]
    public ActionResult<JellyfishCopies> GetCopies() => copies.List();

    /// <summary>Makes one now, whatever the browser does meanwhile.</summary>
    /// <param name="accept">What is missing, or has become small, since the last whole copy is meant to be so: this one takes its place.</param>
    [HttpPost]
    public async Task<ActionResult<JellyfishCopy>> MakeCopy([FromQuery] bool accept = false) => await copies.MakeAsync(CancellationToken.None, accept).ConfigureAwait(false);
}
