// Adattato da Seerr 3.5.2 (src/components/TitleCard). MIT License, Copyright (c) 2020 sct: vedi LICENSE.seerr.
import DownloadIcon from '@mui/icons-material/Download';
import React, { type FC, type MouseEvent, type PointerEvent, useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';

import globalize from 'lib/globalize';

import { isRequestable, stateLabel } from '../components/stateLabel';
import { useCapabilities } from '../hooks';
import type { CatalogTitle } from '../types';
import { titleUrl } from './links';
import RequestDialog from './RequestDialog';
import StateBadge from './StateBadge';
import WatchButton from './WatchButton';

const TitleCard: FC<{ title: CatalogTitle }> = ({ title }) => {
    const { data: capabilities } = useCapabilities();
    const [ isOpen, setIsOpen ] = useState(false);
    const [ isAsking, setIsAsking ] = useState(false);
    const [ hasImage, setHasImage ] = useState(Boolean(title.posterUrl));
    const card = useRef<HTMLDivElement>(null);
    const pointer = useRef('');

    const canRequest = Boolean(capabilities?.canRequest) && !title.isPending && isRequestable(title, Boolean(capabilities?.canManage));
    const type = globalize.translate(title.type === 'series' ? 'JellyfishBadgeSeries' : 'JellyfishBadgeMovie');

    // Un tocco altrove richiude i dettagli
    useEffect(() => {
        if (!isOpen) return;

        const onOutside = ({ target }: Event) => {
            if (!card.current?.contains(target as Node)) setIsOpen(false);
        };
        document.addEventListener('pointerdown', onOutside);
        return () => document.removeEventListener('pointerdown', onOutside);
    }, [ isOpen ]);

    const onPointerDown = useCallback((event: PointerEvent) => {
        pointer.current = event.pointerType;
    }, []);
    // Con il dito non c'e' il passaggio del mouse: il primo tocco mostra i dettagli, il secondo apre
    const onClick = useCallback((event: MouseEvent) => {
        if (pointer.current === 'touch' && !isOpen) {
            event.preventDefault();
            setIsOpen(true);
        }
    }, [ isOpen ]);
    const onImageError = useCallback(() => setHasImage(false), []);
    const onAsk = useCallback(() => setIsAsking(true), []);
    const onClose = useCallback(() => setIsAsking(false), []);

    return (
        <div
            ref={card}
            className={[ 'seerrCard', isOpen && 'is-open', !hasImage && 'seerrCard-noImage', canRequest && 'seerrCard-hasButton' ].filter(Boolean).join(' ')}
            onPointerDown={onPointerDown}
        >
            <Link
                className='seerrCard-link'
                to={titleUrl(title)}
                onClick={onClick}
                aria-label={[ title.title, type, title.year || null, stateLabel(title) ].filter(Boolean).join(', ')}
            >
                {hasImage && <img src={title.posterUrl} alt='' loading='lazy' onError={onImageError} />}
                <div className='seerrCard-detail'>
                    {title.year > 0 && <div className='seerrCard-year'>{title.year}</div>}
                    <div className='seerrCard-name'>{title.title}</div>
                    <div className='seerrCard-plot'>{title.overview}</div>
                </div>
            </Link>
            <div className='seerrCard-badges'>
                <span className={`seerrType seerrType-${title.type}`}>{type}</span>
                <StateBadge title={title} />
            </div>
            {title.id > 0 && <WatchButton title={title} />}
            {canRequest && (
                <button
                    type='button'
                    className='seerrButton seerrCard-request'
                    onClick={onAsk}
                    aria-label={globalize.translate('JellyfishRequestTitle', title.title)}
                >
                    <DownloadIcon aria-hidden />
                    {globalize.translate('JellyfishRequest')}
                </button>
            )}
            {isAsking && <RequestDialog title={title} onClose={onClose} />}
        </div>
    );
};

export default TitleCard;
