import Alert from '@mui/material/Alert';
import React, { type FC } from 'react';

import globalize from 'lib/globalize';

import { useDiscoverList, useDiscoverRows } from '../hooks';
import type { DiscoverListName, DiscoverRow } from '../types';
import RequestRow from './RequestRow';
import { LIST_ROWS, ROW_LABELS } from './rows';
import { CompanyRow, GenreRow } from './TileRows';
import TitleRow from './TitleRow';

const HomeRow: FC<{ row: DiscoverRow }> = ({ row: { id, type, title } }) => {
    if (id) return <TitleRow title={title ?? ''} list='row' id={id} />;

    const list = LIST_ROWS.find(name => name === type);
    if (list) return <TitleRow title={globalize.translate(ROW_LABELS[type])} list={list} />;

    switch (type) {
        case 'recently-added': return <TitleRow title={globalize.translate(ROW_LABELS[type])} list='recently-added' isWhole />;
        case 'recent-requests': return <RequestRow />;
        case 'movies-genres': return <GenreRow type='movie' />;
        case 'series-genres': return <GenreRow type='series' />;
        case 'studios': return <CompanyRow type='movie' />;
        case 'networks': return <CompanyRow type='series' />;
        default: return null;
    }
};

/** Le righe scelte dall'amministratore (ADR 0010), all'inizio quelle di Seerr. Il server toglie quelle dei moduli spenti. */
const DiscoverHome = () => {
    const { data: rows, error: rowsError } = useDiscoverRows();
    // Se non arriva nemmeno una riga di TMDB, si dice perche'
    const probe = rows?.map(row => row.type).find(type => type === 'trending' || type === 'movies' || type === 'series') as DiscoverListName | undefined;
    const { error: listError } = useDiscoverList({ list: probe ?? 'trending' }, Boolean(probe));
    const error = rowsError ?? listError;

    return (
        <>
            {error && <Alert severity='error' sx={{ marginTop: 2 }}>{error.message}</Alert>}
            {rows?.map(row => <HomeRow key={`${row.type}-${row.id ?? ''}`} row={row} />)}
        </>
    );
};

export default DiscoverHome;
