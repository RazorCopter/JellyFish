using System;
using System.Text.RegularExpressions;
using NLog;
using NLog.Targets;
using NzbDrone.Common.Instrumentation;

namespace Jellyfish.Engine;

/// <summary>Hands the engine's log to the host, without secrets: the engine cleans them in its own targets only.</summary>
internal sealed partial class ForwardTarget : TargetWithLayout
{
    private const int MaxLength = 4000;

    private readonly Action<string, string, string, Exception> _log;
    private readonly Action<string, Exception> _failed;

    /// <param name="log">May be null.</param>
    /// <param name="failed">Told of every exception the engine writes in its log, with the name of the class that does.</param>
    public ForwardTarget(Action<string, string, string, Exception> log, Action<string, Exception> failed)
    {
        _log = log;
        _failed = failed;
        Name = "jellyfish";
    }

    protected override void Write(LogEventInfo logEvent)
    {
        if (logEvent.Exception is not null)
        {
            _failed(logEvent.LoggerName, logEvent.Exception);
        }

        if (_log is null)
        {
            return;
        }

        var message = logEvent.Exception is null
            ? logEvent.FormattedMessage
            : logEvent.FormattedMessage + Environment.NewLine + logEvent.Exception;

        // The exception object is not handed over: its text and response body may hold keys.
        _log(logEvent.Level.Name, logEvent.LoggerName, Clean(message), null);
    }

    internal static string Clean(string message)
    {
        message = CleanseLogMessage.Cleanse(message);
        if (message is not null)
        {
            message = QueryValue().Replace(message, "${name}=(removed)");
        }

        return message is { Length: > MaxLength } ? message[..MaxLength] + " [...]" : message;
    }

    // The engine knows some names of keys, but the definition of a site may choose any: only harmless ones are kept.
    [GeneratedRegex(@"(?<name>[?&](?!(?:q|query|t|cat|categories|season|ep|year|limit|offset|page|extended|language|(?:imdb|tmdb|tvdb)_?id)=)[^=&?\s""']+)=[^&\s""'<>\])]+", RegexOptions.IgnoreCase)]
    private static partial Regex QueryValue();
}
