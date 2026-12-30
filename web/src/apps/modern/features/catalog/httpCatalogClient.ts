import { ServerConnections } from 'lib/jellyfin-apiclient';
import globalize from 'lib/globalize';

import type { CatalogClient } from './catalogClient';
import { explainEngineMessage } from './engineMessages';
import { offCatalogClient } from './offCatalogClient';
import type {
    CatalogCapabilities, CatalogRelease, CatalogRequest, CatalogTitle, DiscoverCompany, DiscoverFilter, DiscoverGenre, DownloadProblem, EpisodeScope, RequestPolicy, RequestQuota, RequestStatus, SourceField, SourceProblem, SourceRef, SourceSettings, SourceTemplate, TitleDetails, TitleRef, TitleState, TitleType
} from './types';

/** Client vero: rotte degli ADR 0003, 0004, 0005, 0008 e 0010 del plugin, piu' quelle gia' presenti del tracker. */

const BASE = '/Jellyfish/Catalog';
const REQUESTS = '/Jellyfish/Requests';
const DISCOVER = '/Jellyfish/Discover';
const WATCHLIST = '/Jellyfish/Watchlist';
const TRACKER = '/Jellyfish/Tracker';
const DEFAULT_TIMEOUT_SECONDS = 60;

/** Come arriva dal server (PascalCase; i campi nulli possono mancare). */
interface CapabilitiesDto {
    Movies: boolean;
    Series?: boolean;
    Tracker: boolean;
    Requests?: boolean;
    CanRequest: boolean;
    CanManage: boolean;
}

interface RefDto {
    Type: TitleType;
    TmdbId?: number | null;
    TvdbId?: number | null;
}

interface ProblemDto {
    Problem?: DownloadProblem | null;
}

interface EpisodeDto extends ProblemDto {
    Number: number;
    Title: string;
    AirDateUtc?: string | null;
    State: TitleState;
    Progress?: number | null;
    ItemId?: string | null;
}

interface SeasonDto extends ProblemDto {
    Number: number;
    State: TitleState;
    Progress?: number | null;
    Episodes: EpisodeDto[];
    Pending?: boolean | null;
}

interface TitleDto extends RefDto, ProblemDto {
    Title: string;
    Year: number;
    Overview?: string | null;
    PosterUrl?: string | null;
    State: TitleState;
    Progress?: number | null;
    ItemId?: string | null;
    Seasons?: SeasonDto[] | null;
    Pending?: boolean | null;
}

interface ReleaseDto {
    Id: string;
    Title: string;
    Quality: string;
    Size: number;
    Approved: boolean;
    Rejections?: string[] | null;
}

interface DownloadDto extends RefDto, ProblemDto {
    Id: number;
    Title: string;
    Season?: number | null;
    Episodes?: number[] | null;
    Quality: string;
    Progress: number;
    Details?: string[] | null;
}

interface SourceProblemDto {
    Kind: string;
    Detail?: string | null;
    When: string;
}

interface SourceDto {
    Name: string;
    Enabled: boolean;
    UseFlareSolverr: boolean;
    Complete: boolean;
    Fields: {
        Name: string;
        Label: string;
        Help?: string | null;
        Unit?: string | null;
        Type: SourceField['type'];
        Advanced: boolean;
        Value?: string | null;
        HasSecret: boolean;
        Unused: boolean;
        Options?: { Value: string, Label: string }[] | null;
    }[];
}

interface SourceTemplateDto {
    Id: string;
    Name: string;
    Language?: string | null;
    Privacy: SourceTemplate['privacy'];
    Description?: string | null;
}

interface IndexerDto {
    Id: number;
    Name: string;
    Enabled: boolean;
    SuspendedUntil?: string | null;
    UsesFlareSolverr: boolean;
    Problem?: SourceProblemDto | null;
}

interface DownloadClientDto {
    Host: string;
    Port: number;
    Username: string;
    Category?: string | null;
    RootFolder?: string | null;
    SeriesCategory?: string | null;
    SeriesRootFolder?: string | null;
    PathMappings?: { RemotePath: string, LocalPath: string }[] | null;
}

