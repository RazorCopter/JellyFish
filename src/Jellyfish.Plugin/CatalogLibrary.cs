using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions;
using Jellyfish.Contracts;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using ProviderName = MediaBrowser.Model.Entities.MetadataProvider;

namespace Jellyfish.Plugin;

/// <summary>
/// Joins what the engines know with Jellyfin's library, as one user may see it (docs/decisioni/0003 and 0004).
/// A null user stands for an API key, which can open everything.
/// </summary>
public sealed partial class CatalogLibrary
{
    public const string Partial = "partial";
    public const string Missing = "missing";
    public const string Available = "available";
    private const string Downloading = "downloading";
    private const string Requested = "requested";
    private const string Failed = "failed";

    // A season comes all together, and must not hide the others.
    private const int EpisodesOfARecentSeries = 15;

    private readonly ILibraryManager _library;
    private readonly IUserManager _users;
    private readonly ILocalizationManager _localization;
    private readonly IServerConfigurationManager _configuration;

    public CatalogLibrary(ILibraryManager library, IUserManager users, ILocalizationManager localization, IServerConfigurationManager configuration)
    {
        _configuration = configuration;
        _library = library;
        _users = users;
        _localization = localization;
    }

    public User? UserOf(ClaimsPrincipal principal)
        => Guid.TryParse(principal.FindFirst("Jellyfin-UserId")?.Value, out var id) && id != Guid.Empty ? _users.GetUserById(id) : null;

    /// <summary>The language of titles and plots: that of who asks, or the one the server uses for its metadata.</summary>
    public string Language(string? asked)
        => asked is not null && LanguageCode().IsMatch(asked) ? asked : _configuration.Configuration.PreferredMetadataLanguage;

    /// <summary>The name of a problem, as the interface knows it. Holds nothing reserved.</summary>
    public static string? Name(JellyfishProblem? problem) => problem?.ToString().ToLowerInvariant();

    public bool HasMovie(int tmdbId) => Find(BaseItemKind.Movie, ProviderName.Tmdb, [tmdbId]).Count > 0;

    public bool HasSeries(int tvdbId) => Find(BaseItemKind.Series, ProviderName.Tvdb, [tvdbId]).Count > 0;

