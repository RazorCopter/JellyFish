import ArrowCircleRightOutlined from '@mui/icons-material/ArrowCircleRightOutlined';
import React, { type FC } from 'react';
import { Link } from 'react-router-dom';

import globalize from 'lib/globalize';

import { useDiscoverList } from '../hooks';
import type { DiscoverListName } from '../types';
import { listUrl, titleKey } from './links';
import { CardPlaceholders } from './Placeholders';
import Row from './Row';
import TitleCard from './TitleCard';

const MAX_TITLES = 20;

interface TitleRowProps {
    title: string;
    list: DiscoverListName;
    /** Titolo a cui gli altri assomigliano. */
    id?: number;
    /** Gli elementi sono gia' tutti nella riga. */
    isWhole?: boolean;
}

/** Riga di locandine, con «Mostra altro» in fondo. Vuota o in errore non lascia traccia. */
const TitleRow: FC<TitleRowProps> = ({ title, list, id, isWhole }) => {
    const { data, isPending } = useDiscoverList({ list, id });
    const first = data?.pages[0];
    const titles = first?.items.slice(0, MAX_TITLES) ?? [];
    const name = id ? title : undefined;
    const url = isWhole ? undefined : listUrl(list, id, name);

    if (!isPending && !titles.length) return null;

    return (
        <Row title={title} url={url}>
            {isPending ? <CardPlaceholders count={10} /> : titles.map(item => <TitleCard key={titleKey(item)} title={item} />)}
            {url && first?.nextPage && (
                <Link className='seerrCard seerrMore' to={url}>
                    <div className='seerrMore-posters'>
                        {titles.slice(-4).map(item => item.posterUrl && <img key={titleKey(item)} src={item.posterUrl} alt='' loading='lazy' />)}
                    </div>
                    <ArrowCircleRightOutlined aria-hidden />
                    <span>{globalize.translate('JellyfishShowMore')}</span>
                </Link>
            )}
        </Row>
    );
};

export default TitleRow;
