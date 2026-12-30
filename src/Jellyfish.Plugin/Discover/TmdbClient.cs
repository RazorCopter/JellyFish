using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfish.Contracts;
using MediaBrowser.Common.Net;
using MediaBrowser.Common.Plugins;
using Microsoft.Extensions.Logging;

namespace Jellyfish.Plugin;

/// <summary>
/// Reads TMDB for the Discover page (docs/decisioni/0008), always from the server: the key never reaches the browser,
/// a log or an error. Every answer is kept in memory, and an old one is better than none when TMDB does not answer.
/// </summary>
public sealed class TmdbClient
{
    private const int MaxEntries = 5000;
    private const int MaxAttempts = 3;
    private static readonly Guid TmdbPlugin = new("b8715ed1-6c47-4528-9ad3-f72deb539cd4");
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    // Without a network, each page must not wait for each of its titles.
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(20);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly IHttpClientFactory _http;
    private readonly IPluginManager _plugins;
    private readonly ILogger<TmdbClient> _logger;
    private readonly string _api = "https://api.themoviedb.org/3";
    private readonly string _images = "https://image.tmdb.org/t/p";
    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.Ordinal);
    private readonly Lock _starting = new();

    // TMDB accepts about 40 requests per second.
    private readonly SemaphoreSlim _slots = new(8);
    private long _pausedUntil;

    public TmdbClient(IHttpClientFactory http, IPluginManager plugins, ILogger<TmdbClient> logger)
    {
        _http = http;
        _plugins = plugins;
        _logger = logger;

        // For the tests only, as TestAddress in the engines: nothing but http on 127.0.0.1 is accepted.
        if (Environment.GetEnvironmentVariable("JELLYFISH_TMDB_URL") is { Length: > 0 } test)
        {
            if (Uri.TryCreate(test, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp && uri.Host == "127.0.0.1")
            {
                _api = $"http://127.0.0.1:{uri.Port}/3";
                _images = $"http://127.0.0.1:{uri.Port}/t/p";
                _logger.LogWarning("Test TMDB service in use on 127.0.0.1:{Port}", uri.Port);
            }
            else
            {
                _logger.LogWarning("JELLYFISH_TMDB_URL ignored: only http://127.0.0.1 is accepted");
            }
        }
    }

    /// <summary>The address of an image, for the browser. Null without an image.</summary>
    public string? Image(string size, string? path) => string.IsNullOrEmpty(path) ? null : $"{_images}/{size}{path}";

    /// <summary>Null when TMDB does not know what is asked.</summary>
    /// <param name="path">With its query, without the key.</param>
    /// <param name="keep">How long the answer is good.</param>
    public async Task<T?> GetAsync<T>(string path, TimeSpan keep, CancellationToken cancellationToken)
        where T : class
    {
        var key = typeof(T).Name + path;
        Entry entry;
        lock (_starting)
        {
            var old = _cache.GetValueOrDefault(key);
            if (old is not null && (!old.Value.IsCompleted || (old.Value.IsCompletedSuccessfully && old.ExpiresUtc > DateTime.UtcNow)))
            {
                entry = old;
            }
            else
            {
                Trim();

                // Shared by who asks meanwhile: it does not stop when one of them leaves.
                entry = new Entry { ExpiresUtc = DateTime.UtcNow + keep };
                var (own, before) = (entry, old?.Value);
                entry.Value = Task.Run(() => RenewAsync<T>(own, path, before));
                _cache[key] = entry;
            }
        }

        return (T?)await entry.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<object?> RenewAsync<T>(Entry entry, string path, Task<object?>? before)
    {
        try
        {
            return await ReadAsync<T>(path).ConfigureAwait(false);
        }
        catch (JellyfishEngineException) when (before is { IsCompletedSuccessfully: true })
        {
            entry.ExpiresUtc = DateTime.UtcNow + Pause;
            return await before.ConfigureAwait(false);
        }
    }

    private async Task<object?> ReadAsync<T>(string path)
    {
        if (Interlocked.Read(ref _pausedUntil) > Environment.TickCount64)
        {
            throw NoAnswer();
        }

        await _slots.WaitAsync().ConfigureAwait(false);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                if (Interlocked.Read(ref _pausedUntil) > Environment.TickCount64)
                {
                    throw NoAnswer();
                }

                using var limit = new CancellationTokenSource(RequestTimeout);
                using var client = _http.CreateClient(NamedClient.Default);
                using var response = await client.GetAsync($"{_api}{path}{(path.Contains('?', StringComparison.Ordinal) ? '&' : '?')}api_key={Key()}", limit.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < MaxAttempts)
                {
                    var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(attempt);
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(wait.TotalSeconds, 0.5, 5))).ConfigureAwait(false);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("TMDB answered {Status} to {Path}", (int)response.StatusCode, path.Split('?')[0]);
                    throw NoAnswer();
                }

                using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
                return await JsonSerializer.DeserializeAsync<T>(body, Json, limit.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            Interlocked.Exchange(ref _pausedUntil, Environment.TickCount64 + (long)Pause.TotalMilliseconds);

            // Only the type: the message could hold the address, and the address holds the key.
            _logger.LogWarning("TMDB cannot be reached: {Type}", e.GetType().Name);
            throw NoAnswer();
        }
        catch (JsonException)
        {
            _logger.LogWarning("TMDB gave an answer that cannot be read to {Path}", path.Split('?')[0]);
            throw NoAnswer();
        }
        finally
        {
            _slots.Release();
        }
    }

    private static JellyfishEngineException NoAnswer() => new(JellyfishError.ExternalService, "TMDB does not answer");

    /// <summary>The key set in Jellyfin's TMDb plugin, else the one Jellyfin itself uses: never written here.</summary>
    private string Key()
    {
        var plugin = _plugins.GetPlugin(TmdbPlugin)?.Instance;
        var configuration = (plugin as IHasPluginConfiguration)?.Configuration;
        if (configuration?.GetType().GetProperty("TmdbApiKey")?.GetValue(configuration) is string { Length: > 0 } own)
        {
            return Uri.EscapeDataString(own);
        }

        var providers = plugin?.GetType().Assembly
            ?? AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "MediaBrowser.Providers");
        return providers?.GetType("MediaBrowser.Providers.Plugins.Tmdb.TmdbUtils")?.GetField("ApiKey", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string
            ?? throw new JellyfishEngineException(JellyfishError.ExternalService, "No TMDB key: set one in the TMDb plugin");
    }

    private void Trim()
    {
        if (_cache.Count < MaxEntries)
        {
            return;
        }

        foreach (var old in _cache.Where(e => e.Value.Value.IsCompleted).OrderBy(e => e.Value.ExpiresUtc).Take(MaxEntries / 5).ToList())
        {
            _cache.TryRemove(old);
        }
    }

    private sealed class Entry
    {
        public Task<object?> Value { get; set; } = Task.FromResult<object?>(null);

        public DateTime ExpiresUtc { get; set; }
    }
}

