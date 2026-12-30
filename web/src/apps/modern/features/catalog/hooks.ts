import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

import { useApi } from 'hooks/useApi';

import { catalogClient } from '.';
import { CATALOG_DEMO_KEY, CATALOG_KEY } from './queryKey';
import type { CatalogRequest, CatalogTitle, DiscoverList, EpisodeScope, IndexerDraft, RequestPolicy, SourceChanges, SourceRef, TitleRef, TitleType } from './types';

const KEY = catalogClient.isDemo ? CATALOG_DEMO_KEY : CATALOG_KEY;
const REFRESH_MS = 2000;
const IDLE_REFRESH_MS = 5000;
const PENDING_REFRESH_MS = 15000;
const INDEXERS_REFRESH_MS = 30000;
const DISCOVER_STALE_MS = 5 * 60 * 1000;

export const useCapabilities = () => {
    const { user } = useApi();
    const isAdmin = Boolean(user?.Policy?.IsAdministrator);

    return useQuery({
        queryKey: [ KEY, 'Capabilities', user?.Id, isAdmin ],
        queryFn: () => catalogClient.getCapabilities(isAdmin),
        enabled: Boolean(user)
    });
};

export const useCatalogSearch = (query: string, enabled: boolean) => useQuery({
    queryKey: [ KEY, 'Search', query ],
    queryFn: () => catalogClient.search(query),
    enabled: enabled && Boolean(query.trim())
});

/**
 * Ogni quanto rileggere un titolo che puo' ancora cambiare: spesso se qualcosa e' in arrivo o appena
 * scaricato, piu' di rado se e' solo richiesto (un episodio futuro puo' restarlo per mesi) o fermo.
 */
const refreshInterval = (title?: CatalogTitle | null): number | undefined => {
    const parts = title?.seasons ? title.seasons.flatMap(season => season.episodes) : [ title ];
    // Un amministratore puo' approvare o rifiutare mentre l'utente guarda la scheda
    const isWaiting = title?.isPending || title?.seasons?.some(season => season.isPending);
    const pending = parts.filter(part => part && !part.itemId && part.state !== 'missing');
    if (!pending.length) return isWaiting ? IDLE_REFRESH_MS : undefined;
    return pending.some(part => part?.state !== 'requested' && part?.state !== 'failed') ? REFRESH_MS : IDLE_REFRESH_MS;
};

export const useCatalogTitle = ({ type, id }: TitleRef, enabled = true) => useQuery({
    queryKey: [ KEY, 'Title', type, id ],
    queryFn: () => catalogClient.getTitle({ type, id }),
    enabled,
    // Segue l'avanzamento senza ricaricare la pagina
    refetchInterval: q => refreshInterval(q.state.data) ?? false
});

export const useReleases = ({ type, id }: TitleRef, { season, episode }: EpisodeScope, enabled: boolean) => useQuery({
    queryKey: [ KEY, 'Releases', type, id, season, episode ],
    queryFn: () => catalogClient.getReleases({ type, id }, { season, episode }),
    enabled,
    // Si puo' inviare solo una versione dell'ultima ricerca: non va ripetuta da sola
    staleTime: Infinity
});

export const useDownloads = () => {
    const { data: capabilities } = useCapabilities();

    return useQuery({
        queryKey: [ KEY, 'Downloads' ],
        queryFn: () => catalogClient.getDownloads(),
        // Rotta riservata, e inutile con il modulo spento
        enabled: Boolean((capabilities?.movies || capabilities?.series) && capabilities.canManage),
        refetchInterval: REFRESH_MS
    });
};

export const useDownloadClient = () => {
    const { data: capabilities } = useCapabilities();

    return useQuery({
        queryKey: [ KEY, 'DownloadClient' ],
        queryFn: () => catalogClient.getDownloadClient(),
        // Con i moduli spenti non c'e' niente da leggere
        enabled: Boolean(capabilities?.movies || capabilities?.series),
        // Il modulo parte da questi valori: vanno letti di nuovo a ogni apertura della pagina
        gcTime: 0
    });
};

export const useIndexers = () => {
    const { data: capabilities } = useCapabilities();

    return useQuery({
        queryKey: [ KEY, 'Indexers' ],
        queryFn: () => catalogClient.getIndexers(),
        enabled: Boolean(capabilities?.tracker && capabilities.canManage),
        // Una sospensione comincia e finisce da sola
        refetchInterval: INDEXERS_REFRESH_MS
    });
};

