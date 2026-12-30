// Adattato da Seerr 3.5.2 (src/components/Slider e MediaSlider). MIT License, Copyright (c) 2020 sct: vedi LICENSE.seerr.
import ArrowCircleRightOutlined from '@mui/icons-material/ArrowCircleRightOutlined';
import ChevronLeft from '@mui/icons-material/ChevronLeft';
import ChevronRight from '@mui/icons-material/ChevronRight';
import React, { type FC, type PropsWithChildren, useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';

import globalize from 'lib/globalize';

const MARGIN = 5;

interface RowProps {
    title: string;
    /** Pagina con tutti gli elementi. */
    url?: string;
}

/** Riga a scorrimento orizzontale: dito, rotella, frecce. */
const Row: FC<PropsWithChildren<RowProps>> = ({ title, url, children }) => {
    const items = useRef<HTMLDivElement>(null);
    const [ edges, setEdges ] = useState({ isStart: true, isEnd: true });

    const update = useCallback(() => {
        const element = items.current;
        if (!element) return;
        // Con le scritture da destra a sinistra la posizione e' negativa
        const position = Math.abs(element.scrollLeft);
        const isStart = position <= MARGIN;
        const isEnd = position + element.clientWidth >= element.scrollWidth - MARGIN;
        setEdges(old => (old.isStart === isStart && old.isEnd === isEnd ? old : { isStart, isEnd }));
    }, []);

    useEffect(() => {
        update();
        window.addEventListener('resize', update);
        return () => window.removeEventListener('resize', update);
    }, [ children, update ]);

    const slide = useCallback((direction: number) => {
        const element = items.current;
        if (!element) return;
        const sign = getComputedStyle(element).direction === 'rtl' ? -direction : direction;
        element.scrollBy({ left: sign * element.clientWidth * 0.85, behavior: 'smooth' });
    }, []);
    const onBack = useCallback(() => slide(-1), [ slide ]);
    const onForward = useCallback(() => slide(1), [ slide ]);

    return (
        <section className='seerrRow' aria-label={title}>
            <div className='seerrRow-header'>
                <h2>
                    {url ? <Link to={url}>{title}<ArrowCircleRightOutlined aria-hidden /></Link> : title}
                </h2>
                <div className='seerrRow-arrows'>
                    <button type='button' onClick={onBack} disabled={edges.isStart} aria-label={globalize.translate('JellyfishScrollBack', title)}>
                        <ChevronLeft aria-hidden />
                    </button>
                    <button type='button' onClick={onForward} disabled={edges.isEnd} aria-label={globalize.translate('JellyfishScrollForward', title)}>
                        <ChevronRight aria-hidden />
                    </button>
                </div>
            </div>
            <div className='seerrRow-items' ref={items} onScroll={update}>{children}</div>
        </section>
    );
};

export default Row;