    /// <summary>What came last into the libraries this user can open. A series counts for its last episode.</summary>
    public IReadOnlyList<JellyfishCatalogTitle> Recent(User? user, int limit, bool withMovies, bool withSeries)
    {
        List<BaseItem> Last(BaseItemKind kind, int count) => [.. _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [kind],
            Recursive = true,
            IsVirtualItem = false,
            OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
            Limit = count
        })];

        var movies = withMovies ? Last(BaseItemKind.Movie, limit) : [];
        var episodes = withSeries ? Last(BaseItemKind.Episode, limit * EpisodesOfARecentSeries) : [];
        return movies.Select(m => (Item: m, m.DateCreated))
            .Concat(episodes.OfType<Episode>().Where(e => e.Series is not null).Select(e => (Item: (BaseItem)e.Series, e.DateCreated)))
            .OrderByDescending(i => i.DateCreated)
            .DistinctBy(i => i.Item.Id)
            .Where(i => CanOpen(i.Item, user))
            .Take(limit)
            .Select(i => new JellyfishCatalogTitle(
                i.Item is Series ? "series" : "movie",
                i.Item is Series ? null : Id(i.Item, ProviderName.Tmdb),
                i.Item is Series ? Id(i.Item, ProviderName.Tvdb) : null,
                i.Item.Name,
                i.Item.ProductionYear ?? 0,
                i.Item.Overview,
                null,
                Available,
                null,
                i.Item.Id))
            .ToList();
    }

    /// <summary>The movies this user may know about.</summary>
    public List<JellyfishCatalogTitle> Movies(IReadOnlyList<JellyfishMovieDetails> titles, User? user)
    {
        var known = Find(BaseItemKind.Movie, ProviderName.Tmdb, titles.Select(t => t.TmdbId).ToArray());
        var result = new List<JellyfishCatalogTitle>();
        foreach (var title in titles)
        {
            var items = known[title.TmdbId].ToList();

            // Jellyfin may not have identified the file yet, or never: its path is certain.
            if (title.FilePath is not null && _library.FindByPath(title.FilePath, false) is { } imported)
            {
                items.Insert(0, imported);
            }

            var item = items.Find(i => CanOpen(i, user));
            if (item is null && !IsAllowed(user, title.Rating, title.Tags ?? [], UnratedItem.Movie))
            {
                continue;
            }

            // In a library this user cannot open: nothing tells that it is there.
            var state = item is not null ? Available : items.Count > 0 ? Missing : Name(title.State);
            result.Add(new JellyfishCatalogTitle("movie", title.TmdbId, null, title.Title, title.Year, title.Overview, title.PosterUrl, state, state == Downloading ? title.Progress : null, item?.Id, Problem: state == Failed ? Name(title.Problem) : null));
        }

        return result;
    }

    /// <summary>The series this user may know about.</summary>
    /// <param name="withSeasons">Adds the seasons and the episodes.</param>
    public List<JellyfishCatalogTitle> Series(IReadOnlyList<JellyfishSeriesDetails> titles, User? user, bool withSeasons)
    {
        var known = Find(BaseItemKind.Series, ProviderName.Tvdb, titles.Select(t => t.TvdbId).ToArray());
        var result = new List<JellyfishCatalogTitle>();
        foreach (var title in titles)
        {
            var items = SeriesItems(title, known);
            var item = items.Find(i => CanOpen(i, user));
            if (item is null && !IsAllowed(user, title.Rating, [], UnratedItem.Series))
            {
                continue;
            }

            var isHidden = item is null && items.Count > 0;
            var all = EpisodeItems(title.Episodes.Count == 0 ? [] : items);
            var visible = title.Episodes.Count == 0 || user is null ? all : EpisodeItems(items.FindAll(i => CanOpen(i, user)), user);
            var episodes = title.Episodes.Select(e => (e.Season, Episode: ToCatalog(e, all, visible, isHidden))).ToList();
            var regular = episodes.Where(e => e.Season > 0).Select(e => e.Episode).ToList();
            var (state, progress, problem) = Summary(regular.Count > 0 ? regular : episodes.ConvertAll(e => e.Episode));
            var seasons = !withSeasons ? null : episodes.GroupBy(e => e.Season).Select(g =>
            {
                var own = g.Select(e => e.Episode).ToList();
                var (seasonState, seasonProgress, seasonProblem) = Summary(own);
                return new JellyfishCatalogSeason(g.Key, seasonState, seasonProgress, own, Problem: seasonProblem);
            }).ToList();
            result.Add(new JellyfishCatalogTitle("series", null, title.TvdbId, title.Title, title.Year, title.Overview, title.PosterUrl, state, progress, item?.Id, seasons, Problem: problem));
        }

        return result;
    }

    /// <summary>The episodes in the library, whoever may open them.</summary>
    public IReadOnlyCollection<JellyfishEpisodeNumber> OwnedEpisodes(JellyfishSeriesDetails title)
    {
        var all = EpisodeItems(SeriesItems(title, Find(BaseItemKind.Series, ProviderName.Tvdb, [title.TvdbId])));
        return title.Episodes.Where(e => all.Find(e) is not null).Select(e => new JellyfishEpisodeNumber(e.Season, e.Number)).ToList();
    }

    /// <summary>Whether the user may know about a title that is not in the library.</summary>
    public bool IsAllowed(User? user, bool isMovie, string? rating, IReadOnlyList<string> tags)
        => IsAllowed(user, rating, tags, isMovie ? UnratedItem.Movie : UnratedItem.Series);

    private static JellyfishCatalogEpisode ToCatalog(JellyfishEpisodeDetails episode, EpisodeIndex all, EpisodeIndex visible, bool isHidden)
    {
        var item = visible.Find(episode);
        var state = item is not null ? Available
            : isHidden || all.Find(episode) is not null ? Missing
            : Name(episode.State);
        return new JellyfishCatalogEpisode(episode.Number, episode.Title, episode.AirDateUtc, state, state == Downloading ? episode.Progress : null, item?.Id, state == Failed ? Name(episode.Problem) : null);
    }

    /// <summary>One state for many episodes: what is coming first, else only those already aired count, unless none is. A problem of any of them is always told.</summary>
    private static (string State, double? Progress, string? Problem) Summary(List<JellyfishCatalogEpisode> episodes)
    {
        var problem = episodes.Find(e => e.Problem is not null)?.Problem;
        var coming = episodes.Where(e => e.State == Downloading).ToList();
        if (coming.Count > 0)
        {
            return (Downloading, Math.Round(coming.Average(e => e.Progress ?? 0), 1), problem);
        }

        var aired = episodes.Where(e => e.State == Available || e.AirDateUtc is null || e.AirDateUtc <= DateTime.UtcNow).ToList();
        var counted = aired.Count > 0 ? aired : episodes;
        return (counted.All(e => e.State == Missing) ? Missing
            : counted.All(e => e.State == Available) ? Available
            : counted.Any(e => e.State == Missing) ? Partial
            : counted.Any(e => e.State == Failed) ? Failed
            : Requested, null, problem);
    }

    private static string Name(JellyfishTitleState state) => state switch
    {
        JellyfishTitleState.Downloading => Downloading,
        JellyfishTitleState.Imported => Available,
        JellyfishTitleState.Requested => Requested,
        JellyfishTitleState.Failed => Failed,
        _ => Missing
    };

    [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8}){0,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageCode();

    private bool CanOpen(BaseItem item, User? user) => user is null || _library.GetItemById<BaseItem>(item.Id, user) is not null;

    /// <summary>
    /// Jellyfin's own rules (BaseItem.IsParentalAllowed), for a title that is not in the library. What is not
    /// known counts as forbidden as soon as the user has a limit that depends on it.
    /// </summary>
    private bool IsAllowed(User? user, string? rating, IReadOnlyList<string> tags, UnratedItem kind)
    {
        if (user is null)
        {
            return true;
        }

        var blocked = Clean(user.GetPreference(PreferenceKind.BlockedTags));
        var allowed = Clean(user.GetPreference(PreferenceKind.AllowedTags));
        if (blocked.Count > 0 || allowed.Count > 0)
        {
            var own = Clean(tags);
            if (own.Count == 0 || own.Overlaps(blocked) || (allowed.Count > 0 && !own.Overlaps(allowed)))
            {
                return false;
            }
        }

        var score = rating is null ? null : _localization.GetRatingScore(rating);
        if (score is null)
        {
            return user.MaxParentalRatingScore is null && !user.GetPreferenceValues<UnratedItem>(PreferenceKind.BlockUnratedItems).Contains(kind);
        }

        return user.MaxParentalRatingScore is not { } limit
            || score.Score < limit
            || (score.Score == limit && (user.MaxParentalRatingSubScore is not { } subLimit || (score.SubScore ?? 0) <= subLimit));
    }

    private static int? Id(BaseItem item, ProviderName provider)
        => int.TryParse(item.GetProviderId(provider), NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    private static HashSet<string> Clean(IEnumerable<string> tags)
        => tags.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.GetCleanValue()).ToHashSet(StringComparer.Ordinal);

    private ILookup<int, BaseItem> Find(BaseItemKind kind, ProviderName provider, int[] ids)
    {
        var items = ids.Length == 0 ? [] : _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [kind],
            Recursive = true,
            IsVirtualItem = false,
            HasAnyProviderIds = new Dictionary<string, string[]>
            {
                [provider.ToString()] = ids.Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray()
            }
        });

        return items.ToLookup(i => int.TryParse(i.GetProviderId(provider), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0);
    }

    private List<BaseItem> SeriesItems(JellyfishSeriesDetails title, ILookup<int, BaseItem> known)
    {
        var items = known[title.TvdbId].ToList();
        if (title.Folder is not null && _library.FindByPath(title.Folder, true) is Series series && items.TrueForAll(i => i.Id != series.Id))
        {
            items.Insert(0, series);
        }

        return items;
    }

    private EpisodeIndex EpisodeItems(List<BaseItem> series, User? user = null)
        => new(series.Count == 0 ? [] : _library.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.Episode],
            AncestorIds = series.Select(s => s.Id).ToArray(),
            Recursive = true,
            IsVirtualItem = false
        }).OfType<Episode>());

    /// <summary>Finds an episode by the path of its file, which is certain, or by its numbers.</summary>
    private sealed class EpisodeIndex
    {
        private readonly Dictionary<string, Episode> _byPath = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        private readonly Dictionary<(int Season, int Number), Episode> _byNumber = [];

        public EpisodeIndex(IEnumerable<Episode> episodes)
        {
            foreach (var episode in episodes)
            {
                if (!string.IsNullOrEmpty(episode.Path))
                {
                    _byPath.TryAdd(episode.Path, episode);
                }

                if (episode is { ParentIndexNumber: { } season, IndexNumber: { } first })
                {
                    // A file may hold more than one episode; a wrong end must not cover the whole season.
                    var last = Math.Clamp(episode.IndexNumberEnd ?? first, first, first + 20);
                    for (var number = first; number <= last; number++)
                    {
                        _byNumber.TryAdd((season, number), episode);
                    }
                }
            }
        }

        public Episode? Find(JellyfishEpisodeDetails episode)
            => episode.FilePath is not null && _byPath.TryGetValue(episode.FilePath, out var item)
                ? item
                : _byNumber.GetValueOrDefault((episode.Season, episode.Number));
    }
}

