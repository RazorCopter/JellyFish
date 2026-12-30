import globalize from 'lib/globalize';

import type { CatalogRequest, DownloadProblem, TitleState } from '../types';

const KEYS: Record<TitleState, string> = {
    available: 'JellyfishStateAvailable',
    partial: 'JellyfishStatePartial',
    downloading: 'JellyfishStateDownloading',
    requested: 'JellyfishStateRequested',
    failed: 'JellyfishStateFailed',
    missing: 'JellyfishStateMissing'
};

const PROBLEMS: Record<DownloadProblem, string> = {
    client: 'JellyfishProblemClient',
    stalled: 'JellyfishProblemStalled',
    import: 'JellyfishProblemImport',
    search: 'JellyfishProblemSearch'
};

/** Il motivo, comprensibile a tutti; null se non ci sono problemi. */
export const problemLabel = (problem?: DownloadProblem) => (problem ? globalize.translate(PROBLEMS[problem]) : null);

/** Si puo' chiedere cio' che manca; chi gestisce puo' anche ripetere una ricerca rimasta senza risultati. */
export const isRequestable = ({ state, problem }: { state: TitleState, problem?: DownloadProblem }, canManage: boolean) => (
    state === 'missing' || state === 'partial' || (canManage && state === 'failed' && problem === 'search')
);

/** Una richiesta da approvare conta piu' dello stato: e' cio' che l'utente aspetta. */
export const stateLabel = ({ state, progress, isPending }: { state: TitleState, progress?: number, isPending?: boolean }) => {
    if (isPending) return globalize.translate('JellyfishRequestPending');

    return state === 'downloading' ?
        `${globalize.translate(KEYS[state])} ${progress ?? 0}%` :
        globalize.translate(KEYS[state]);
};

export const requestLabel = ({ status, state, progress }: CatalogRequest) => {
    if (status === 'pending') return globalize.translate('JellyfishRequestPending');
    if (status === 'declined') return globalize.translate('JellyfishRequestDeclined');
    return state && state !== 'missing' ? stateLabel({ state, progress }) : globalize.translate('JellyfishRequestApproved');
};
