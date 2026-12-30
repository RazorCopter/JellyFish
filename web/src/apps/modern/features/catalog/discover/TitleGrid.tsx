import Alert from '@mui/material/Alert';
import Typography from '@mui/material/Typography';
import React, { type FC, useEffect, useRef } from 'react';

import globalize from 'lib/globalize';

import { useDiscoverList } from '../hooks';
import type { DiscoverList } from '../types';
import { titleKey } from './links';
import { CardPlaceholders } from './Placeholders';
import TitleCard from './TitleCard';

/** Tutti i titoli di un elenco: la pagina seguente arriva quando ci si avvicina al fondo. */
const TitleGrid: FC<{ list: DiscoverList }> = ({ list }) => {
    const { data, error, isPending, isFetching, isFetchNextPageError, hasNextPage, fetchNextPage } = useDiscoverList(list);
    const end = useRef<HTMLDivElement>(null);
    const isReady = hasNextPage && !isFetching && !isFetchNextPageError;

    useEffect(() => {
        if (!isReady || !end.current) return;

        const observer = new IntersectionObserver(entries => {
            if (entries.some(entry => entry.isIntersecting)) void fetchNextPage();
        }, { rootMargin: '800px' });
        observer.observe(end.current);
        return () => observer.disconnect();
    }, [ fetchNextPage, isReady ]);

    // Una classifica che cambia fra una pagina e l'altra puo' ripetere un titolo
    const titles = [ ...new Map((data?.pages ?? []).flatMap(page => page.items).map(title => [ titleKey(title), title ])) ];

    return (
        <>
            {error && <Alert severity='error' sx={{ marginBottom: 2 }}>{error.message}</Alert>}
            {!isPending && !error && !hasNextPage && !titles.length && <Typography>{globalize.translate('JellyfishNoResults')}</Typography>}
            <div className='seerrGrid'>
                {titles.map(([ key, title ]) => <TitleCard key={key} title={title} />)}
                {(isPending || (hasNextPage && !isFetchNextPageError)) && <CardPlaceholders count={titles.length ? 6 : 20} />}
            </div>
            <div ref={end} />
        </>
    );
};

export default TitleGrid;
