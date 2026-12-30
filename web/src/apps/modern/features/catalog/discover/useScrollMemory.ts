import { useLayoutEffect } from 'react';
import { useLocation, useNavigationType } from 'react-router-dom';

const positions = new Map<string, number>();

/** Tornando indietro da una scheda si ritrova il punto dell'elenco; una pagina nuova parte dall'alto. */
export const useScrollMemory = () => {
    const { key: historyKey, pathname, search } = useLocation();
    // Un indirizzo scritto a mano non ha una chiave sua
    const key = historyKey + pathname + search;
    const type = useNavigationType();

    useLayoutEffect(() => {
        const position = (type === 'POP' && positions.get(key)) || 0;
        window.scrollTo(0, position);
        // Il resto dell'interfaccia sistema la pagina subito dopo
        const frame = requestAnimationFrame(() => window.scrollTo(0, position));

        const onScroll = () => positions.set(key, window.scrollY);
        const timer = setTimeout(() => window.addEventListener('scroll', onScroll, { passive: true }), 100);
        return () => {
            cancelAnimationFrame(frame);
            clearTimeout(timer);
            window.removeEventListener('scroll', onScroll);
        };
    }, [ key, type ]);
};
