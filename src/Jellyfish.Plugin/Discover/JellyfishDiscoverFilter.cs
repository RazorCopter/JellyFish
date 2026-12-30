using System.Globalization;
using System.Text.RegularExpressions;
using Jellyfish.Contracts;

namespace Jellyfish.Plugin;

/// <summary>How to choose and sort in the lists movies and series, as in the pages of Seerr. Everything is optional.</summary>
/// <param name="Sort">popularity, date, title or score, then .asc or .desc.</param>
/// <param name="Genres">Ids of TMDB, with commas: all of them.</param>
/// <param name="From">First day of release; likewise To, the last one.</param>
/// <param name="MinScore">From 0 to 10; likewise MaxScore.</param>
/// <param name="MinRuntime">Minutes; likewise MaxRuntime.</param>
/// <param name="OriginalLanguage">In place of the one of the settings, such as it or it|en; "all" for any.</param>
/// <param name="Services">Ids of the streaming services, with bars: any of them, in the country of the settings.</param>
public sealed partial record JellyfishDiscoverFilter(
    string? Sort = null,
    string? Genres = null,
    DateOnly? From = null,
    DateOnly? To = null,
    double? MinScore = null,
    double? MaxScore = null,
    int? MinVotes = null,
    int? MinRuntime = null,
    int? MaxRuntime = null,
    string? OriginalLanguage = null,
    string? Services = null)
{
    private const string AnyLanguage = "all";

    /// <summary>For the address of TMDB.</summary>
    /// <param name="country">Of the streaming services.</param>
    internal string ToQuery(bool isMovie, JellyfishDiscoverSettings settings, string country)
    {
        var languages = OriginalLanguage == AnyLanguage ? null : new JellyfishDiscoverSettings(null, null, OriginalLanguage).Check().OriginalLanguage ?? settings.OriginalLanguage;
        var date = isMovie ? "primary_release_date" : "first_air_date";
        var order = (Sort ?? "popularity.desc").Split('.');
        var field = order[0] switch
        {
            "popularity" => "popularity",
            "date" => date,
            "title" => isMovie ? "original_title" : "original_name",
            "score" => "vote_average",
            _ => throw Invalid(nameof(Sort))
        };
        if (order is not [_, "asc" or "desc"])
        {
            throw Invalid(nameof(Sort));
        }

        List<(string Name, string? Value)> values =
        [
            ("region", settings.DiscoverRegion),
            ("with_original_language", languages),
            ("with_genres", Matching(Genres, Ids(), nameof(Genres))),
            (date + ".gte", From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            (date + ".lte", To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("vote_average.gte", Number(MinScore, 10, nameof(MinScore))),
            ("vote_average.lte", Number(MaxScore, 10, nameof(MaxScore))),
            ("vote_count.gte", Number(MinVotes, 1_000_000, nameof(MinVotes))),
            ("with_runtime.gte", Number(MinRuntime, 1000, nameof(MinRuntime))),
            ("with_runtime.lte", Number(MaxRuntime, 1000, nameof(MaxRuntime)))
        ];
        if (Matching(Services, Choices(), nameof(Services)) is { } services)
        {
            values.Add(("watch_region", country));
            values.Add(("with_watch_providers", services));
        }

        return $"?sort_by={field}.{order[1]}&include_adult=false" + string.Concat(values.Where(v => v.Value is not null).Select(v => $"&{v.Name}={Uri.EscapeDataString(v.Value!)}"));
    }

    private static string? Number(double? value, double max, string field)
        => value is null ? null
            : value >= 0 && value <= max ? value.Value.ToString(CultureInfo.InvariantCulture)
            : throw Invalid(field);

    private static string? Matching(string? value, Regex rule, string field)
        => string.IsNullOrEmpty(value) ? null : rule.IsMatch(value) ? value : throw Invalid(field);

    private static JellyfishEngineException Invalid(string field) => new(JellyfishError.InvalidRequest, $"{field}: not valid");

    [GeneratedRegex("^[1-9][0-9]{0,8}(,[1-9][0-9]{0,8}){0,19}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Ids();

    [GeneratedRegex("^[1-9][0-9]{0,8}(\\|[1-9][0-9]{0,8}){0,49}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex Choices();
}
