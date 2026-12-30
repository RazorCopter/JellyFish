using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfish.Plugin;

/// <summary>Import from the previous programs (docs/decisioni/0007). Administrators only.</summary>
[ApiController]
[Route("Jellyfish/Import")]
[Authorize(Policy = Policies.RequiresElevation)]
[EngineErrorFilter]
public sealed class ImportController(ImportService import) : ControllerBase
{
    /// <summary>Says what would be imported, and what would not. Nothing changes.</summary>
    [HttpPost("Preview")]
    public async Task<ActionResult<JellyfishImportReport>> PreviewImport([FromBody] JellyfishImportDraft draft, CancellationToken cancellationToken)
        => await import.PreviewAsync(draft, cancellationToken).ConfigureAwait(false);

    /// <summary>Imports what a preview said.</summary>
    [HttpPost("{id:guid}/Apply")]
    public async Task<ActionResult<JellyfishImportReport>> ApplyImport([FromRoute] Guid id) => await import.ApplyAsync(id).ConfigureAwait(false);

    /// <summary>The result of the last import since the server started; 204 if there was none.</summary>
    [HttpGet("Last")]
    public ActionResult<JellyfishImportReport> GetLastImport() => import.Last is { } report ? report : NoContent();
}
