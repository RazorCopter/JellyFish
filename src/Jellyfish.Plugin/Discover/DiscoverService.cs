using System.Globalization;
using Jellyfin.Database.Implementations.Entities;
using Jellyfish.Contracts;
using MediaBrowser.Controller.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// The Discover page (docs/decisioni/0008): lists of TMDB as Seerr shows them, joined with the catalog. A series is
/// known here by its TVDB id, as everywhere else: one that TVDB does not have cannot be asked for, and is left out.
/// </summary>
public sealed class DiscoverService
{
    // TMDB gives 20 titles per page. For who has limits many are dropped: more pages are read, up to these.
    private const int EnoughItems = 10;
    private const int MaxPages = 5;
    private const int LastPage = 500;
    private const int PageSize = 20;
    private const int MaxCast = 20;

    private static readonly TimeSpan KeepList = TimeSpan.FromHours(1);
    private static readonly TimeSpan KeepSearch = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan KeepTitle = TimeSpan.FromDays(1);
    private static readonly TimeSpan KeepFacts = TimeSpan.FromDays(7);

    // The state of a title must not hold back its row.
    private static readonly TimeSpan StateTimeout = TimeSpan.FromSeconds(6);

    private readonly EngineManager _engines;
    private readonly CatalogLibrary _library;
    private readonly RequestService _requests;
    private readonly TmdbClient _tmdb;
    private readonly TmdbArtwork _artwork;
    private readonly Preferences _preferences;
    private readonly IServerConfigurationManager _configuration;
    private readonly ILogger<DiscoverService> _logger;

    public DiscoverService(
        EngineManager engines,
        CatalogLibrary library,
        RequestService requests,
        TmdbClient tmdb,
        TmdbArtwork artwork,
        Preferences preferences,
        IServerConfigurationManager configuration,
        ILogger<DiscoverService> logger)
    {
        _engines = engines;
        _library = library;
        _requests = requests;
        _tmdb = tmdb;
        _artwork = artwork;
        _preferences = preferences;
        _configuration = configuration;
        _logger = logger;
    }

    private bool HasMovies => _engines.Movies.Running is not null;

    private bool HasSeries => _engines.Series.Running is not null;

