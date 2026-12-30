import type { CatalogTitle, DiscoverFilter, DiscoverFilterName, DiscoverListName, TitleRef, TitleType } from '../types';

export type RequestsView = 'discover' | 'search' | 'list' | 'genres' | 'mine' | 'manage';

/** La scheda del catalogo; un film o una serie gia' in libreria si apre in quella di Jellyfin. */
export const titleUrl = ({ type, id, itemId }: TitleRef & Pick<CatalogTitle, 'itemId'>) => {
    if (itemId) return `/details?id=${itemId}`;
    return `/title?${type === 'series' ? 'tvdbId' : 'tmdbId'}=${id}`;
};

/** Un elemento della libreria puo' non avere un numero di TMDB o TVDB. */
export const titleKey = ({ type, id, itemId }: TitleRef & Pick<CatalogTitle, 'itemId'>) => `${type}-${id || itemId}`;

const toUrl = (params: Record<string, string>) => `/requests?${new URLSearchParams(params)}`;

export const viewUrl = (view: RequestsView) => (view === 'discover' ? '/requests' : toUrl({ view }));

/** Il nome serve solo al titolo della pagina: genere, studio o rete. */
export const listUrl = (list: DiscoverListName, id?: number, name?: string) => (
    toUrl({ view: 'list', list, ...(id ? { id: String(id) } : {}), ...(name ? { name } : {}) })
);

export const FILTER_NAMES: DiscoverFilterName[] = [ 'sort', 'genres', 'from', 'to', 'minScore', 'minVotes', 'minRuntime', 'maxRuntime', 'originalLanguage', 'services' ];

/** I filtri restano nell'indirizzo: tornando indietro da una scheda ci sono ancora. */
export const readFilter = (params: URLSearchParams): DiscoverFilter => Object.fromEntries(
    FILTER_NAMES.map(name => [ name, params.get(name) ?? '' ]).filter(([ , value ]) => value)
);

export const filteredUrl = (list: DiscoverListName, filter: DiscoverFilter) => toUrl({ view: 'list', list, ...filter });

export const searchUrl = (query: string) => toUrl({ view: 'search', query });

export const genresUrl = (type: TitleType) => toUrl({ view: 'genres', type });

export const genreUrl = (type: TitleType, { id, name }: { id: number, name: string }) => (
    listUrl(type === 'series' ? 'series-genre' : 'movies-genre', id, name)
);

export const companyUrl = (type: TitleType, { id, name }: { id: number, name: string }) => (
    listUrl(type === 'series' ? 'series-network' : 'movies-studio', id, name)
);