interface RequestDto extends RefDto, ProblemDto {
    Id: number;
    Title: string;
    Year: number;
    PosterUrl?: string | null;
    BackdropUrl?: string | null;
    Season?: number | null;
    Episode?: number | null;
    Status: RequestStatus;
    State?: TitleState | null;
    Progress?: number | null;
    ItemId?: string | null;
    CreatedUtc: string;
    UserName?: string | null;
}

interface QuotaDto {
    Limit: number;
    Days: number;
    Used: number;
}

interface OwnRequestsDto {
    Items: RequestDto[];
    Movies?: QuotaDto | null;
    Seasons?: QuotaDto | null;
}

interface PolicyDto {
    CanRequest: boolean;
    AutoApprove: boolean;
    MovieLimit?: number | null;
    MovieDays: number;
    SeasonLimit?: number | null;
    SeasonDays: number;
}

interface PoliciesDto {
    Default: PolicyDto;
    Users: { UserId: string, Name: string, Policy?: PolicyDto | null }[];
}

interface TileDto {
    Id: number;
    Name: string;
    ImageUrl?: string | null;
}

interface DetailsDto {
    TmdbId: number;
    Title: string;
    Year: number;
    Tagline?: string | null;
    Overview?: string | null;
    PosterUrl?: string | null;
    BackdropUrl?: string | null;
    Date?: string | null;
    Runtime?: number | null;
    Rating?: string | null;
    Score?: number | null;
    Genres: { Id: number, Name: string }[];
    Companies: { Id: number, Name: string }[];
    Authors: string[];
    Cast: { Name: string, Role?: string | null, ImageUrl?: string | null }[];
    StreamingRegion?: string | null;
    Streaming?: TileDto[] | null;
}

interface HttpFailure {
    response?: {
        status: number;
        data?: { Error?: unknown };
    };
}

export const statusOf = (error: unknown) => (error as HttpFailure | undefined)?.response?.status;

/** Frase per l'utente; il dettaglio del server si aggiunge solo dove spiega cosa correggere. */
const describeFailure = (error: unknown) => {
    const response = (error as HttpFailure | undefined)?.response;
    if (!response) return globalize.translate('JellyfishErrorUnreachable');

    const detail = typeof response.data?.Error === 'string' ? ` (${explainEngineMessage(response.data.Error)})` : '';

    switch (response.status) {
        case 400: return globalize.translate('JellyfishErrorInvalid') + detail;
        case 401:
        case 403: return globalize.translate('JellyfishErrorForbidden');
        case 404: return globalize.translate('JellyfishErrorNotFound');
        case 409: return globalize.translate('JellyfishErrorConflict');
        case 429: return globalize.translate(detail.includes('test messages') ? 'JellyfishErrorTooManyTests' : 'JellyfishErrorLimit');
        case 502: return globalize.translate('JellyfishErrorService') + detail;
        case 503: return globalize.translate('JellyfishErrorModuleOff');
        default: return globalize.translate('JellyfishOperationFailed');
    }
};

/** Errore con messaggio mostrabile. Conserva la risposta: la legge la politica dei tentativi di React Query. */
class CatalogError extends Error {
    readonly response?: { status: number };

    constructor(cause: unknown) {
        super(describeFailure(cause));
        this.name = 'CatalogError';
        const status = statusOf(cause);
        if (status) this.response = { status };
    }
}

interface RequestOptions {
    method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
    params?: Record<string, string | number | boolean>;
    body?: unknown;
}

/** Chiamata con l'indirizzo e l'autorizzazione dello stesso client API del resto dell'interfaccia. */
export const call = async <T>(path: string, { method = 'GET', params, body }: RequestOptions = {}): Promise<T> => {
    const api = ServerConnections.getApi(ServerConnections.currentApiClient()?.serverId());
    if (!api) throw new CatalogError(undefined);

    try {
        const response = await api.axiosInstance.request<T>({
            method,
            url: api.getUri(path, params),
            data: body,
            headers: { Authorization: api.authorizationHeader }
        });
        return response.data;
    } catch (error) {
        throw new CatalogError(error);
    }
};

const send = async (path: string, options: RequestOptions) => {
    await call(path, options);
};

/** Risposte che equivalgono al modulo spento (503) o a un dato che non c'e' (404): niente errore. */
const orElse = <T>(fallback: T) => (error: unknown): T => {
    const status = statusOf(error);
    if (status === 404 || status === 503) return fallback;
    throw error;
};