/** Le versioni si cercano solo a richiesta; il catalogo delle fonti arriva dalla rete e non dipende da cio' che si salva. */
const KEPT = [ 'Releases', 'IndexerCatalog', 'IndexerTemplate' ];

const useCatalogMutation = <T, R = void>(mutationFn: (value: T) => Promise<R>) => {
    const queryClient = useQueryClient();

    return useMutation({
        mutationFn,
        onSuccess: () => queryClient.invalidateQueries({
            queryKey: [ KEY ],
            predicate: query => !KEPT.includes(String(query.queryKey[1]))
        })
    });
};

export const useSaveIndexer = () => useCatalogMutation((indexer: IndexerDraft) => catalogClient.saveIndexer(indexer));

export const useIndexerCatalog = (enabled = true) => useQuery({
    queryKey: [ KEY, 'IndexerCatalog' ],
    queryFn: () => catalogClient.getIndexerCatalog(),
    enabled,
    staleTime: DISCOVER_STALE_MS
});

export const useIndexerTemplate = (templateId?: string) => useQuery({
    queryKey: [ KEY, 'IndexerTemplate', templateId ],
    queryFn: () => catalogClient.getIndexerTemplate(templateId!),
    enabled: Boolean(templateId),
    gcTime: 0,
    refetchOnMount: 'always'
});

export const useAddIndexer = (templateId: string) => useCatalogMutation(async (changes: SourceChanges) => {
    await catalogClient.addIndexer(templateId, changes);
});

export const useSaveFlareSolverr = () => useCatalogMutation(
    ({ url, timeoutSeconds }: { url: string, timeoutSeconds: number }) => catalogClient.saveFlareSolverr(url, timeoutSeconds)
);

export const useSource = (source: SourceRef, enabled = true) => useQuery({
    queryKey: [ KEY, 'Source', source ],
    queryFn: () => catalogClient.getSource(source),
    enabled,
    // Il modulo parte da questi valori: vanno letti di nuovo a ogni apertura, anche se un'altra parte della pagina li ha gia'
    gcTime: 0,
    refetchOnMount: 'always'
});

export const useUpdateSource = (source: SourceRef) => useCatalogMutation((changes: SourceChanges) => catalogClient.updateSource(source, changes));

export const useDeleteSource = (source: SourceRef) => useCatalogMutation(() => catalogClient.deleteSource(source));

export const useTestSource = (source: SourceRef) => useCatalogMutation(() => catalogClient.testSource(source));

export const useResumeIndexer = (id: number) => useCatalogMutation(() => catalogClient.resumeIndexer(id));

export const useRequestTitle = (title: TitleRef) => useCatalogMutation(
    (scope: EpisodeScope) => catalogClient.request(title, scope)
);

export const useDownloadRelease = (title: TitleRef) => useCatalogMutation(
    (releaseId: string) => catalogClient.download(title, releaseId)
);

export const useRemoveDownload = () => useCatalogMutation(
    ({ type, downloadId, isRetry }: { type: TitleType, downloadId: number, isRetry: boolean }) => catalogClient.removeDownload(type, downloadId, isRetry)
);

/** Le richieste cambiano finche' qualcuna aspetta una decisione o e' in arrivo. */
const isOpen = ({ status, state, itemId }: CatalogRequest) => (
    status === 'pending' || (status === 'approved' && !(state === 'available' && itemId))
);

export const useOwnRequests = (enabled: boolean) => useQuery({
    queryKey: [ KEY, 'OwnRequests' ],
    queryFn: () => catalogClient.getOwnRequests(),
    enabled,
    refetchInterval: q => (q.state.data?.items.some(isOpen) ? IDLE_REFRESH_MS : false)
});

/** Di tutti gli utenti: solo per l'amministratore. */
export const useRequests = (isPending: boolean) => {
    const { data: capabilities } = useCapabilities();

    return useQuery({
        queryKey: [ KEY, 'Requests', isPending ],
        queryFn: () => catalogClient.getRequests(isPending),
        enabled: Boolean(capabilities?.requests && capabilities.canManage),
        refetchInterval: isPending ? PENDING_REFRESH_MS : q => (q.state.data?.some(isOpen) ? IDLE_REFRESH_MS : false)
    });
};

export const useApproveRequest = () => useCatalogMutation((id: number) => catalogClient.approveRequest(id));

