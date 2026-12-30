/** Modello dell'interfaccia per film e serie. Non espone i programmi d'origine. */

export interface CatalogCapabilities {
    /** Modulo Film attivo. */
    movies: boolean;
    /** Modulo Serie attivo. */
    series: boolean;
    /** Modulo Tracker attivo. */
    tracker: boolean;
    /** Modulo Richieste attivo: gli utenti chiedono, un amministratore approva. */
    requests: boolean;
    /** L'utente puo' richiedere titoli mancanti. */
    canRequest: boolean;
    /** L'utente puo' scegliere versioni e gestire l'acquisizione. */
    canManage: boolean;
}

export type TitleType = 'movie' | 'series';

/** Un titolo del catalogo: id TMDB per i film, id TVDB per le serie. */
export interface TitleRef {
    type: TitleType;
    id: number;
}

/** Parte di una serie; vuoto = tutta la serie, senza gli speciali. */
export interface EpisodeScope {
    season?: number;
    episode?: number;
}

/** 'partial' solo per serie e stagioni: una parte degli episodi manca ancora. */
export type TitleState = 'available' | 'partial' | 'downloading' | 'requested' | 'failed' | 'missing';

/**
 * Perche' un download non va avanti: errore del client, nessuno che lo condivide, non aggiungibile alla
 * libreria, oppure fallito e in attesa di un'altra versione. Senza dettagli riservati.
 */
export type DownloadProblem = 'client' | 'stalled' | 'import' | 'search';

export interface CatalogEpisode {
    number: number;
    title: string;
    airDate?: string;
    state: TitleState;
    progress?: number;
    problem?: DownloadProblem;
    itemId?: string;
}

export interface CatalogSeason {
    /** 0 = speciali. */
    number: number;
    state: TitleState;
    progress?: number;
    /** Anche solo di una parte degli episodi. */
    problem?: DownloadProblem;
    episodes: CatalogEpisode[];
    /** L'utente l'ha gia' richiesta e nessuno l'ha ancora approvata. */
    isPending?: boolean;
}

export interface CatalogTitle extends TitleRef {
    title: string;
    year: number;
    overview?: string;
    posterUrl?: string;
    state: TitleState;
    /** Id dell'elemento di Jellyfin, se il titolo e' in libreria. */
    itemId?: string;
    /** Da 0 a 100, solo con state = 'downloading'. */
    progress?: number;
    problem?: DownloadProblem;
    /** Solo nella scheda di una serie. */
    seasons?: CatalogSeason[];
    /** L'utente l'ha gia' richiesto (una serie: per intero) e nessuno l'ha ancora approvato. */
    isPending?: boolean;
}

export interface CatalogRelease {
    id: string;
    title: string;
    quality: string;
    size: number;
    approved: boolean;
    rejections: string[];
}

export interface CatalogDownload extends TitleRef {
    downloadId: number;
    title: string;
    season?: number;
    episodes?: number[];
    quality: string;
    progress: number;
    /** Assente se va avanti da solo. */
    problem?: DownloadProblem;
    /** Motivi del client e del server, anche con percorsi: solo per l'amministratore. */
    details: string[];
}

/** Perche' una fonte non funziona. */
export interface SourceProblem {
    /** Uno dei motivi in JellyfishSourceProblem.*; unknown se l'errore e' di prima di un riavvio. */
    kind: string;
    /** Con le parole del motore, senza indirizzi ne' chiavi. */
    detail?: string;
    when: string;
}

/** Una fonte configurata, oppure FlareSolverr, che e' uno solo. */
export type SourceRef = number | 'flaresolverr';

export interface SourceField {
    name: string;
    label: string;
    help?: string;
    unit?: string;
    type: 'text' | 'secret' | 'number' | 'decimal' | 'check' | 'select' | 'multi';
    isAdvanced: boolean;
    /** Sempre testo: true o false, numeri con il punto, piu' scelte separate da virgole. Mai quello di un segreto. */
    value?: string;
    hasSecret: boolean;
    /** Il motore la passa solo ad altri programmi: qui non cambia niente. */
    isUnused: boolean;
    options?: { value: string, label: string }[];
}

export interface SourceSettings {
    name: string;
    isEnabled: boolean;
    useFlareSolverr: boolean;
    /** false: il motore non ha la definizione del sito, e alcuni campi mancano. */
    isComplete: boolean;
    fields: SourceField[];
}

/** Cio' che manca non cambia; un segreto vuoto nemmeno. */
export interface SourceChanges {
    name?: string;
    isEnabled?: boolean;
    useFlareSolverr?: boolean;
    values?: Record<string, string>;
}

/** Una fonte configurata; indirizzo, chiave e impostazioni si leggono solo aprendola. */
export interface CatalogIndexer {
    id: number;
    name: string;
    isEnabled: boolean;
    /** Data ISO, solo finche' il server la lascia ferma dopo degli errori. */
    suspendedUntil?: string;
    usesFlareSolverr: boolean;
    /** L'ultimo errore, finche' non risponde di nuovo. */
    problem?: SourceProblem;
}

