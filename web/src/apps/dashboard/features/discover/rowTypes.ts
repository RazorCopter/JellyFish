import globalize from 'lib/globalize';

/** Tipi delle righe che si possono aggiungere: quelli di Seerr. */
const LABELS: Record<string, string> = {
    'movies-keyword': 'JellyfishRowMovieKeyword',
    'movies-genre': 'JellyfishRowMovieGenre',
    'movies-studio': 'JellyfishRowStudio',
    'movies-streaming': 'JellyfishRowMovieStreaming',
    'series-keyword': 'JellyfishRowSeriesKeyword',
    'series-genre': 'JellyfishRowSeriesGenre',
    'series-network': 'JellyfishRowNetwork',
    'series-streaming': 'JellyfishRowSeriesStreaming',
    search: 'JellyfishRowSearch'
};

export const OWN_ROWS = Object.keys(LABELS);

export const rowTypeLabel = (type: string) => (LABELS[type] ? globalize.translate(LABELS[type]) : type);
