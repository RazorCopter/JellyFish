using System.Text.RegularExpressions;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>
/// The rows of the Discover page (docs/decisioni/0010): the twelve of Seerr 3.5.2, that can be moved and hidden, and those
/// that the administrator adds, of the kinds that Seerr has.
/// </summary>
internal static partial class DiscoverRows
{
    public const string RecentlyAdded = "recently-added";
    public const string RecentRequests = "recent-requests";
    public const string Watchlist = "watchlist";
    public const string Search = "search";
    public const string MovieKeyword = "movies-keyword";
    public const string SeriesKeyword = "series-keyword";
    public const string MovieGenre = "movies-genre";
    public const string SeriesGenre = "series-genre";
    public const string Studio = "movies-studio";
    public const string Network = "series-network";
    public const string MovieStreaming = "movies-streaming";
    public const string SeriesStreaming = "series-streaming";

    public const int MaxOwn = 50;
    private const int MaxTitle = 100;
    private const int MaxSearch = 200;

    /// <summary>In the order of the types of Seerr (server/constants/discover.ts), from 1 to 12.</summary>
    public static readonly IReadOnlyList<string> BuiltIn =
    [
        RecentlyAdded, RecentRequests, Watchlist, "trending", "movies", "movies-genres", "movies-upcoming", "studios", "series", "series-genres", "series-upcoming", "networks"
    ];

    /// <summary>The next types of Seerr, from 13 to 21.</summary>
    public static readonly IReadOnlyList<string> Own =
        [MovieKeyword, MovieGenre, SeriesKeyword, SeriesGenre, Search, Studio, Network, MovieStreaming, SeriesStreaming];

    /// <summary>As at the beginning: all of them, in the order of Seerr.</summary>
    public static IReadOnlyList<DiscoverRow> Initial => BuiltIn.Select((type, i) => new DiscoverRow(i + 1, type, true, null, null)).ToList();

    /// <summary>The kind of titles of a row: movie, series, or null for both.</summary>
    public static string? KindOf(string type)
        => type == "studios" || type.StartsWith("movies", StringComparison.Ordinal) ? RequestService.Movie
            : type == "networks" || type.StartsWith("series", StringComparison.Ordinal) ? RequestService.SeriesType
            : null;

    public static bool IsValid(string type, string? title, string? data)
        => !string.IsNullOrWhiteSpace(title) && title.Length <= MaxTitle && data is not null && type switch
        {
            MovieKeyword or SeriesKeyword => Ids().IsMatch(data),
            MovieGenre or SeriesGenre or Studio or Network => Id().IsMatch(data),
            MovieStreaming or SeriesStreaming => Services().IsMatch(data),
            Search => !string.IsNullOrWhiteSpace(data) && data.Length <= MaxSearch,
            _ => false
        };

    /// <summary>The whole list as the administrator wants it: every row of the server once, and their own.</summary>
    public static IReadOnlyList<DiscoverRow> Check(IReadOnlyList<JellyfishDiscoverRowDraft>? rows)
    {
        if (rows?.Contains(null!) == true)
        {
            throw Invalid("a row is empty");
        }

        var result = (rows ?? []).Select(r => BuiltIn.Contains(r.Type)
            ? new DiscoverRow(r.Id, r.Type, r.Enabled, null, null)
            : new DiscoverRow(r.Id, r.Type, r.Enabled, r.Title?.Trim(), r.Data?.Trim())).ToList();
        var own = result.Where(r => !BuiltIn.Contains(r.Type)).ToList();
        return result.Count - own.Count != BuiltIn.Count || result.Select(r => r.Type).Intersect(BuiltIn).Count() != BuiltIn.Count
            ? throw Invalid("every row of the server is needed, once")
            : own.Count > MaxOwn ? throw Invalid($"up to {MaxOwn} rows can be added")
            : own.Find(r => !IsValid(r.Type, r.Title, r.Data)) is { } wrong ? throw Invalid($"\"{wrong.Title}\" is not complete")
            : result;
    }

    private static JellyfishEngineException Invalid(string why) => new(JellyfishError.InvalidRequest, "Rows: " + why);

    [GeneratedRegex("^[1-9][0-9]{0,8}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Id();

    [GeneratedRegex("^[1-9][0-9]{0,8}(,[1-9][0-9]{0,8}){0,19}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Ids();

    [GeneratedRegex("^[A-Z]{2},[1-9][0-9]{0,8}(\\|[1-9][0-9]{0,8}){0,49}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Services();
}

/// <param name="Id">0 for a row not saved yet.</param>
/// <param name="Title">Only of a row that was added.</param>
/// <param name="Data">As Seerr writes it: the id of a genre, studio or network; the ids of the keywords, with commas; what to search;
/// the country and the services, as in IT,8|119.</param>
public sealed record DiscoverRow(int Id, string Type, bool Enabled, string? Title, string? Data);

/// <summary>A row to be shown.</summary>
/// <param name="Id">Of a row that was added, for the list "row"; null for those that are always there.</param>
public sealed record JellyfishDiscoverRow(int? Id, string Type, string? Title);

/// <inheritdoc cref="DiscoverRow"/>
public sealed record JellyfishDiscoverRowDraft(int Id, string Type, bool Enabled, string? Title, string? Data);
