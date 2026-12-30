import Button from '@mui/material/Button';
import React from 'react';
import { Link, Navigate, useSearchParams } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import OwnRequests from '../features/catalog/components/OwnRequests';
import OwnTelegram from '../features/catalog/components/OwnTelegram';
import RequestManager from '../features/catalog/components/RequestManager';
import DiscoverHome from '../features/catalog/discover/DiscoverHome';
import FilterBar from '../features/catalog/discover/FilterBar';
import GenreGrid from '../features/catalog/discover/GenreGrid';
import { readFilter, type RequestsView } from '../features/catalog/discover/links';
import RequestsShell from '../features/catalog/discover/RequestsShell';
import TitleGrid from '../features/catalog/discover/TitleGrid';
import { useCapabilities } from '../features/catalog/hooks';
import type { CatalogCapabilities, DiscoverListName, TitleType } from '../features/catalog/types';

/** Titoli degli elenchi che non dipendono da un genere, uno studio o un titolo: per quelli il nome e' nell'indirizzo. */
const LIST_TITLES: Partial<Record<DiscoverListName, string>> = {
    trending: 'JellyfishTrending',
    watchlist: 'JellyfishWatchlist',
    movies: 'JellyfishPopularMovies',
    'movies-upcoming': 'JellyfishUpcomingMovies',
    series: 'JellyfishPopularSeries',
    'series-upcoming': 'JellyfishUpcomingSeries'
};

interface Content {
    title: string;
    view: RequestsView;
    body: React.ReactNode;
    /** Scopri non ha un titolo suo: lo e' gia' la voce del menu. */
    hasHeading?: boolean;
}

const describeRequests = (view: string | null, { requests, canManage }: CatalogCapabilities): Content | undefined => {
    if (view === 'mine' && requests) {
        return { title: globalize.translate('JellyfishMyRequests'), view, hasHeading: true, body: <><OwnRequests /><OwnTelegram /></> };
    }

    if (view === 'manage' && requests && canManage) {
        return {
            title: globalize.translate('JellyfishManageRequests'),
            view,
            hasHeading: true,
            body: (
                <>
                    <RequestManager />
                    <Button component={Link} to='/dashboard/requests' variant='outlined' sx={{ marginTop: 4 }}>
                        {globalize.translate('JellyfishHeaderRequestLimits')}
                    </Button>
                </>
            )
        };
    }
};

const describeDiscover = (params: URLSearchParams): Content => {
    const query = params.get('query')?.trim();
    const common = { view: 'discover' as const, hasHeading: true };

    switch (params.get('view')) {
        case 'search':
            if (!query) break;
            return { ...common, title: globalize.translate('JellyfishSearchResults', query), body: <TitleGrid list={{ list: 'search', query }} /> };
        case 'genres': {
            const type: TitleType = params.get('type') === 'series' ? 'series' : 'movie';
            return { ...common, title: globalize.translate(type === 'series' ? 'JellyfishSeriesGenres' : 'JellyfishMovieGenres'), body: <GenreGrid type={type} /> };
        }
        case 'list': {
            const list = (params.get('list') ?? 'trending') as DiscoverListName;
            const key = LIST_TITLES[list];
            const isFiltered = list === 'movies' || list === 'series';
            const filter = isFiltered ? readFilter(params) : undefined;
            return {
                ...common,
                title: key ? globalize.translate(key) : params.get('name') ?? '',
                body: (
                    <>
                        {isFiltered && <FilterBar key={list} type={list === 'series' ? 'series' : 'movie'} filter={filter ?? {}} />}
                        <TitleGrid list={{ list, id: Number(params.get('id')) || undefined, filter }} />
                    </>
                )
            };
        }
    }

    return {
        title: globalize.translate('JellyfishDiscover'),
        view: 'discover',
        body: (
            <>
                <DiscoverHome />
                <p className='seerrNotice'>{globalize.translate('JellyfishTmdbNotice')}</p>
            </>
        )
    };
};

/** Sezione Richieste (ADR 0008): Scopri, ricerca, le mie richieste e la loro gestione. */
export const Component = () => {
    const { data: capabilities } = useCapabilities();
    const [ params ] = useSearchParams();

    if (!capabilities) return <Loading />;
    if (!capabilities.movies && !capabilities.series) return <Navigate replace to='/home' />;

    const { title, view, body, hasHeading } = describeRequests(params.get('view'), capabilities) ?? describeDiscover(params);

    return (
        <RequestsShell id='requestsPage' title={title} view={view}>
            {hasHeading && <h1 className='seerrTitle'>{title}</h1>}
            {body}
        </RequestsShell>
    );
};

Component.displayName = 'RequestsPage';
