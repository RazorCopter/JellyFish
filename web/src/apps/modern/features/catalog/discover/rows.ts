import type { DiscoverListName } from '../types';

/** Righe che ci sono sempre, con il loro nome: le dodici di Seerr. */
export const ROW_LABELS: Record<string, string> = {
    'recently-added': 'JellyfishRecentlyAdded',
    'recent-requests': 'JellyfishRecentRequests',
    watchlist: 'JellyfishWatchlist',
    trending: 'JellyfishTrending',
    movies: 'JellyfishPopularMovies',
    'movies-genres': 'JellyfishMovieGenres',
    'movies-upcoming': 'JellyfishUpcomingMovies',
    studios: 'JellyfishStudios',
    series: 'JellyfishPopularSeries',
    'series-genres': 'JellyfishSeriesGenres',
    'series-upcoming': 'JellyfishUpcomingSeries',
    networks: 'JellyfishNetworks'
};

/** Quelle che sono un elenco di titoli con lo stesso nome della riga. */
export const LIST_ROWS: DiscoverListName[] = [ 'watchlist', 'trending', 'movies', 'movies-upcoming', 'series', 'series-upcoming' ];