const titlePath = ({ type, id }: TitleRef) => (
    `${BASE}/${type === 'series' ? 'Series' : 'Titles'}/${encodeURIComponent(id)}`
);

/** Titoli e trame nella lingua dell'interfaccia; senza, il server usa quella dei suoi metadati. */
const inLanguage = () => {
    const language = globalize.getCurrentLocale();
    return language ? { language } : undefined;
};

const sourcePath = (source: SourceRef) => (source === 'flaresolverr' ? `${TRACKER}/FlareSolverr` : `${TRACKER}/Indexers/${source}`);

const toSourceProblem = (dto?: SourceProblemDto | null): SourceProblem | undefined => (
    dto ? { kind: dto.Kind, detail: dto.Detail || undefined, when: dto.When } : undefined
);

const toSourceSettings = (dto: SourceDto): SourceSettings => ({
    name: dto.Name,
    isEnabled: dto.Enabled,
    useFlareSolverr: dto.UseFlareSolverr,
    isComplete: dto.Complete,
    fields: dto.Fields.map(field => ({
        name: field.Name,
        label: field.Label,
        help: field.Help ?? undefined,
        unit: field.Unit ?? undefined,
        type: field.Type,
        isAdvanced: field.Advanced,
        value: field.Value ?? undefined,
        hasSecret: field.HasSecret,
        isUnused: field.Unused,
        options: field.Options?.map(option => ({ value: option.Value, label: option.Label }))
    }))
});

/** I film non hanno stagioni: per loro resta vuoto. */
const scopeParams = ({ season, episode }: EpisodeScope = {}) => ({
    ...(season === undefined ? {} : { season }),
    ...(episode === undefined ? {} : { episode })
});

const toRef = (dto: RefDto): TitleRef => (dto.Type === 'series' ?
    { type: 'series', id: dto.TvdbId ?? 0 } :
    { type: 'movie', id: dto.TmdbId ?? 0 });

const toProgress = (dto: ProblemDto & { State: TitleState, Progress?: number | null, ItemId?: string | null }) => ({
    state: dto.State,
    problem: dto.Problem ?? undefined,
    progress: dto.Progress ?? undefined,
    itemId: dto.ItemId ?? undefined
});

const toTitle = (dto: TitleDto): CatalogTitle => ({
    ...toRef(dto),
    ...toProgress(dto),
    title: dto.Title,
    year: dto.Year,
    overview: dto.Overview ?? undefined,
    posterUrl: dto.PosterUrl ?? undefined,
    isPending: Boolean(dto.Pending),
    seasons: dto.Seasons?.map(season => ({
        number: season.Number,
        state: season.State,
        progress: season.Progress ?? undefined,
        problem: season.Problem ?? undefined,
        isPending: Boolean(season.Pending),
        episodes: season.Episodes.map(episode => ({
            ...toProgress(episode),
            number: episode.Number,
            title: episode.Title,
            airDate: episode.AirDateUtc ?? undefined
        }))
    }))
});

const toRelease = (dto: ReleaseDto): CatalogRelease => ({
    id: dto.Id,
    title: dto.Title,
    quality: dto.Quality,
    size: dto.Size,
    approved: dto.Approved,
    rejections: dto.Rejections ?? []
});

const toRequest = (dto: RequestDto): CatalogRequest => ({
    ...toRef(dto),
    requestId: dto.Id,
    title: dto.Title,
    year: dto.Year,
    posterUrl: dto.PosterUrl ?? undefined,
    backdropUrl: dto.BackdropUrl ?? undefined,
    season: dto.Season ?? undefined,
    episode: dto.Episode ?? undefined,
    status: dto.Status,
    state: dto.State ?? undefined,
    problem: dto.Problem ?? undefined,
    progress: dto.Progress ?? undefined,
    itemId: dto.ItemId ?? undefined,
    createdAt: dto.CreatedUtc,
    userName: dto.UserName ?? undefined
});

const toQuota = (dto?: QuotaDto | null): RequestQuota | undefined => (
    dto ? { limit: dto.Limit, days: dto.Days, used: dto.Used } : undefined
);

