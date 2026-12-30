import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import type { TelegramChat } from '../telegram';
import TelegramChatForm from './TelegramChatForm';

const { call } = vi.hoisted(() => ({ call: vi.fn() }));

vi.mock('lib/globalize', () => ({ default: { translate: (key: string) => key, getCurrentLocale: () => 'it' } }));
vi.mock('../httpCatalogClient', () => ({ call }));

const CHOICES = [ 'approved', 'available' ];
const CHAT: TelegramChat = { ChatId: '100', ThreadId: '7', Silent: true, Events: [ 'available' ] };

let container: HTMLDivElement;
let root: Root;
const client = new QueryClient();

const field = (name: string) => container.querySelector<HTMLInputElement>(`input[name="${name}"]`)!;
const button = (text: string) => [ ...container.querySelectorAll('button') ].find(item => item.textContent === text);
const settle = () => act(async () => new Promise(resolve => setTimeout(resolve, 20)));
const show = (chat: TelegramChat | null) => act(async () => root.render(
    <QueryClientProvider client={client}><TelegramChatForm path='Mine' chat={chat} choices={CHOICES} help='' canTest /></QueryClientProvider>
));
const type = (name: string, value: string) => act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(field(name), value);
    field(name).dispatchEvent(new Event('input', { bubbles: true }));
});
const save = async () => {
    await act(async () => button('Save')!.click());
    await settle();
};

describe('TelegramChatForm', () => {
    beforeEach(async () => {
        vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
        call.mockReset();
        call.mockResolvedValue(undefined);
        container = document.body.appendChild(document.createElement('div'));
        root = createRoot(container);
        await show(CHAT);
    });

    afterEach(async () => {
        await act(async () => root.unmount());
        container.remove();
        vi.unstubAllGlobals();
    });

    it('does not test the saved chat while another one is written', async () => {
        expect(button('JellyfishTelegramTest')!.disabled).toBe(false);
        expect(container.textContent).not.toContain('JellyfishTelegramTestSaved');

        await type('ChatId', '200');
        expect(button('JellyfishTelegramTest')!.disabled).toBe(true);
        expect(container.textContent).toContain('JellyfishTelegramTestSaved');

        // Quella salvata, tornata uguale
        await type('ChatId', ' 100 ');
        expect(button('JellyfishTelegramTest')!.disabled).toBe(false);
    });

    it('can be tested again once saved', async () => {
        await type('ChatId', '200');
        await save();
        await show({ ...CHAT, ChatId: '200' });
        expect(button('JellyfishTelegramTest')!.disabled).toBe(false);
    });

    it('starts again after the chat is removed', async () => {
        await type('ChatId', '');
        await save();
        await show(null);

        expect(field('ThreadId').value).toBe('');
        expect(field('Silent').checked).toBe(false);
        expect(CHOICES.map(name => field(name).checked)).toEqual([ true, true ]);
    });

    it('keeps what is being written when the chat is read again', async () => {
        await type('ChatId', '200');
        await show({ ...CHAT, Silent: false });
        expect(field('ChatId').value).toBe('200');
    });
});
