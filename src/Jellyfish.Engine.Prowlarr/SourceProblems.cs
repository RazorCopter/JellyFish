using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Jellyfish.Contracts;
using NzbDrone.Common.Http;
using NzbDrone.Core.Exceptions;
using NzbDrone.Core.Http.CloudFlare;
using NzbDrone.Core.IndexerProxies.FlareSolverr;
using NzbDrone.Core.Indexers.Definitions.Cardigann.Exceptions;
using NzbDrone.Core.Indexers.Exceptions;
using NzbDrone.Core.IndexerSearch;
using NzbDrone.Core.ThingiProvider;

namespace Jellyfish.Engine.Prowlarr;

/// <summary>Why an indexer does not work. Prowlarr counts the errors but only writes them in its log.</summary>
internal static partial class SourceProblems
{
    private const int MaxLength = 300;
    private static readonly AsyncLocal<Attempt> Current = new();

    /// <summary>From here on, until the calling async method ends, keeps the first error that the engine logs on its behalf.</summary>
    public static Attempt Watch(ProviderDefinition definition) => Current.Value = new Attempt { Source = definition.Implementation };

    /// <param name="logger">The name of the class that writes: a failure also wakes health checks, which log errors of their own.</param>
    public static void Observe(string logger, Exception error)
    {
        if (Current.Value is { } attempt && (logger == attempt.Source || logger is nameof(FlareSolverr) or nameof(ReleaseSearchService)))
        {
            attempt.Error ??= error;
        }
    }

    /// <param name="solver">Host and port of FlareSolverr, or null.</param>
    /// <param name="secrets">Values that must not appear.</param>
    public static JellyfishSourceProblem Describe(Exception error, string solver, IEnumerable<string> secrets)
        => new(Kind(error, solver), Clean(error.Message, secrets), DateTime.UtcNow);

    /// <summary>For a failed test whose exception the engine kept for itself.</summary>
    public static JellyfishSourceProblem Describe(string message, IEnumerable<string> secrets)
        => new(
            message.Contains("Credentials", StringComparison.OrdinalIgnoreCase) ? "auth"
                : message.Contains("CloudFlare", StringComparison.OrdinalIgnoreCase) ? "antibot"
                : message.Contains("no results were returned", StringComparison.Ordinal) ? "empty"
                : "other",
            Clean(message, secrets),
            DateTime.UtcNow);

    public static string Clean(string message, IEnumerable<string> secrets)
    {
        // The secrets first: a cut or changed address would hide them from the search.
        foreach (var secret in secrets.Where(s => s.Length > 2).OrderByDescending(s => s.Length))
        {
            message = message.Replace(secret, "(removed)", StringComparison.OrdinalIgnoreCase)
                .Replace(Uri.EscapeDataString(secret), "(removed)", StringComparison.OrdinalIgnoreCase);
        }

        // The path too may hold a key.
        message = Host().Replace(Address().Replace(ForwardTarget.Clean(message), "(address)"), "(address)").Trim();
        return message.Length > MaxLength ? message[..MaxLength] + "…" : message;
    }

    private static string Kind(Exception error, string solver)
    {
        var http = error as HttpException;
        if (error is FlareSolverrException
            || (solver is not null && (error.Message.Contains(solver, StringComparison.OrdinalIgnoreCase)
                || http?.Request?.Url.FullUri.Contains(solver, StringComparison.OrdinalIgnoreCase) == true)))
        {
            return "solver";
        }

        return error switch
        {
            CloudFlareProtectionException => "antibot",
            IndexerAuthException or CardigannConfigException => "auth",
            IndexerException { Response.HttpResponse.StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "auth",
            IndexerException when error.Message.Contains("login page", StringComparison.OrdinalIgnoreCase) => "auth",
            IndexerException { Response.HttpResponse.HasHttpServerError: true } => "server",
            TooManyRequestsException or RequestLimitReachedException => "limit",
            UnexpectedHtmlContentException => "response",
            HttpException { Response.StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "auth",
            HttpException { Response.HasHttpServerError: true } => "server",
            HttpException => "refused",
            WebException { Status: WebExceptionStatus.Timeout } or TaskCanceledException or TimeoutException => "timeout",
            WebException or HttpRequestException or SocketException => "unreachable",
            XmlException or JsonException or UnsupportedFeedException or IndexerException => "response",
            ArgumentNullException { ParamName: "fileKey" } => "definition",
            _ => "other"
        };
    }

    [GeneratedRegex(@"\b(?:https?|socks\d?|magnet):[^\s\]\)""'<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    // The second is how Prowlarr names a site behind CloudFlare: the host alone.
    [GeneratedRegex(@"(?<![\w.])[\w-]+(?:\.[\w-]+)+:\d{1,5}\b|(?<=Unable to access )[^\s,]+")]
    private static partial Regex Host();

    internal sealed class Attempt
    {
        public string Source { get; init; }

        public Exception Error { get; set; }
    }
}