const toPolicy = (dto: PolicyDto): RequestPolicy => ({
    canRequest: dto.CanRequest,
    autoApprove: dto.AutoApprove,
    movieLimit: dto.MovieLimit ?? undefined,
    movieDays: dto.MovieDays,
    seasonLimit: dto.SeasonLimit ?? undefined,
    seasonDays: dto.SeasonDays
});

const toTile = (dto: TileDto): DiscoverCompany => ({ id: dto.Id, name: dto.Name, imageUrl: dto.ImageUrl ?? undefined });

const toDetails = (dto: DetailsDto): TitleDetails => ({
    tmdbId: dto.TmdbId,
    title: dto.Title,
    year: dto.Year,
    tagline: dto.Tagline ?? undefined,
    overview: dto.Overview ?? undefined,
    posterUrl: dto.PosterUrl ?? undefined,
    backdropUrl: dto.BackdropUrl ?? undefined,
    date: dto.Date ?? undefined,
    runtime: dto.Runtime ?? undefined,
    rating: dto.Rating ?? undefined,
    score: dto.Score ?? undefined,
    genres: dto.Genres.map(toTile),
    companies: dto.Companies.map(toTile),
    authors: dto.Authors,
    cast: dto.Cast.map(person => ({ name: person.Name, role: person.Role ?? undefined, imageUrl: person.ImageUrl ?? undefined })),
    streamingRegion: dto.StreamingRegion || undefined,
    streaming: (dto.Streaming ?? []).map(toTile)
});

/** Di cio' che viene dalla libreria l'immagine e' quella di Jellyfin. */
const withLibraryPoster = (title: CatalogTitle): CatalogTitle => {
    const api = title.itemId && !title.posterUrl ? ServerConnections.getApi(ServerConnections.currentApiClient()?.serverId()) : undefined;
    return api ? { ...title, posterUrl: api.getUri(`/Items/${title.itemId}/Images/Primary`, { fillWidth: 300, fillHeight: 450, quality: 90 }) } : title;
};

/** I nomi nell'indirizzo della pagina e quelli della rotta cambiano solo nell'iniziale. */
const filterParams = (filter: DiscoverFilter = {}) => Object.fromEntries(
    Object.entries(filter).filter(([ , value ]) => value).map(([ name, value ]) => [ name[0].toUpperCase() + name.slice(1), value ])
);

const typePath = (type: TitleType) => (type === 'series' ? 'series' : 'movie');

const getCapabilities = async (isAdmin: boolean): Promise<CatalogCapabilities> => {
    try {
        const dto = await call<CapabilitiesDto>(`${BASE}/Capabilities`);
        return {
            movies: Boolean(dto?.Movies),
            series: Boolean(dto?.Series),
            tracker: Boolean(dto?.Tracker),
            requests: Boolean(dto?.Requests),
            canRequest: Boolean(dto?.CanRequest),
            // Le rotte riservate si usano solo da amministratore, qualunque cosa risponda il server
            canManage: isAdmin && Boolean(dto?.CanManage)
        };
    } catch (error) {
        // Plugin assente o non raggiungibile: l'interfaccia resta quella senza modulo
        console.debug('[Catalog] modulo non disponibile', error);
        return offCatalogClient.getCapabilities(isAdmin);
    }
};

