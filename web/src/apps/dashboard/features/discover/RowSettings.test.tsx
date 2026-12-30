import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import type { RowDraft } from './hooks';
import RowSettings from './RowSettings';

const { call } = vi.hoisted(() => ({ call: vi.fn() }));
const NEW: RowDraft = { Id: 0, Type: 'search', Enabled: true, Title: 'Mare', Data: 'mare' };

vi.mock('lib/globalize', () => ({ default: { translate: (key: string, ...args: string[]) => [ key, ...args ].join(' '), getCurrentLocale: () => 'it' } }));
vi.mock('components/loading/LoadingComponent', () => ({ default: () => null }));
vi.mock('components/ConfirmDialog', () => ({ default: ({ open, onConfirm }: { open: boolean, onConfirm: () => void }) => (open ? <button onClick={onConfirm}>conferma</button> : null) }));
vi.mock('../../../modern/features/catalog/httpCatalogClient', () => ({ call }));
vi.mock('../../../modern/features/catalog/hooks', () => ({ useCapabilities: () => ({ data: { movies: true, series: true } }) }));
vi.mock('./NewRow', () => ({
    default: function NewRow({ onAdd }: { onAdd: (row: RowDraft) => void }) {
        const onClick = React.useCallback(() => onAdd({ ...NEW }), [ onAdd ]);
        return <button onClick={onClick}>aggiungi</button>;
    }
}));

const FIRST: RowDraft[] = [ { Id: 1, Type: 'trending', Enabled: true }, { Id: 2, Type: 'movies', Enabled: true } ];

let container: HTMLDivElement;
let root: Root;
let client: QueryClient;
/** Le righe del server; un errore se la lettura deve fallire. */
let stored: RowDraft[] | Error;
let sent: RowDraft[][];

const settle = () => act(async () => new Promise(resolve => setTimeout(resolve, 20)));
const items = () => [ ...container.querySelectorAll('li') ];
const checks = () => items().map(item => item.querySelector('input')!.checked);
const press = (label: string, index = 0) => act(async () => {
    [ ...container.querySelectorAll('button') ].filter(button => (button.getAttribute('aria-label') ?? button.textContent) === label)[index].click();
});
const toggle = (index: number) => act(async () => items()[index].querySelector('input')!.click());
const readAgain = async () => {
    await act(async () => client.invalidateQueries());
    await settle();
};

describe('RowSettings', () => {
    beforeEach(async () => {
        vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
        stored = FIRST;
        sent = [];
        call.mockReset();
        call.mockImplementation(async (path: string, options?: { method?: string, body?: RowDraft[] }) => {
            if (options?.method === 'PUT') {
                sent.push(options.body!);
                stored = options.body!.map((row, i) => ({ ...row, Id: row.Id || 100 + i }));
            } else if (options?.method === 'DELETE') {
                stored = FIRST;
            } else if (path.endsWith('Settings')) {
                return { StreamingRegion: 'IT' };
            } else {
                if (stored instanceof Error) throw stored;
                return stored;
            }
        });
        client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
        container = document.body.appendChild(document.createElement('div'));
        root = createRoot(container);
        await act(async () => root.render(<QueryClientProvider client={client}><RowSettings /></QueryClientProvider>));
        await settle();
    });

    afterEach(async () => {
        await act(async () => root.unmount());
        client.clear();
        container.remove();
        vi.unstubAllGlobals();
    });

    it('tells apart two new rows that are the same', async () => {
        const warn = vi.spyOn(console, 'error').mockImplementation(() => undefined);
        await press('aggiungi');
        await press('aggiungi');
        await toggle(3);
        expect(checks()).toEqual([ true, true, true, false ]);

        await press('JellyfishMoveUp Mare', 1);
        expect(checks()).toEqual([ true, true, false, true ]);
        await press('Delete: Mare', 0);
        await press('JellyfishMoveUp Mare', 0);
        expect(items()).toHaveLength(3);
        expect(warn).not.toHaveBeenCalled();

        await press('JellyfishSaveRows');
        await settle();
        expect(sent).toEqual([ [ FIRST[0], NEW, FIRST[1] ] ]);
        expect(items()).toHaveLength(3);
        expect(container.textContent).toContain('SettingsSaved');

        // Quelle nuove hanno preso il loro numero
        await press('JellyfishSaveRows');
        await settle();
        expect(sent[1][1].Id).toBe(101);
    });

    it('keeps the changes when reading again fails', async () => {
        await toggle(0);
        stored = new Error('non risponde');
        await readAgain();

        expect(container.textContent).toContain('non risponde');
        expect(checks()).toEqual([ false, true ]);
    });

    it('keeps the changes when the server has other rows, and takes those when there are none', async () => {
        stored = [ ...FIRST ].reverse();
        await readAgain();
        expect(items()[0].textContent).toContain('JellyfishPopularMovies');

        await toggle(0);
        stored = FIRST;
        await readAgain();
        expect(checks()).toEqual([ false, true ]);
        expect(items()[0].textContent).toContain('JellyfishPopularMovies');
    });

    it('drops the changes when the rows are reset', async () => {
        await toggle(0);
        await press('Reset');
        await press('conferma');
        await settle();
        expect(checks()).toEqual([ true, true ]);
    });
});