/// <param name="Type">movie or series.</param>
/// <param name="State">missing, requested, downloading, failed or available; for a series also partial.</param>
/// <param name="ItemId">Jellyfin's item, only if this user can open it.</param>
/// <param name="Seasons">Only for a series asked by its id.</param>
/// <param name="Pending">True when this user asked for all of it and nobody has approved yet (docs/decisioni/0005).</param>
/// <param name="Problem">Why it failed, or some of its episodes: client, stalled, import or search (docs/decisioni/0006).</param>
public sealed record JellyfishCatalogTitle(
    string Type,
    int? TmdbId,
    int? TvdbId,
    string Title,
    int Year,
    string? Overview,
    string? PosterUrl,
    string State,
    double? Progress,
    Guid? ItemId,
    IReadOnlyList<JellyfishCatalogSeason>? Seasons = null,
    bool? Pending = null,
    string? Problem = null);

/// <param name="Number">0 holds the specials.</param>
public sealed record JellyfishCatalogSeason(int Number, string State, double? Progress, IReadOnlyList<JellyfishCatalogEpisode> Episodes, bool? Pending = null, string? Problem = null);

public sealed record JellyfishCatalogEpisode(int Number, string Title, DateTime? AirDateUtc, string State, double? Progress, Guid? ItemId, string? Problem = null);
