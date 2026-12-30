import globalize from 'lib/globalize';

import type { CatalogRequest } from '../types';

export const seasonName = (number: number) => (
    number === 0 ?
        globalize.translate('OptionSpecialEpisode') :
        `${globalize.translate('Season')} ${number}`
);

/** Parte richiesta di una serie; nulla per un film. */
export const scopeName = ({ type, season, episode }: CatalogRequest) => {
    if (type === 'movie') return null;
    if (season === undefined) return globalize.translate('JellyfishWholeSeries');
    return seasonName(season) + (episode === undefined ? '' : `, ${globalize.translate('Episode')} ${episode}`);
};
