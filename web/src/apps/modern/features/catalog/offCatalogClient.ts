import type { CatalogClient } from './catalogClient';

const unavailable = () => Promise.reject(new Error('Catalog unavailable'));

/** Modulo spento: nessuna capacita', quindi nessuna voce, titolo o sezione. */
export const offCatalogClient: CatalogClient = {
    isDemo: false,
    getCapabilities: () => Promise.resolve({
        movies: false,
        series: false,
        tracker: false,
        requests: false,
        canRequest: false,
        canManage: false
    }),
    search: () => Promise.resolve([]),
    getTitle: () => Promise.resolve(null),
    request: unavailable,
    getReleases: () => Promise.resolve([]),
    download: unavailable,
    getDownloads: () => Promise.resolve([]),
    removeDownload: unavailable,
    getIndexers: () => Promise.resolve([]),
    getIndexerCatalog: () => Promise.resolve([]),
    getIndexerTemplate: unavailable,
    addIndexer: unavailable,
    saveIndexer: unavailable,
    saveFlareSolverr: unavailable,
    getSource: () => Promise.resolve(null),
    updateSource: unavailable,
    deleteSource: unavailable,
    testSource: unavailable,
    resumeIndexer: unavailable,
    getDownloadClient: () => Promise.resolve(null),
    saveDownloadClient: unavailable,
    getOwnRequests: () => Promise.resolve({ items: [] }),
    getRequests: () => Promise.resolve([]),
    approveRequest: unavailable,
    declineRequest: unavailable,
    deleteRequest: unavailable,
    getRequestPolicies: unavailable,
    saveRequestPolicy: unavailable,
    getDiscoverRows: () => Promise.resolve([]),
    getDiscoverList: () => Promise.resolve({ items: [] }),
    getDiscoverGenres: () => Promise.resolve([]),
    getDiscoverCompanies: () => Promise.resolve([]),
    getTitleDetails: () => Promise.resolve(null),
    getWatchlist: () => Promise.resolve([]),
    setWatched: unavailable
};