    /// <param name="list">One of those of <see cref="Address"/>.</param>
    /// <param name="id">Of a genre, a studio or network, or of the title that others are similar to (always TMDB's), as the list wants.</param>
    public async Task<JellyfishDiscoverPage> ListAsync(string list, int? id, string? query, JellyfishDiscoverFilter filter, int page, string? language, User? user, CancellationToken cancellationToken)
    {
        if (!HasMovies && !HasSeries)
        {
            throw ModuleOff();
        }

        if (list == "watchlist")
        {
            return await WatchlistAsync(page, language, user, cancellationToken).ConfigureAwait(false);
        }

        if (list == DiscoverRows.RecentlyAdded)
        {
            return new JellyfishDiscoverPage(_requests.Mark(await RecentAsync(user, cancellationToken).ConfigureAwait(false), user).ToList(), null);
        }

        string? data = null;
        if (list == "row")
        {
            var row = Rows(true).FirstOrDefault(r => r.Id == id && r.Data is not null) ?? throw new JellyfishEngineException(JellyfishError.NotFound, "This row is no longer there");
            (list, data, query) = (row.Type, row.Data, row.Type == DiscoverRows.Search ? row.Data : null);
            id = int.TryParse(data, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        var (path, kind) = Address(list, id, query, _library.Language(language), list is "movies" or "series" ? filter : new JellyfishDiscoverFilter(), data);
        if (kind is not null && !IsOn(kind))
        {
            throw ModuleOff();
        }

        var items = new List<JellyfishCatalogTitle>();
        var seen = new HashSet<(string, int?)>();
        int? next = page;
        for (var read = 0; next is { } current && items.Count < EnoughItems && read < MaxPages; read++)
        {
            var found = await _tmdb.GetAsync<TmdbPage>($"{path}&page={current}", list == "search" ? KeepSearch : KeepList, cancellationToken).ConfigureAwait(false);
            var titles = (found?.Results ?? [])
                .Select(t => (Kind: kind ?? KindOf(t), Title: t))
                .Where(t => t.Kind is not null && !t.Title.Adult && IsOn(t.Kind))
                .Select(t => (t.Kind!, t.Title))
                .ToList();
            items.AddRange((await JoinAsync(titles, user, cancellationToken).ConfigureAwait(false)).Where(t => seen.Add((t.Type, t.TmdbId ?? t.TvdbId))));
            next = found is not null && current < Math.Min(found.TotalPages, LastPage) ? current + 1 : null;
        }

        return new JellyfishDiscoverPage(_requests.Mark(items, user).ToList(), next);
    }

    /// <summary>The TVDB id of a series of TMDB. Null when it has none, or TMDB does not answer.</summary>
    public async Task<int?> TvdbIdAsync(int tmdbId, CancellationToken cancellationToken)
        => (await TryFactsAsync(RequestService.SeriesType, tmdbId, cancellationToken).ConfigureAwait(false))?.ExternalIds?.TvdbId is > 0 and var id ? id : null;

    /// <summary>A title as it is kept in a watchlist. Null when it is not known, or when this user may not know about it.</summary>
    /// <param name="titleId">As in the catalog: TMDB id of a movie, TVDB id of a series.</param>
    public async Task<WatchedTitle?> FindAsync(string type, int titleId, User? user, CancellationToken cancellationToken)
    {
        Check(type);
        return await _artwork.TitleAsync(type, titleId, _library.Language(null), cancellationToken).ConfigureAwait(false) is { Adult: false } title
            && (await JoinAsync(type, titleId, title, user, cancellationToken).ConfigureAwait(false)).Count > 0
            ? new WatchedTitle(type, titleId, title.Id, title.ShownTitle, title.Year, DateTime.UtcNow)
            : null;
    }

    /// <summary>The rows to show, without those of a module that is off.</summary>
    public IReadOnlyList<JellyfishDiscoverRow> Rows()
        => !HasMovies && !HasSeries
            ? throw ModuleOff()
            : Rows(true)
                .Where(r => DiscoverRows.KindOf(r.Type) is not { } kind || IsOn(kind))
                .Where(r => r.Type != DiscoverRows.RecentRequests || _requests.IsActive)
                .Select(r => new JellyfishDiscoverRow(r.Data is null ? null : r.Id, r.Type, r.Title))
                .ToList();

    /// <summary>What a new row may hold, for who is choosing.</summary>
    public async Task<IReadOnlyList<JellyfishDiscoverCompany>> ChoicesAsync(string kind, string? query, string? region, CancellationToken cancellationToken)
    {
        if (kind.StartsWith("streaming", StringComparison.Ordinal))
        {
            var country = new JellyfishDiscoverSettings(null, region, null).Check().StreamingRegion ?? _preferences.Discover.StreamingRegion ?? Country;
            var providers = await _tmdb.GetAsync<TmdbProviders>(
                $"/watch/providers/{(kind.EndsWith(RequestService.Movie, StringComparison.Ordinal) ? "movie" : "tv")}?watch_region={country}&language={_library.Language(null)}", KeepTitle, cancellationToken).ConfigureAwait(false);
            return (providers?.Results ?? []).Where(p => !string.IsNullOrEmpty(p.ProviderName)).Select(p => new JellyfishDiscoverCompany(p.ProviderId, p.ProviderName!, _tmdb.Image("w92", p.LogoPath))).ToList();
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var found = await _tmdb.GetAsync<TmdbNamedPage>($"/search/{(kind == "studio" ? "company" : "keyword")}?query={Uri.EscapeDataString(query.Trim())}", KeepSearch, cancellationToken).ConfigureAwait(false);
        return (found?.Results ?? []).Where(c => !string.IsNullOrEmpty(c.Name)).Select(c => new JellyfishDiscoverCompany(c.Id, c.Name!, _tmdb.Image("w92", c.LogoPath))).ToList();
    }

    /// <summary>The genres in alphabetical order, with a picture taken from one of their titles, as in Seerr.</summary>
    public async Task<IReadOnlyList<JellyfishDiscoverGenre>> GenresAsync(string type, string? language, User? user, CancellationToken cancellationToken)
    {
        Check(type);
        language = _library.Language(language);
        var kind = type == RequestService.Movie ? "movie" : "tv";
        var genres = (await _tmdb.GetAsync<TmdbGenres>($"/genre/{kind}/list?language={language}", KeepTitle, cancellationToken).ConfigureAwait(false))?.Genres ?? [];
        if (genres.Any(g => string.IsNullOrEmpty(g.Name)))
        {
            // Not all of them are translated.
            var english = (await _tmdb.GetAsync<TmdbGenres>($"/genre/{kind}/list?language=en", KeepTitle, cancellationToken).ConfigureAwait(false))?.Genres ?? [];
            genres = genres.Select(g => string.IsNullOrEmpty(g.Name) ? english.FirstOrDefault(e => e.Id == g.Id) ?? g : g).ToList();
        }

        // A picture could come from a title that this user may not know about.
        var hasPictures = IsFree(user, type);
        var all = All(type == RequestService.Movie, new JellyfishDiscoverFilter());
        var tiles = await Task.WhenAll(genres.Where(g => !string.IsNullOrEmpty(g.Name)).Select(async genre =>
        {
            var (dark, light) = SeerrTiles.Genres.TryGetValue(genre.Id, out var own) ? own : SeerrTiles.Genres[0];
            string? backdrop = null;
            if (hasPictures)
            {
                try
                {
                    var titles = await _tmdb.GetAsync<TmdbPage>($"{all}&with_genres={genre.Id}&page=1", KeepTitle, cancellationToken).ConfigureAwait(false);
                    var backdrops = (titles?.Results ?? []).Where(t => !string.IsNullOrEmpty(t.BackdropPath)).Select(t => t.BackdropPath).Take(5).ToList();
                    backdrop = backdrops.LastOrDefault();
                }
                catch (JellyfishEngineException)
                {
                    // The tile stays plain.
                }
            }

            return new JellyfishDiscoverGenre(genre.Id, genre.Name!, _tmdb.Image($"w1280_filter(duotone,{dark},{light})", backdrop), "#" + dark);
        })).ConfigureAwait(false);
        return tiles.OrderBy(t => t.Name, StringComparer.Create(Culture(language), CompareOptions.IgnoreCase)).ToList();
    }

    public IReadOnlyList<JellyfishDiscoverCompany> Companies(string type)
    {
        Check(type);
        return (type == RequestService.Movie ? SeerrTiles.Studios : SeerrTiles.Networks)
            .Select(c => new JellyfishDiscoverCompany(c.Id, c.Name, _tmdb.Image("w780_filter(duotone,ffffff,bababa)", c.Logo)))
            .ToList();
    }

    /// <summary>Null when TMDB does not know the title, or when this user may not know about it.</summary>
    /// <param name="titleId">As in the catalog: TMDB id of a movie, TVDB id of a series.</param>
    public async Task<JellyfishDiscoverDetails?> DetailsAsync(string type, int titleId, string? language, User? user, CancellationToken cancellationToken)
    {
        Check(type);
        language = _library.Language(language);
        var isMovie = type == RequestService.Movie;
        var tmdbId = isMovie ? titleId : (await _artwork.TitleAsync(type, titleId, language, cancellationToken).ConfigureAwait(false))?.Id;
        if (tmdbId is null
            || await _tmdb.GetAsync<TmdbDetails>($"/{(isMovie ? "movie" : "tv")}/{tmdbId}?append_to_response=credits,watch/providers&language={language}", KeepTitle, cancellationToken).ConfigureAwait(false) is not { Adult: false } title)
        {
            return null;
        }

        var facts = await FactsAsync(type, tmdbId.Value, cancellationToken).ConfigureAwait(false);
        if ((await JoinAsync(type, titleId, title, user, cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return null;
        }

        static IReadOnlyList<JellyfishDiscoverLink> Links(IReadOnlyList<TmdbNamed>? names)
            => (names ?? []).Where(n => !string.IsNullOrEmpty(n.Name)).Select(n => new JellyfishDiscoverLink(n.Id, n.Name!)).ToList();

        static string? Text(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

        var settings = _preferences.Discover;
        var streaming = settings.StreamingRegion ?? Country;
        var authors = isMovie ? title.Credits?.Crew?.Where(c => c.Job == "Director") : title.CreatedBy;
        return new JellyfishDiscoverDetails(
            title.Id,
            title.ShownTitle,
            title.Year,
            Text(title.Tagline),
            Text(title.Overview),
            _tmdb.Image("w600_and_h900_bestv2", title.PosterPath),
            _tmdb.Image(TmdbArtwork.BackdropSize, title.BackdropPath),
            facts?.DateIn(settings.DiscoverRegion) ?? Text(title.Date),
            (title.Runtime ?? title.EpisodeRunTime?.FirstOrDefault()) is > 0 and var minutes ? minutes : null,
            facts?.RatingIn(settings.DiscoverRegion) ?? facts?.Rating(Country)?.Split(':', 2)[1],
            title.VoteAverage > 0 ? Math.Round(title.VoteAverage, 1) : null,
            Links(title.Genres),
            Links(isMovie ? title.ProductionCompanies : title.Networks),
            (authors ?? []).Select(a => a.Name).OfType<string>().Distinct().ToList(),
            (title.Credits?.Cast ?? []).Where(c => !string.IsNullOrEmpty(c.Name)).Take(MaxCast)
                .Select(c => new JellyfishDiscoverPerson(c.Name!, Text(c.Character), _tmdb.Image("w185", c.ProfilePath))).ToList(),
            streaming,
            ((string.IsNullOrEmpty(streaming) ? null : title.Watch?.Results?.GetValueOrDefault(streaming))?.Flatrate ?? []).Where(p => !string.IsNullOrEmpty(p.ProviderName))
                .Select(p => new JellyfishDiscoverCompany(p.ProviderId, p.ProviderName!, _tmdb.Image("w92", p.LogoPath))).ToList());
    }

    private string Country => _configuration.Configuration.MetadataCountryCode;

    /// <summary>The lists, as Seerr asks for them. The kind is null when movies and series come together.</summary>
    private (string Path, string? Kind) Address(string list, int? id, string? query, string language, JellyfishDiscoverFilter filter, string? data)
    {
        var movies = All(true, filter);
        var series = All(false, filter);
        var today = DateTime.UtcNow;
        static string Streaming(string data) => $"&watch_region={data[..2]}&with_watch_providers={Uri.EscapeDataString(data[3..])}";
        string From(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (path, kind, needsId) = list switch
        {
            "trending" => ("/trending/all/day?", null, false),
            "movies" => (movies, RequestService.Movie, false),
            "movies-upcoming" => ($"{movies}&primary_release_date.gte={From(today)}&primary_release_date.lte={From(today.AddMonths(18))}", RequestService.Movie, false),
            "movies-genre" => ($"{movies}&with_genres={id}", RequestService.Movie, true),
            "movies-studio" => ($"{movies}&with_companies={id}", RequestService.Movie, true),
            "movies-recommended" => ($"/movie/{id}/recommendations?", RequestService.Movie, true),
            "movies-similar" => ($"/movie/{id}/similar?", RequestService.Movie, true),
            "series" => (series, RequestService.SeriesType, false),
            "series-upcoming" => ($"{series}&first_air_date.gte={From(today)}&first_air_date.lte={From(today.AddMonths(18))}", RequestService.SeriesType, false),
            "series-genre" => ($"{series}&with_genres={id}", RequestService.SeriesType, true),
            "series-network" => ($"{series}&with_networks={id}", RequestService.SeriesType, true),
            "series-recommended" => ($"/tv/{id}/recommendations?", RequestService.SeriesType, true),
            "series-similar" => ($"/tv/{id}/similar?", RequestService.SeriesType, true),
            DiscoverRows.MovieKeyword when data is not null => ($"{movies}&with_keywords={data}", RequestService.Movie, false),
            DiscoverRows.SeriesKeyword when data is not null => ($"{series}&with_keywords={data}", RequestService.SeriesType, false),
            DiscoverRows.MovieStreaming when data is not null => (movies + Streaming(data), RequestService.Movie, false),
            DiscoverRows.SeriesStreaming when data is not null => (series + Streaming(data), RequestService.SeriesType, false),
            "search" when !string.IsNullOrWhiteSpace(query) => ($"/search/multi?include_adult=false&query={Uri.EscapeDataString(query.Trim())}", (string?)null, false),
            _ => throw new JellyfishEngineException(JellyfishError.InvalidRequest, "Unknown list")
        };
        return needsId && id is not > 0
            ? throw new JellyfishEngineException(JellyfishError.InvalidRequest, "This list needs an id")
            : ($"{path}&language={language}", kind);
    }

    /// <summary>Everything there is, within the region and the language of the settings: as in Seerr.</summary>
    private string All(bool isMovie, JellyfishDiscoverFilter filter)
    {
        var settings = _preferences.Discover;
        return $"/discover/{(isMovie ? "movie" : "tv")}{filter.ToQuery(isMovie, settings, settings.StreamingRegion ?? Country)}";
    }

    private static string? KindOf(TmdbTitle title) => title.MediaType switch
    {
        "movie" => RequestService.Movie,
        "tv" => RequestService.SeriesType,
        _ => null
    };

    private static CultureInfo Culture(string language)
    {
        try
        {
            return CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private static JellyfishRequestException ModuleOff() => new(StatusCodes.Status503ServiceUnavailable, "The module is off");

    private bool IsOn(string type) => type == RequestService.Movie ? HasMovies : HasSeries;

    private void Check(string type)
    {
        if (!IsOn(type))
        {
            throw ModuleOff();
        }
    }

    /// <summary>Whether nothing is hidden to this user: then the rating of each title does not matter.</summary>
    private bool IsFree(User? user, string type) => _library.IsAllowed(user, type == RequestService.Movie, null, []);

    private Task<TmdbFacts?> FactsAsync(string type, int tmdbId, CancellationToken cancellationToken)
        => _tmdb.GetAsync<TmdbFacts>(
            type == RequestService.Movie ? $"/movie/{tmdbId}?append_to_response=release_dates,keywords" : $"/tv/{tmdbId}?append_to_response=external_ids,content_ratings,keywords",
            KeepFacts,
            cancellationToken);

    /// <summary>Null when they are not known now: who has limits will not see the title.</summary>
    private async Task<TmdbFacts?> TryFactsAsync(string type, int tmdbId, CancellationToken cancellationToken)
    {
        try
        {
            return await FactsAsync(type, tmdbId, cancellationToken).ConfigureAwait(false);
        }
        catch (JellyfishEngineException)
        {
            return null;
        }
    }

    private IEnumerable<DiscoverRow> Rows(bool onlyEnabled) => _preferences.Rows.Where(r => r.Enabled || !onlyEnabled);

    /// <summary>The last movies and series that came into the library, as this user sees it, with their state.</summary>
    private async Task<IReadOnlyList<JellyfishCatalogTitle>> RecentAsync(User? user, CancellationToken cancellationToken)
    {
        var titles = _library.Recent(user, PageSize, HasMovies, HasSeries);
        if (_engines.Series.Running is not { } engine)
        {
            return titles;
        }

        // Of a series some episodes may be missing: the engine knows it for those it follows.
        var followed = engine.GetSeries().Select(s => s.TvdbId).ToHashSet();
        return await Task.WhenAll(titles.Select(async title =>
        {
            if (title.TvdbId is not { } id || !followed.Contains(id) || await TryStateAsync(t => engine.GetTitleAsync(id, null, t), cancellationToken).ConfigureAwait(false) is not { } own)
            {
                return title;
            }

            var state = _library.Series([own], user, false).Find(s => s.ItemId is not null);
            return state is null ? title : title with { State = state.State, Progress = state.Progress, Problem = state.Problem };
        })).ConfigureAwait(false);
    }

    /// <summary>The list of this user, without what has been forbidden to them since.</summary>
    private async Task<JellyfishDiscoverPage> WatchlistAsync(int page, string? language, User? user, CancellationToken cancellationToken)
    {
        var all = user is null ? [] : _preferences.Store.Watchlist(user.Id).Where(w => IsOn(w.Type)).ToList();
        var items = new List<JellyfishCatalogTitle>();
        var shown = page - 1;
        for (; shown * PageSize < all.Count && items.Count < EnoughItems; shown++)
        {
            foreach (var titles in await Task.WhenAll(all.Skip(shown * PageSize).Take(PageSize).Select(Read)).ConfigureAwait(false))
            {
                items.AddRange(titles);
            }
        }

        return new JellyfishDiscoverPage(_requests.Mark(items, user).ToList(), shown * PageSize < all.Count ? shown + 1 : null);

        async Task<IReadOnlyList<JellyfishCatalogTitle>> Read(WatchedTitle watched)
        {
            TmdbTitle? title = null;
            try
            {
                title = await _artwork.TitleAsync(watched.Type, watched.TitleId, _library.Language(language), cancellationToken).ConfigureAwait(false);
            }
            catch (JellyfishEngineException)
            {
                // Shown with what is known of it.
            }

            title ??= new TmdbTitle(watched.TmdbId ?? (watched.Type == RequestService.Movie ? watched.TitleId : 0)) { Title = watched.Name, ReleaseDate = watched.Year > 0 ? watched.Year.ToString("0000", CultureInfo.InvariantCulture) : null };
            return await JoinAsync(watched.Type, watched.TitleId, title, user, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<IReadOnlyList<JellyfishCatalogTitle>> JoinAsync(string type, int titleId, TmdbTitle title, User? user, CancellationToken cancellationToken)
        => type == RequestService.Movie
            ? JoinMoviesAsync([title], user, cancellationToken)
            : JoinSeriesAsync([title], new Dictionary<int, int> { [title.Id] = titleId }, user, cancellationToken);

    /// <summary>The titles this user may know about, with their state, in the same order.</summary>
    private async Task<IReadOnlyList<JellyfishCatalogTitle>> JoinAsync(IReadOnlyList<(string Kind, TmdbTitle Title)> titles, User? user, CancellationToken cancellationToken)
    {
        var movies = titles.Where(t => t.Kind == RequestService.Movie).Select(t => t.Title).ToList();
        var series = titles.Where(t => t.Kind == RequestService.SeriesType).Select(t => t.Title).ToList();
        var ids = (await Task.WhenAll(series.Select(async s => (s.Id, Tvdb: (await TryFactsAsync(RequestService.SeriesType, s.Id, cancellationToken).ConfigureAwait(false))?.ExternalIds?.TvdbId))).ConfigureAwait(false))
            .Where(s => s.Tvdb is > 0)
            .DistinctBy(s => s.Id)
            .ToDictionary(s => s.Id, s => s.Tvdb!.Value);
        var known = (await JoinMoviesAsync(movies, user, cancellationToken).ConfigureAwait(false))
            .Concat(await JoinSeriesAsync(series, ids, user, cancellationToken).ConfigureAwait(false))
            .DistinctBy(t => (t.Type, t.TmdbId ?? t.TvdbId))
            .ToDictionary(t => (t.Type, t.TmdbId ?? t.TvdbId ?? 0));
        return titles
            .Select(t => known.GetValueOrDefault((t.Kind, t.Kind == RequestService.Movie ? t.Title.Id : ids.GetValueOrDefault(t.Title.Id))))
            .OfType<JellyfishCatalogTitle>()
            .ToList();
    }

    private async Task<IReadOnlyList<JellyfishCatalogTitle>> JoinMoviesAsync(IReadOnlyList<TmdbTitle> titles, User? user, CancellationToken cancellationToken)
    {
        if (titles.Count == 0 || _engines.Movies.Running is not { } engine)
        {
            return [];
        }

        var isFree = IsFree(user, RequestService.Movie);
        var followed = engine.GetMovies().Select(m => m.TmdbId).ToHashSet();
        var details = await Task.WhenAll(titles.Select(async title =>
        {
            var facts = isFree ? null : await TryFactsAsync(RequestService.Movie, title.Id, cancellationToken).ConfigureAwait(false);

            // The engine knows by itself what it follows, without asking anybody.
            var own = followed.Contains(title.Id) ? await TryStateAsync(t => engine.GetTitleAsync(title.Id, null, t), cancellationToken).ConfigureAwait(false) : null;
            return (own ?? new JellyfishMovieDetails(title.Id, string.Empty, 0, null, null, JellyfishTitleState.Missing)) with
            {
                Title = title.ShownTitle,
                Year = title.Year,
                Overview = title.Overview,
                PosterUrl = _tmdb.Image(TmdbArtwork.PosterSize, title.PosterPath),
                Rating = facts?.Rating(Country) ?? own?.Rating,
                Tags = facts?.Tags ?? own?.Tags
            };
        })).ConfigureAwait(false);
        return _library.Movies(details, user);
    }

    /// <param name="ids">The TVDB id of each one.</param>
    private async Task<IReadOnlyList<JellyfishCatalogTitle>> JoinSeriesAsync(IReadOnlyList<TmdbTitle> titles, IReadOnlyDictionary<int, int> ids, User? user, CancellationToken cancellationToken)
    {
        if (titles.Count == 0 || _engines.Series.Running is not { } engine)
        {
            return [];
        }

        var isFree = IsFree(user, RequestService.SeriesType);
        var followed = engine.GetSeries().Select(s => s.TvdbId).ToHashSet();
        async Task<JellyfishSeriesDetails> Describe(TmdbTitle title, bool isKnown)
        {
            var tvdbId = ids[title.Id];
            var facts = isFree ? null : await TryFactsAsync(RequestService.SeriesType, title.Id, cancellationToken).ConfigureAwait(false);
            var own = isKnown ? await TryStateAsync(t => engine.GetTitleAsync(tvdbId, null, t), cancellationToken).ConfigureAwait(false) : null;
            return (own ?? new JellyfishSeriesDetails(tvdbId, string.Empty, 0, null, null, null, null, [])) with
            {
                Title = title.ShownTitle,
                Year = title.Year,
                Overview = title.Overview,
                PosterUrl = _tmdb.Image(TmdbArtwork.PosterSize, title.PosterPath),
                Rating = facts?.Rating(Country) ?? own?.Rating
            };
        }

        var shown = titles.Where(t => ids.ContainsKey(t.Id)).ToList();
        var details = await Task.WhenAll(shown.Select(t => Describe(t, followed.Contains(ids[t.Id])))).ConfigureAwait(false);
        var result = _library.Series(details, user, false);

        // In the library, but not followed: only the list of its episodes tells whether some are missing.
        var unsure = result.Where(t => t.ItemId is not null && !followed.Contains(t.TvdbId!.Value)).Select(t => t.TvdbId!.Value).ToHashSet();
        if (unsure.Count == 0)
        {
            return result;
        }

        var read = await Task.WhenAll(shown.Where(t => unsure.Contains(ids[t.Id])).Select(t => Describe(t, true))).ConfigureAwait(false);
        var better = _library.Series(read.Where(r => r.Episodes.Count > 0).ToList(), user, false).ToLookup(t => t.TvdbId);
        return result.ConvertAll(t => better[t.TvdbId].FirstOrDefault() ?? (unsure.Contains(t.TvdbId!.Value) ? t with { State = CatalogLibrary.Partial } : t));
    }

    private async Task<T?> TryStateAsync<T>(Func<CancellationToken, Task<T?>> read, CancellationToken cancellationToken)
        where T : class
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(StateTimeout);
        try
        {
            return await read(limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is JellyfishEngineException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning("State of a title not known: {Type}", e.GetType().Name);
            return null;
        }
    }
}
