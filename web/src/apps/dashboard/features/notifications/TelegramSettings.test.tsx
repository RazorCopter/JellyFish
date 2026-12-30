import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import TelegramSettings from './TelegramSettings';

const { call } = vi.hoisted(() => ({ call: vi.fn() }));

vi.mock('lib/globalize', () => ({ default: { translate: (key: string) => key, getCurrentLocale: () => 'it' } }));
vi.mock('components/loading/LoadingComponent', () => ({ default: () => null }));
vi.mock('../../../modern/features/catalog/components/TelegramFields', () => ({ default: () => null }));
vi.mock('../../../modern/features/catalog/httpCatalogClient', () => ({ call }));

// Finto, non un token vero
const TOKEN = 'token-di-prova';

let container: HTMLDivElement;
let root: Root;
let client: QueryClient;

const token = () => container.querySelector<HTMLInputElement>('input[name="Token"]')!;
const settle = () => act(async () => new Promise(resolve => setTimeout(resolve, 20)));
const cached = () => JSON.stringify(client.getMutationCache().getAll().map(mutation => mutation.state.variables));
const press = (text: string) => act(async () => {
    [ ...container.querySelectorAll('button') ].find(button => button.textContent === text)!.click();
});
const type = (value: string) => act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(token(), value);
    token().dispatchEvent(new Event('input', { bubbles: true }));
});

describe('TelegramSettings, bot token', () => {
    beforeEach(async () => {
        vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
        call.mockReset();
        call.mockImplementation((_: string, options?: { method?: string }) =>
            Promise.resolve(options?.method ? undefined : { Enabled: true, HasToken: false, Events: [], Silent: false, WithPoster: false }));
        client = new QueryClient();
        container = document.body.appendChild(document.createElement('div'));
        root = createRoot(container);
        await act(async () => {
            root.render(<QueryClientProvider client={client}><TelegramSettings /></QueryClientProvider>);
        });
        await settle();
    });

    afterEach(async () => {
        await act(async () => root.unmount());
        client.clear();
        container.remove();
        vi.unstubAllGlobals();
    });

    it('forgets the token once it is saved', async () => {
        await type(TOKEN);
        await press('JellyfishTelegramTest');
        await settle();
        await press('Save');
        await settle();

        expect(token().value).toBe('');
        expect(container.innerHTML).not.toContain(TOKEN);
        expect(cached()).not.toContain(TOKEN);
        expect(container.textContent).toContain('SettingsSaved');

        call.mockClear();
        await press('Save');
        await settle();
        expect(call).toHaveBeenCalledWith('/Jellyfish/Notifications/Telegram', { method: 'PUT', body: expect.objectContaining({ Token: '' }) });
    });

    it('keeps the token when saving fails', async () => {
        await type(TOKEN);
        call.mockRejectedValueOnce(new Error('rifiutato'));
        await press('Save');
        await settle();

        expect(token().value).toBe(TOKEN);
        expect(container.textContent).toContain('rifiutato');
    });
});
