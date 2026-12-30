import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { MemoryRouter, type NavigateFunction, useNavigate } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { Component } from './requests';

vi.mock('lib/globalize', () => ({ default: { translate: (key: string) => key, getCurrentLocale: () => 'it' } }));
vi.mock('components/loading/LoadingComponent', () => ({ default: () => null }));
vi.mock('../features/catalog/httpCatalogClient', () => ({ call: () => Promise.resolve([]) }));
vi.mock('../features/catalog/hooks', () => ({
    useCapabilities: () => ({ data: { movies: true, series: true } }),
    useDiscoverGenres: () => ({ data: undefined })
}));
vi.mock('../features/catalog/discover/RequestsShell', () => ({ default: ({ children }: React.PropsWithChildren) => <div>{children}</div> }));
vi.mock('../features/catalog/discover/TitleGrid', () => ({ default: () => null }));
vi.mock('../features/catalog/discover/DiscoverHome', () => ({ default: () => null }));
vi.mock('../features/catalog/discover/GenreGrid', () => ({ default: () => null }));
vi.mock('../features/catalog/components/OwnRequests', () => ({ default: () => null }));
vi.mock('../features/catalog/components/OwnTelegram', () => ({ default: () => null }));
vi.mock('../features/catalog/components/RequestManager', () => ({ default: () => null }));

const MOVIES = '/requests?view=list&list=movies';

let container: HTMLDivElement;
let root: Root;
let navigate: NavigateFunction;

const Navigator = () => {
    navigate = useNavigate();
    return null;
};
const field = (name: string) => container.querySelector<HTMLInputElement>(`input[name="${name}"]`);
const go = (url: string) => act(async () => navigate(url, { replace: true }));
const press = (text: string) => act(async () => {
    [ ...container.querySelectorAll('button') ].find(button => button.textContent?.startsWith(text))!.click();
});
const type = (name: string, value: string) => act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(field(name), value);
    field(name)!.dispatchEvent(new Event('input', { bubbles: true }));
});

describe('Requests page, filters of a list', () => {
    beforeEach(async () => {
        vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
        container = document.body.appendChild(document.createElement('div'));
        root = createRoot(container);
        await act(async () => root.render(
            <QueryClientProvider client={new QueryClient()}>
                <MemoryRouter initialEntries={[ `${MOVIES}&minVotes=5` ]}><Navigator /><Component /></MemoryRouter>
            </QueryClientProvider>
        ));
        await press('Filters');
    });

    afterEach(async () => {
        await act(async () => root.unmount());
        container.remove();
        vi.unstubAllGlobals();
    });

    it('keeps the panel and what is being typed when the order changes', async () => {
        await type('minScore', '7');
        await go(`${MOVIES}&minVotes=5&sort=date.asc`);

        expect(field('minScore')?.value).toBe('7');
        expect(field('minVotes')?.value).toBe('5');
        expect(field('sort')?.value).toBe('date.asc');
    });

    it('follows the address when a filter changes there', async () => {
        await type('minScore', '7');
        await go(`${MOVIES}&minVotes=9`);

        expect(field('minVotes')?.value).toBe('9');
        expect(field('minScore')?.value).toBe('7');
    });

    it('starts again when the list becomes another one', async () => {
        await type('minScore', '7');
        await go('/requests?view=list&list=series');
        expect(field('minScore')).toBeNull();

        await press('Filters');
        expect(field('minScore')?.value).toBe('');
        expect(field('minVotes')?.value).toBe('');
    });
});
