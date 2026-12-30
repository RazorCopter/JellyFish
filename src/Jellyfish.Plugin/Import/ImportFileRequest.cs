using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Import asked with a file, for the migration of a server: who can write in the data folder needs no account.
/// data/jellyfish/import-request.json is a JellyfishImportDraft plus "Apply" (false: preview only). It is read once,
/// when the modules have started, and the result goes to import-report.json next to it (docs/decisioni/0007).
/// </summary>
public sealed class ImportFileRequest(EngineManager engines, ImportService import, IApplicationPaths paths, ILogger<ImportFileRequest> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var folder = Path.Combine(paths.DataPath, "jellyfish");
        var request = Path.Combine(folder, "import-request.json");
        var report = Path.Combine(folder, "import-report.json");
        var done = Path.Combine(folder, "import-request.done.json");
        var taken = Path.Combine(folder, "import-request.running.json");
        try
        {
            if (File.Exists(taken))
            {
                // The server was closed in the middle: who asked must not read the report of the time before, nor wait forever.
                logger.LogError("The last import asked by file was interrupted by a restart: what it had already added is there, ask it again");
                await WriteAsync(report, new { Error = "Interrupted" }).ConfigureAwait(false);
                File.Move(taken, done, true);
            }

            if (!File.Exists(request))
            {
                return;
            }

            await engines.Started.WaitAsync(stoppingToken).ConfigureAwait(false);

            // Taken before anything else, reading included: a failure or a restart must not repeat it on its own.
            File.Move(request, taken, true);
            var text = await File.ReadAllTextAsync(taken, stoppingToken).ConfigureAwait(false);
            var draft = JsonSerializer.Deserialize<JellyfishImportDraft>(text, Json) ?? throw new JsonException("Empty request");
            var apply = JsonSerializer.Deserialize<Options>(text, Json)?.Apply == true;

            var result = await import.PreviewAsync(draft, stoppingToken).ConfigureAwait(false);
            if (apply)
            {
                result = await import.ApplyAsync(result.Id).ConfigureAwait(false);
            }

            await WriteAsync(report, result).ConfigureAwait(false);
            File.Move(taken, done, true);
            logger.LogInformation("Import asked by file: done, see {Report}", report);
        }
        catch (Exception e) when (!stoppingToken.IsCancellationRequested)
        {
            // Only the kind of error: the message could hold an address with its key.
            logger.LogError("Import asked by file failed: {Error}", e.GetType().Name);
            try
            {
                if (File.Exists(taken))
                {
                    File.Move(taken, done, true);
                }

                await WriteAsync(report, new { Error = e.GetType().Name }).ConfigureAwait(false);
            }
            catch (Exception other) when (other is IOException or UnauthorizedAccessException)
            {
                // What escapes from a background service closes the whole server, and the container would start again forever.
                logger.LogError("The report of the import cannot be written: {Error}", other.GetType().Name);
            }
        }
    }

    /// <summary>Who waits for the report reads it as soon as it is there: it must never be half written.</summary>
    private static async Task WriteAsync(string report, object content)
    {
        var part = report + ".parte";
        await File.WriteAllTextAsync(part, JsonSerializer.Serialize(content, Json), CancellationToken.None).ConfigureAwait(false);
        File.Move(part, report, true);
    }

    private sealed record Options(bool Apply);
}
