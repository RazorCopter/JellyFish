import { useCallback, useState } from 'react';

/**
 * Bozza di cio' che si e' letto. Quando il server da' valori nuovi li prende, ma non se nel frattempo e' stata
 * modificata: fa eccezione quella appena mandata, che il server puo' aver completato.
 * @param isSame Confronta il contenuto: una rilettura da' spesso oggetti nuovi e uguali.
 */
export const useSyncedDraft = <T extends object>(saved: T, isSame: (a: T, b: T) => boolean) => {
    const [ base, setBase ] = useState(saved);
    const [ draft, setDraft ] = useState(saved);
    const [ sent, setSent ] = useState<T>();
    const [ isDiscarding, setIsDiscarding ] = useState(false);

    if (!isSame(base, saved)) {
        setBase(saved);
        if (draft === sent || isSame(draft, base)) setDraft(saved);
    }
    if (isDiscarding) {
        setIsDiscarding(false);
        setDraft(saved);
    }

    /** Da chiamare quando si salva la bozza. */
    const markSent = useCallback(() => setSent(draft), [ draft ]);
    /** Butta le modifiche. */
    const discard = useCallback(() => setIsDiscarding(true), []);

    return { draft, setDraft, isChanged: !isSame(draft, saved), isSent: draft === sent, markSent, discard };
};
