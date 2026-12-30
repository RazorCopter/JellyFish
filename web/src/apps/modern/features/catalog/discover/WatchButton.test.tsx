import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import type { CatalogTitle } from '../types';
import WatchButton from './WatchButton';
import WatchlistNotice from './WatchlistNotice';

const { client, toast } = vi.hoisted(() => ({ client: { isDemo: false, getWatchlist: vi.fn(), setWatched: vi.fn() }, toast: vi.fn() }));

vi.mock('lib/globalize', () => ({ default: { translate: (key: string) => key, getCurrentLocale: () => 'it' } }));
vi.mock('hooks/useApi', () => ({ useApi: () => ({}) }));
vi.mock('components/toast/toast', () => ({ default: toast }));
vi.mock('..', () => ({ catalogClient: client }));

const TITLE = { type: 'movie', id: 1, title: 'A' } as CatalogTitle;

let container: HTMLDivElement;
let root: Root;

const star = () => container.querySelector('.seerrWatch');
const button = (text: string) => [ ...container.querySelectorAll('button') ].find(item => item.textContent === text);
const settle = () => act(async () => new Promise(resolve => setTimeout(resolve, 20)));
const show = async () => {
    const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    await act(async () => root.render(<QueryClientProvider client={queryClient}><WatchlistNotice /><WatchButton title={TITLE} /></QueryClientProvider>));
    await settle();
};

describe('WatchButton', () => {
    beforeEach(() => {
        vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
        client.getWatchlist.mockReset();
        client.setWatched.mockReset();
        toast.mockReset();
        container = document.body.appendChild(document.createElement('div'));
        root = createRoot(container);
    });

    afterEach(async () => {
        await act(async () => root.unmount());
        container.remove();
        vi.unstubAllGlobals();
    });

    it.each([ [ 'adding', [], 'false' ], [ 'removing', [ { type: 'movie', id: 1 } ], 'true' ] ])('goes back and says why when %s fails, even if the list cannot be read again', async (_, list, before) => {
        client.getWatchlist.mockResolvedValueOnce(list).mockRejectedValue(new Error('spento'));
        client.setWatched.mockRejectedValue(new Error('rifiutato'));
        await show();
        expect(star()?.getAttribute('aria-pressed')).toBe(before);

        await act(async () => container.querySelector<HTMLButtonElement>('.seerrWatch')!.click());
        await settle();
        expect(star()?.getAttribute('aria-pressed')).toBe(before);
        expect(toast).toHaveBeenCalledWith('rifiutato');
    });

    it('says that the list cannot be read, and tries again when asked', async () => {
        client.getWatchlist.mockRejectedValueOnce(new Error('spento')).mockResolvedValue([ { type: 'movie', id: 1 } ]);
        await show();
        expect(star()).toBeNull();
        expect(container.textContent).toContain('JellyfishWatchlistDown');

        await act(async () => button('Retry')!.click());
        await settle();
        expect(star()?.getAttribute('aria-pressed')).toBe('true');
        expect(container.textContent).not.toContain('JellyfishWatchlistDown');
    });
});