/** Un modello di fonte torrent del catalogo del motore (Cardigann o integrato). */
export interface SourceTemplate {
    id: string;
    name: string;
    language?: string;
    privacy: 'public' | 'semi-private' | 'private';
    description?: string;
}

export interface IndexerDraft {
    name: string;
    url: string;
    apiKey: string;
    useFlareSolverr: boolean;
}

/** Come il client di download chiama una cartella che il server vede con un altro percorso. */
export interface PathMapping {
    remotePath: string;
    localPath: string;
}

export interface DownloadClientDraft {
    host: string;
    port: number;
    username: string;
    password: string;
    /** Categoria e cartella di un modulo: senza cartella, il modulo non viene cambiato. */
    category?: string;
    rootFolder?: string;
    seriesCategory?: string;
    seriesRootFolder?: string;
    pathMappings: PathMapping[];
}

export type RequestStatus = 'pending' | 'approved' | 'declined';

/** Richiesta di un utente: un film, una serie intera o una sua parte. */
export interface CatalogRequest extends TitleRef, EpisodeScope {
    requestId: number;
    title: string;
    year: number;
    posterUrl?: string;
    backdropUrl?: string;
    status: RequestStatus;
    /** Di una richiesta approvata; assente se in questo momento non si sa. */
    state?: TitleState;
    progress?: number;
    problem?: DownloadProblem;
    itemId?: string;
    createdAt: string;
    /** Solo per l'amministratore. */
    userName?: string;
}

export interface RequestQuota {
    limit: number;
    days: number;
    used: number;
}

export interface OwnRequests {
    items: CatalogRequest[];
    /** Assenti se non c'e' un limite. */
    movies?: RequestQuota;
    seasons?: RequestQuota;
}

/** Cosa puo' richiedere un utente. Limite assente = nessun limite. */
export interface RequestPolicy {
    canRequest: boolean;
    autoApprove: boolean;
    movieLimit?: number;
    movieDays: number;
    seasonLimit?: number;
    seasonDays: number;
}

export interface RequestPolicies {
    defaultPolicy: RequestPolicy;
    /** Gli amministratori non hanno limiti e non ci sono. Senza policy vale quella predefinita. */
    users: { id: string, name: string, policy?: RequestPolicy }[];
}

/** Elenchi della pagina Scopri (ADR 0008). Quelli per genere, studio, rete e i simili vogliono un id di TMDB. */
export type DiscoverListName = 'trending' | 'search' | 'watchlist' | 'recently-added'
    // Una riga aggiunta dall'amministratore: vuole il suo numero
    | 'row'
    | 'movies' | 'movies-upcoming' | 'movies-genre' | 'movies-studio' | 'movies-recommended' | 'movies-similar'
    | 'series' | 'series-upcoming' | 'series-genre' | 'series-network' | 'series-recommended' | 'series-similar';

export interface DiscoverList {
    list: DiscoverListName;
    id?: number;
    /** Solo per la ricerca. */
    query?: string;
    /** Solo per 'movies' e 'series'. */
    filter?: DiscoverFilter;
}

/** Come scegliere e ordinare gli elenchi completi (ADR 0010). Tutto facoltativo, e scritto come nell'indirizzo della pagina. */
export type DiscoverFilter = Partial<Record<DiscoverFilterName, string>>;

/** genres con virgole (tutti), originalLanguage e services con barre (uno qualsiasi). */
export type DiscoverFilterName = 'sort' | 'genres' | 'from' | 'to' | 'minScore' | 'minVotes' | 'minRuntime' | 'maxRuntime' | 'originalLanguage' | 'services';

/** Riga della pagina Scopri, nell'ordine scelto dall'amministratore. */
export interface DiscoverRow {
    /** Solo di una riga aggiunta, che ha anche il titolo. */
    id?: number;
    type: string;
    title?: string;
}

export interface DiscoverPage {
    items: CatalogTitle[];
    /** Assente alla fine. */
    nextPage?: number;
}

export interface DiscoverGenre {
    id: number;
    name: string;
    imageUrl?: string;
    color: string;
}

/** Studio per i film, rete per le serie. */
export interface DiscoverCompany {
    id: number;
    name: string;
    imageUrl?: string;
}

/** Cio' che TMDB aggiunge alla scheda di un titolo. */
export interface TitleDetails {
    /** Anche di una serie: serve per i titoli simili. */
    tmdbId: number;
    title: string;
    year: number;
    tagline?: string;
    overview?: string;
    posterUrl?: string;
    backdropUrl?: string;
    date?: string;
    /** Minuti; di un episodio, per una serie. */
    runtime?: number;
    rating?: string;
    /** Da 0 a 10. */
    score?: number;
    genres: { id: number, name: string }[];
    companies: { id: number, name: string }[];
    /** Registi di un film, autori di una serie. */
    authors: string[];
    cast: { name: string, role?: string, imageUrl?: string }[];
    /** Paese dei servizi di streaming, e quelli con un abbonamento. */
    streamingRegion?: string;
    streaming: DiscoverCompany[];
}
