using System.Text.RegularExpressions;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>What the Discover page prefers, for everybody (docs/decisioni/0010), as in Seerr. Null: no preference.</summary>
/// <param name="DiscoverRegion">Country of the releases, such as IT: also for the date and the rating in the page of a title.</param>
/// <param name="StreamingRegion">Country of the streaming services; without it, the one of the server's metadata.</param>
/// <param name="OriginalLanguage">Only titles in these languages, such as it or it|en.</param>
public sealed partial record JellyfishDiscoverSettings(string? DiscoverRegion, string? StreamingRegion, string? OriginalLanguage)
{
    /// <summary>Tidy, or refused.</summary>
    internal JellyfishDiscoverSettings Check()
        => new(
            Clean(DiscoverRegion?.ToUpperInvariant(), Country(), nameof(DiscoverRegion)),
            Clean(StreamingRegion?.ToUpperInvariant(), Country(), nameof(StreamingRegion)),
            Clean(OriginalLanguage, Languages(), nameof(OriginalLanguage)));

    private static string? Clean(string? text, Regex rule, string field)
        => string.IsNullOrWhiteSpace(text) ? null
            : rule.IsMatch(text) ? text
            : throw new JellyfishEngineException(JellyfishError.InvalidRequest, $"{field}: not known");

    [GeneratedRegex("^[A-Z]{2}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Country();

    [GeneratedRegex("^[a-z]{2}(\\|[a-z]{2}){0,19}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Languages();
}