// What is read of TMDB's answers. Movies have a title and a release date, series a name and a first air date.

internal sealed record TmdbPage(IReadOnlyList<TmdbTitle>? Results, int TotalPages);

internal record TmdbTitle(int Id)
{
    public string? MediaType { get; init; }

    public bool Adult { get; init; }

    public string? Title { get; init; }

    public string? Name { get; init; }

    public string? ReleaseDate { get; init; }

    public string? FirstAirDate { get; init; }

    public string? Overview { get; init; }

    public string? PosterPath { get; init; }

    public string? BackdropPath { get; init; }

    [JsonIgnore]
    public string ShownTitle => Title ?? Name ?? string.Empty;

    [JsonIgnore]
    public string? Date => string.IsNullOrEmpty(ReleaseDate) ? FirstAirDate : ReleaseDate;

    [JsonIgnore]
    public int Year => Date is { Length: >= 4 } date && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year) ? year : 0;
}

/// <summary>What does not depend on the language: the TVDB id, the ratings and the keywords.</summary>
internal sealed record TmdbFacts(int Id, TmdbExternalIds? ExternalIds, TmdbReleases? ReleaseDates, TmdbRatings? ContentRatings, TmdbKeywords? Keywords)
{
    [JsonIgnore]
    public IReadOnlyList<string> Tags => (Keywords?.Keywords ?? Keywords?.Results ?? []).Where(k => k.Name is not null).Select(k => k.Name!).ToList();

