import type {
    CatalogCapabilities, CatalogDownload, CatalogIndexer, CatalogRelease, CatalogRequest, CatalogTitle, DiscoverCompany, DiscoverGenre, DiscoverList, DiscoverPage, DiscoverRow, DownloadClientDraft,
    EpisodeScope, IndexerDraft, OwnRequests, RequestPolicies, RequestPolicy, SourceChanges, SourceProblem, SourceRef, SourceSettings, SourceTemplate, TitleDetails, TitleRef, TitleType
} from './types';

/**
 * Unico confine fra l'interfaccia e il server per film e serie.
 * Il client vero (`httpCatalogClient.ts`) usa le rotte degli ADR 0003 e 0004 sotto `/Jellyfish/Catalog`,
 * quelle dell'ADR 0005 sotto `/Jellyfish/Requests` e, per fonti e anti-bot, quelle di `/Jellyfish/Tracker`. Se il plugin manca o il modulo e' spento
 * si comporta come il client spento. Il client di prova si attiva a mano (vedi `index.ts`).
 * Tranne capacita', ricerca, scheda e richieste proprie, le operazioni sono riservate agli amministratori:
 * l'interfaccia le offre solo con `canRequest` o `canManage`.
 */
export interface CatalogClient {
    /** true: i dati sono inventati e l'interfaccia lo dichiara. */
    readonly isDemo: boolean;
    getCapabilities(isAdmin: boolean): Promise<CatalogCapabilities>;
    /** Solo titoli non ancora riproducibili: quelli in libreria li trova la ricerca di Jellyfin. */
    search(query: string): Promise<CatalogTitle[]>;
    getTitle(title: TitleRef): Promise<CatalogTitle | null>;
    request(title: TitleRef, scope?: EpisodeScope): Promise<void>;
    /** Per una serie serve almeno la stagione. */
    getReleases(title: TitleRef, scope?: EpisodeScope): Promise<CatalogRelease[]>;
    download(title: TitleRef, releaseId: string): Promise<void>;
    getDownloads(): Promise<CatalogDownload[]>;
    /**
     * Solo per un download con un problema: lo cancella dal client con i suoi file e scarta quella versione.
     * Poi il server ne cerca un'altra, oppure smette di seguire il titolo.
     */
    removeDownload(type: TitleType, downloadId: number, isRetry: boolean): Promise<void>;
    getIndexers(): Promise<CatalogIndexer[]>;
    getIndexerCatalog(): Promise<SourceTemplate[]>;
    getIndexerTemplate(templateId: string): Promise<SourceSettings>;
    addIndexer(templateId: string, changes: SourceChanges): Promise<number>;
    saveIndexer(indexer: IndexerDraft): Promise<void>;
    saveFlareSolverr(url: string, timeoutSeconds: number): Promise<void>;
    /** null: FlareSolverr non e' configurato. I segreti non arrivano mai, solo se ci sono. */
    getSource(source: SourceRef): Promise<SourceSettings | null>;
    updateSource(source: SourceRef, changes: SourceChanges): Promise<void>;
    deleteSource(source: SourceRef): Promise<void>;
    /** Interroga la fonte: null se risponde, e allora non e' piu' sospesa. */
    testSource(source: SourceRef): Promise<SourceProblem | null>;
    /** Toglie la sospensione senza interrogarla. */
    resumeIndexer(id: number): Promise<void>;
    /** Impostazioni salvate, senza password; null se non ancora configurato. */
    getDownloadClient(): Promise<Omit<DownloadClientDraft, 'password'> | null>;
    saveDownloadClient(client: DownloadClientDraft): Promise<void>;
    getOwnRequests(): Promise<OwnRequests>;
    /** Di tutti gli utenti: da approvare, oppure le ultime decise. */
    getRequests(isPending: boolean): Promise<CatalogRequest[]>;
    approveRequest(requestId: number): Promise<void>;
    declineRequest(requestId: number): Promise<void>;
    /** L'utente ritira una propria richiesta non approvata; l'amministratore toglie dall'elenco qualunque richiesta. */
    deleteRequest(requestId: number): Promise<void>;
    getRequestPolicies(): Promise<RequestPolicies>;
    /** Senza utente: la predefinita. Senza policy: l'utente torna alla predefinita. */
    saveRequestPolicy(userId: string | undefined, policy: RequestPolicy | undefined): Promise<void>;
    /** Pagina Scopri (ADR 0008): titoli di TMDB, anche gia' in libreria, con lo stato del catalogo. */
    getDiscoverRows(): Promise<DiscoverRow[]>;
    getDiscoverList(list: DiscoverList, page: number): Promise<DiscoverPage>;
    getDiscoverGenres(type: TitleType): Promise<DiscoverGenre[]>;
    getDiscoverCompanies(type: TitleType): Promise<DiscoverCompany[]>;
    /** null se TMDB non lo conosce o non risponde: la scheda resta quella del catalogo. */
    getTitleDetails(title: TitleRef): Promise<TitleDetails | null>;
    /** Quali titoli l'utente ha messo nella sua lista; per vederli c'e' l'elenco 'watchlist'. */
    getWatchlist(): Promise<TitleRef[]>;
    setWatched(title: TitleRef, isWatched: boolean): Promise<void>;
}