export const httpCatalogClient: CatalogClient = {
    isDemo: false,
    getCapabilities,
    search: query => call<TitleDto[]>(`${BASE}/Search`, { params: { query, ...inLanguage() } })
        .then(titles => titles.map(toTitle))
        .catch(orElse<CatalogTitle[]>([])),
    getTitle: title => call<TitleDto>(titlePath(title), { params: inLanguage() })
        .then(toTitle)
        .catch(orElse(null)),
    request: (title, scope) => send(`${titlePath(title)}/Request`, { method: 'POST', params: { ...scopeParams(scope), ...inLanguage() } }),
    getReleases: (title, scope) => call<ReleaseDto[]>(`${titlePath(title)}/Releases`, { params: scopeParams(scope) })
        .then(releases => releases.map(toRelease)),
    download: (title, releaseId) => send(
        `${titlePath(title)}/Releases/${encodeURIComponent(releaseId)}`,
        { method: 'POST' }
    ),
    getDownloads: () => call<DownloadDto[]>(`${BASE}/Downloads`, { params: inLanguage() })
        .then(downloads => downloads.map(d => ({
            ...toRef(d),
            downloadId: d.Id,
            title: d.Title,
            season: d.Season ?? undefined,
            episodes: d.Episodes ?? undefined,
            quality: d.Quality,
            progress: d.Progress,
            problem: d.Problem ?? undefined,
            details: d.Details ?? []
        })))
        .catch(orElse([])),
    removeDownload: (type, downloadId, isRetry) => send(
        `${BASE}/Downloads/${type}/${downloadId}${isRetry ? '/Retry' : ''}`,
        { method: isRetry ? 'POST' : 'DELETE' }
    ),
    // Il modulo spento qui e' un errore: un elenco vuoto direbbe che non c'e' nessuna fonte
    getIndexers: () => call<IndexerDto[]>(`${TRACKER}/Indexers`)
        .then(indexers => indexers.map(i => ({
            id: i.Id,
            name: i.Name,
            isEnabled: i.Enabled,
            suspendedUntil: i.SuspendedUntil ?? undefined,
            usesFlareSolverr: i.UsesFlareSolverr,
            problem: toSourceProblem(i.Problem)
        }))),
    getIndexerCatalog: () => call<SourceTemplateDto[]>(`${TRACKER}/Catalog`)
        .then(items => items.map(item => ({
            id: item.Id,
            name: item.Name,
            language: item.Language ?? undefined,
            privacy: item.Privacy,
            description: item.Description ?? undefined
        }))),
    getIndexerTemplate: templateId => call<SourceDto>(`${TRACKER}/Catalog/${encodeURIComponent(templateId)}`, { params: inLanguage() })
        .then(toSourceSettings),
    addIndexer: (templateId, changes) => call<{ Id: number }>(`${TRACKER}/Catalog/${encodeURIComponent(templateId)}`, {
        method: 'POST',
        params: inLanguage(),
        body: { Name: changes.name, Enabled: changes.isEnabled, UseFlareSolverr: changes.useFlareSolverr, Values: changes.values }
    }).then(result => result.Id),
    saveIndexer: indexer => send(`${TRACKER}/Indexers`, {
        method: 'POST',
        params: { useFlareSolverr: indexer.useFlareSolverr },
        body: { Name: indexer.name, Url: indexer.url, ApiKey: indexer.apiKey }
    }),
    saveFlareSolverr: (url, timeoutSeconds) => send(`${TRACKER}/FlareSolverr`, {
        method: 'POST',
        body: { Url: url, TimeoutSeconds: timeoutSeconds || DEFAULT_TIMEOUT_SECONDS }
    }),
    // 204: FlareSolverr non configurato, il corpo e' vuoto
    getSource: source => call<SourceDto | ''>(sourcePath(source), { params: inLanguage() }).then(dto => (dto ? toSourceSettings(dto) : null)),
    updateSource: (source, changes) => send(sourcePath(source), {
        method: 'PUT',
        params: inLanguage(),
        body: { Name: changes.name, Enabled: changes.isEnabled, UseFlareSolverr: changes.useFlareSolverr, Values: changes.values }
    }),
    deleteSource: source => send(sourcePath(source), { method: 'DELETE' }),
    testSource: source => call<{ Ok: boolean, Problem?: SourceProblemDto | null }>(`${sourcePath(source)}/Test`, { method: 'POST' })
        .then(({ Problem }) => toSourceProblem(Problem) ?? null),
    resumeIndexer: id => send(`${sourcePath(id)}/Suspension`, { method: 'DELETE' }),
    getDownloadClient: () => call<DownloadClientDto | ''>(`${BASE}/DownloadClient`)
        // 204: non ancora configurato, il corpo e' vuoto
        .then(dto => (dto ? {
            host: dto.Host,
            port: dto.Port,
            username: dto.Username,
            category: dto.Category ?? undefined,
            rootFolder: dto.RootFolder ?? undefined,
            seriesCategory: dto.SeriesCategory ?? undefined,
            seriesRootFolder: dto.SeriesRootFolder ?? undefined,
            pathMappings: (dto.PathMappings ?? []).map(m => ({ remotePath: m.RemotePath, localPath: m.LocalPath }))
        } : null))
        .catch(orElse(null)),
    saveDownloadClient: client => send(`${BASE}/DownloadClient`, {
        method: 'PUT',
        // Password vuota = il server tiene quella salvata
        body: {
            Host: client.host,
            Port: client.port,
            Username: client.username,
            Password: client.password,
            Category: client.category,
            RootFolder: client.rootFolder,
            SeriesCategory: client.seriesCategory,
            SeriesRootFolder: client.seriesRootFolder,
            PathMappings: client.pathMappings.map(m => ({ RemotePath: m.remotePath, LocalPath: m.localPath }))
        }
    }),
    getOwnRequests: () => call<OwnRequestsDto>(`${REQUESTS}/Mine`, { params: inLanguage() })
        .then(dto => ({ items: dto.Items.map(toRequest), movies: toQuota(dto.Movies), seasons: toQuota(dto.Seasons) }))
        .catch(orElse({ items: [] })),
    getRequests: isPending => call<RequestDto[]>(REQUESTS, { params: { pending: isPending, ...inLanguage() } })
        .then(requests => requests.map(toRequest))
        .catch(orElse<CatalogRequest[]>([])),
    approveRequest: requestId => send(`${REQUESTS}/${requestId}/Approve`, { method: 'POST' }),
    declineRequest: requestId => send(`${REQUESTS}/${requestId}/Decline`, { method: 'POST' }),
    deleteRequest: requestId => send(`${REQUESTS}/${requestId}`, { method: 'DELETE' }),
    getRequestPolicies: () => call<PoliciesDto>(`${REQUESTS}/Policies`).then(dto => ({
        defaultPolicy: toPolicy(dto.Default),
        users: dto.Users.map(user => ({ id: user.UserId, name: user.Name, policy: user.Policy ? toPolicy(user.Policy) : undefined }))
    })),
    saveRequestPolicy: (userId, policy) => send(`${REQUESTS}/Policies/${userId ? encodeURIComponent(userId) : 'Default'}`, policy ? {
        method: 'PUT',
        body: {
            CanRequest: policy.canRequest,
            AutoApprove: policy.autoApprove,
            MovieLimit: policy.movieLimit,
            MovieDays: policy.movieDays,
            SeasonLimit: policy.seasonLimit,
            SeasonDays: policy.seasonDays
        }
    } : { method: 'DELETE' }),
    getDiscoverRows: () => call<{ Id?: number | null, Type: string, Title?: string | null }[]>(`${DISCOVER}/Rows`)
        .then(rows => rows.map(row => ({ id: row.Id ?? undefined, type: row.Type, title: row.Title ?? undefined })))
        .catch(orElse([])),
    getDiscoverList: ({ list, id, query, filter }, page) => call<{ Items: TitleDto[], NextPage?: number | null }>(`${DISCOVER}/Lists/${list}`, {
        params: { page, ...(id === undefined ? {} : { id }), ...(query ? { query } : {}), ...filterParams(filter), ...inLanguage() }
    })
        .then(dto => ({ items: dto.Items.map(toTitle).map(withLibraryPoster), nextPage: dto.NextPage ?? undefined })),
    getDiscoverGenres: type => call<(TileDto & { Color: string })[]>(`${DISCOVER}/Genres/${typePath(type)}`, { params: inLanguage() })
        .then(genres => genres.map((genre): DiscoverGenre => ({ ...toTile(genre), color: genre.Color }))),
    getDiscoverCompanies: type => call<TileDto[]>(`${DISCOVER}/Companies/${typePath(type)}`)
        .then(companies => companies.map(toTile)),
    getTitleDetails: ({ type, id }) => call<DetailsDto>(`${DISCOVER}/Titles/${typePath(type)}/${encodeURIComponent(id)}`, { params: inLanguage() })
        .then(toDetails)
        .catch(error => {
            // E' solo un'aggiunta alla scheda: senza TMDB non deve comparire un errore
            console.debug('[Catalog] dettagli non disponibili', error);
            return null;
        }),
    // Un errore resta un errore: un elenco vuoto direbbe che non c'e' nessun titolo
    getWatchlist: () => call<{ Type: TitleType, TitleId: number }[]>(WATCHLIST)
        .then(entries => entries.map(entry => ({ type: entry.Type, id: entry.TitleId }))),
    setWatched: ({ type, id }, isWatched) => send(`${WATCHLIST}/${typePath(type)}/${encodeURIComponent(id)}`, { method: isWatched ? 'PUT' : 'DELETE' })
};