    public string? RatingIn(string? country)
        => ReleaseDates?.Results?.FirstOrDefault(r => r.Country == country)?.ReleaseDates?.Select(r => r.Certification).FirstOrDefault(c => !string.IsNullOrWhiteSpace(c))
            ?? ContentRatings?.Results?.FirstOrDefault(r => r.Country == country && !string.IsNullOrWhiteSpace(r.Rating))?.Rating;

    /// <summary>When a movie came out there: in the cinemas if it did, else as soon as it could be watched.</summary>
    public string? DateIn(string? country)
    {
        var releases = (ReleaseDates?.Results?.FirstOrDefault(r => r.Country == country)?.ReleaseDates ?? []).Where(r => r.ReleaseDate is { Length: >= 10 }).OrderBy(r => r.ReleaseDate, StringComparer.Ordinal).ToList();
        return (releases.Find(r => r.Type is 2 or 3) ?? releases.Find(r => r.Type != 1))?.ReleaseDate?[..10];
    }

    /// <summary>With its country, as the engines give it. The American one first, because it is the one they use.</summary>
    public string? Rating(string? country)
    {
        foreach (var wanted in new[] { "US", country })
        {
            if (RatingIn(wanted) is { } own)
            {
                return $"{wanted}:{own}";
            }
        }

        return null;
    }
}

internal sealed record TmdbExternalIds(int? TvdbId);

internal sealed record TmdbReleases(IReadOnlyList<TmdbCountryReleases>? Results);

internal sealed record TmdbCountryReleases([property: JsonPropertyName("iso_3166_1")] string? Country, IReadOnlyList<TmdbRelease>? ReleaseDates);

/// <param name="Type">1 premiere, 2 limited, 3 theatrical, 4 digital, 5 physical, 6 television.</param>
internal sealed record TmdbRelease(string? Certification, string? ReleaseDate, int Type);

internal sealed record TmdbRatings(IReadOnlyList<TmdbCountryRating>? Results);

internal sealed record TmdbCountryRating([property: JsonPropertyName("iso_3166_1")] string? Country, string? Rating);

internal sealed record TmdbKeywords(IReadOnlyList<TmdbNamed>? Keywords, IReadOnlyList<TmdbNamed>? Results);

internal sealed record TmdbNamed(int Id, string? Name);

internal sealed record TmdbGenres(IReadOnlyList<TmdbNamed>? Genres);

internal sealed record TmdbFound(IReadOnlyList<TmdbTitle>? TvResults);

internal sealed record TmdbDetails(int Id) : TmdbTitle(Id)
{
    public string? Tagline { get; init; }

    public string? Status { get; init; }

    public int? Runtime { get; init; }

    public IReadOnlyList<int>? EpisodeRunTime { get; init; }

    public double VoteAverage { get; init; }

    public IReadOnlyList<TmdbNamed>? Genres { get; init; }

    public IReadOnlyList<TmdbNamed>? ProductionCompanies { get; init; }

    public IReadOnlyList<TmdbNamed>? Networks { get; init; }

    public IReadOnlyList<TmdbPerson>? CreatedBy { get; init; }

    public TmdbCredits? Credits { get; init; }

    [JsonPropertyName("watch/providers")]
    public TmdbWatch? Watch { get; init; }
}

/// <param name="Results">By country.</param>
internal sealed record TmdbWatch(IReadOnlyDictionary<string, TmdbWatchCountry>? Results);

/// <param name="Flatrate">With a subscription.</param>
internal sealed record TmdbWatchCountry(IReadOnlyList<TmdbProvider>? Flatrate);

internal sealed record TmdbProvider(int ProviderId, string? ProviderName, string? LogoPath);

internal sealed record TmdbProviders(IReadOnlyList<TmdbProvider>? Results);

internal sealed record TmdbNamedPage(IReadOnlyList<TmdbCompany>? Results);

internal sealed record TmdbCompany(int Id, string? Name, string? LogoPath);

internal sealed record TmdbCredits(IReadOnlyList<TmdbPerson>? Cast, IReadOnlyList<TmdbPerson>? Crew);

internal sealed record TmdbPerson(int Id, string? Name, string? Character, string? Job, string? ProfilePath);
