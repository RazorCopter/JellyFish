using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfish.Contracts;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Sends the messages of a Telegram bot. Its token is part of the address: for this reason the client is its own, and not
/// one of the server's factory, which writes the addresses in the log.
/// </summary>
public sealed class TelegramClient : IDisposable
{
    private const int MaxAttempts = 3;
    private const int MaxWaitSeconds = 60;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1 << 20 };
    private readonly string _api = "https://api.telegram.org";

    public TelegramClient(ILogger<TelegramClient> logger)
    {
        // For the tests only, as in TmdbClient: nothing but http on 127.0.0.1 is accepted.
        if (Environment.GetEnvironmentVariable("JELLYFISH_TELEGRAM_URL") is { Length: > 0 } test)
        {
            if (Uri.TryCreate(test, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1")
            {
                _api = $"http://127.0.0.1:{uri.Port}";
                IsTest = true;
                logger.LogWarning("Test Telegram service in use on 127.0.0.1:{Port}", uri.Port);
            }
            else
            {
                logger.LogWarning("JELLYFISH_TELEGRAM_URL ignored: only http://127.0.0.1 is accepted");
            }
        }
    }

    public bool IsTest { get; }

    /// <summary>Fails with a message that is safe to show: what Telegram answered, never the address.</summary>
    /// <param name="isPatient">Tries again when Telegram is busy or cannot be reached: not for who is waiting in front of a page.</param>
    internal async Task SendAsync(string token, TelegramMessage message, bool isPatient, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (error, wait) = await TryAsync(token, message, cancellationToken).ConfigureAwait(false);
            if (error is null)
            {
                return;
            }

            if (message.Photo is not null && wait is null)
            {
                // Telegram downloads the picture by itself, and may not be able to: the text is what matters.
                message = message with { Photo = null };
                continue;
            }

            if (wait is null || !isPatient || attempt >= MaxAttempts)
            {
                throw new JellyfishEngineException(JellyfishError.ExternalService, error);
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(wait.Value, 1, MaxWaitSeconds)), cancellationToken).ConfigureAwait(false);
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>No error when it was sent. The wait, in seconds, is there only when trying again makes sense.</summary>
    private async Task<(string? Error, int? Wait)> TryAsync(string token, TelegramMessage message, CancellationToken cancellationToken)
    {
        try
        {
            var hasPhoto = message.Photo is not null;
            var body = new Body(
                message.ChatId, message.ThreadId, message.Silent, "HTML", message.Photo, hasPhoto ? message.Text : null, hasPhoto ? null : message.Text, hasPhoto ? null : new Preview(true));
            using var response = await _http.PostAsJsonAsync($"{_api}/bot{token}/{(hasPhoto ? "sendPhoto" : "sendMessage")}", body, Json, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return (null, null);
            }

            Answer? answer = null;
            try
            {
                answer = await response.Content.ReadFromJsonAsync<Answer>(Json, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // Not from Telegram: the status is enough.
            }

            var why = answer?.Description is { Length: > 0 } text ? text.Replace(token, "***", StringComparison.Ordinal) : $"HTTP {(int)response.StatusCode}";
            int? wait = response.StatusCode == HttpStatusCode.TooManyRequests ? answer?.Parameters?.RetryAfter ?? 5
                : (int)response.StatusCode >= 500 ? 5
                : null;
            return ($"Telegram: {(why.Length > 200 ? why[..200] : why)}", wait);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Never the message: it could hold the address.
            return ("Telegram does not answer", 10);
        }
    }

    private sealed record Body(
        string ChatId, string? MessageThreadId, bool DisableNotification, string ParseMode, string? Photo, string? Caption, string? Text, Preview? LinkPreviewOptions);

    private sealed record Preview(bool IsDisabled);

    private sealed record Answer(string? Description, AnswerParameters? Parameters);

    private sealed record AnswerParameters(int? RetryAfter);
}

/// <param name="Text">In the HTML that Telegram knows.</param>
internal sealed record TelegramMessage(string ChatId, string? ThreadId, bool Silent, string Text, string? Photo);
