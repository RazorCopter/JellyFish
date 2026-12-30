import React, { type FC } from 'react';

import globalize from 'lib/globalize';

import { useDiscoverCompanies, useDiscoverGenres } from '../hooks';
import type { TitleType } from '../types';
import { genresUrl } from './links';
import { TilePlaceholders } from './Placeholders';
import Row from './Row';
import { CompanyTile, GenreTile } from './Tiles';

export const GenreRow: FC<{ type: TitleType }> = ({ type }) => {
    const { data, isPending } = useDiscoverGenres(type);

    if (!isPending && !data?.length) return null;

    return (
        <Row title={globalize.translate(type === 'series' ? 'JellyfishSeriesGenres' : 'JellyfishMovieGenres')} url={genresUrl(type)}>
            {isPending ? <TilePlaceholders count={8} /> : data?.map(genre => <GenreTile key={genre.id} type={type} genre={genre} />)}
        </Row>
    );
};

/** Studi dei film o reti delle serie: un elenco fisso, gia' tutto nella riga. */
export const CompanyRow: FC<{ type: TitleType }> = ({ type }) => {
    const { data } = useDiscoverCompanies(type);

    if (!data?.length) return null;

    return (
        <Row title={globalize.translate(type === 'series' ? 'JellyfishNetworks' : 'JellyfishStudios')}>
            {data.map(company => <CompanyTile key={company.id} type={type} company={company} />)}
        </Row>
    );
};