export const useDeclineRequest = () => useCatalogMutation((id: number) => catalogClient.declineRequest(id));

export const useDeleteRequest = () => useCatalogMutation((id: number) => catalogClient.deleteRequest(id));

export const useRequestPolicies = () => useQuery({
    queryKey: [ KEY, 'RequestPolicies' ],
    queryFn: () => catalogClient.getRequestPolicies(),
    // I moduli partono da questi valori: vanno letti di nuovo a ogni apertura della pagina
    gcTime: 0
});

export const useSaveRequestPolicy = (userId?: string) => useCatalogMutation(
    (policy: RequestPolicy | undefined) => catalogClient.saveRequestPolicy(userId, policy)
);

export const useDiscoverRows = () => useQuery({
    queryKey: [ KEY, 'DiscoverRows' ],
    queryFn: () => catalogClient.getDiscoverRows()
});

/** Un elenco di Scopri, una pagina dopo l'altra. */
export const useDiscoverList = ({ list, id, query, filter }: DiscoverList, enabled = true) => useInfiniteQuery({
    queryKey: [ KEY, 'Discover', list, id, query, filter ],
    queryFn: ({ pageParam }) => catalogClient.getDiscoverList({ list, id, query, filter }, pageParam),
    initialPageParam: 1,
    getNextPageParam: page => page.nextPage,
    enabled,
    staleTime: DISCOVER_STALE_MS,
    // Lo stato di cio' che sta arrivando cambia mentre si guarda
    refetchInterval: q => (q.state.data?.pages.some(page => page.items.some(title => title.state === 'downloading')) ? PENDING_REFRESH_MS : false)
});

export const useDiscoverGenres = (type: TitleType, enabled = true) => useQuery({
    queryKey: [ KEY, 'DiscoverGenres', type ],
    queryFn: () => catalogClient.getDiscoverGenres(type),
    enabled,
    staleTime: Infinity
});

export const useDiscoverCompanies = (type: TitleType, enabled = true) => useQuery({
    queryKey: [ KEY, 'DiscoverCompanies', type ],
    queryFn: () => catalogClient.getDiscoverCompanies(type),
    enabled,
    staleTime: Infinity
});

const WATCHLIST_QUERY = [ KEY, 'Watchlist' ];
const isSame = (a: TitleRef, b: TitleRef) => a.type === b.type && a.id === b.id;

/** Spento guarda soltanto com'e' andata la lettura fatta da altri. */
export const useWatchlist = (enabled = true) => useQuery({
    queryKey: WATCHLIST_QUERY,
    queryFn: () => catalogClient.getWatchlist(),
    enabled,
    staleTime: DISCOVER_STALE_MS
});

/** Se il titolo e' nella lista di chi guarda; undefined finche' non si sa. */
export const useIsWatched = (title: TitleRef) => useWatchlist().data?.some(entry => isSame(entry, title));

/** Il segno cambia subito; se il server rifiuta torna com'era. */
export const useWatch = ({ type, id }: TitleRef) => {
    const queryClient = useQueryClient();
    // Solo questo titolo: nel frattempo possono essere cambiati gli altri
    const mark = (isWatched: boolean) => queryClient.setQueryData<TitleRef[]>(
        WATCHLIST_QUERY,
        old => old && [ ...old.filter(entry => !isSame(entry, { type, id })), ...(isWatched ? [ { type, id } ] : []) ]
    );

    return useMutation({
        mutationFn: (isWatched: boolean) => catalogClient.setWatched({ type, id }, isWatched),
        onMutate: async isWatched => {
            await queryClient.cancelQueries({ queryKey: WATCHLIST_QUERY });
            mark(isWatched);
        },
        // Il pulsante chiede sempre il contrario di com'era; la rilettura che segue puo' fallire anche lei
        onError: (_, isWatched) => mark(!isWatched),
        onSettled: () => Promise.all([
            queryClient.invalidateQueries({ queryKey: WATCHLIST_QUERY }),
            queryClient.invalidateQueries({ queryKey: [ KEY, 'Discover', 'watchlist' ] })
        ])
    });
};

export const useTitleDetails = ({ type, id }: TitleRef) => useQuery({
    queryKey: [ KEY, 'Details', type, id ],
    queryFn: () => catalogClient.getTitleDetails({ type, id }),
    staleTime: DISCOVER_STALE_MS
});
