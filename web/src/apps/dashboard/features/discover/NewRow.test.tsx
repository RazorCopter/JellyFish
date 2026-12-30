import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import NewRow from './NewRow';

const { configuration, asked } = vi.hoisted(() => ({
    configuration: { data: undefined as { MetadataCountryCode?: string } | undefined },
    asked: vi.fn()
}));

vi.mock('lib/globalize', () => ({ default: { translate: (key: string) => key, getCurrentLocale: () => 'it' } }));
vi.mock('hooks/useConfiguration', () => ({ useConfiguration: () => configuration }));
vi.mock('./RegionSettings', () => ({ useRegions: () => [ { value: 'IT', label: 'Italia' } ] }));
vi.mock('./hooks', () => ({
    useChoices: (kind: string, params: Record<string, string>, enabled: boolean) => {
        if (enabled) asked(kind, params);
        return { data: enabled && kind.startsWith('streaming') ? [ { Id: 8, Name: 'Netflix' } ] : undefined };
    }
}));
vi.mock('../../../modern/features/catalog/hooks', () => ({
    useDiscoverCompanies: () => ({ data: undefined }),
    useDiscoverGenres: () => ({ data: undefined })
}));

let container: HTMLDivElement;
let root: Root;

const find = <T extends Element>(selector: string) => document.querySelector<T>(selector)!;
const content = () => find<HTMLInputElement>('input[role="combobox"]:not([name])');

const type = (input: HTMLInputElement, value: string) => act(async () => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(input, value);
    input.dispatchEvent(new Event('input', { bubbles: true }));
});

const render = (onAdd = vi.fn()) => act(async () => {
    root.render(<NewRow types={[ 'movies-streaming' ]} region='' onAdd={onAdd} />);
});

describe('NewRow, streaming rows with the server region', () => {
    beforeEach(() => {
        vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', true);
        asked.mockReset();
        container = document.body.appendChild(document.createElement('div'));
        root = createRoot(container);
    });

    afterEach(async () => {
        await act(async () => root.unmount());
        container.remove();
        vi.unstubAllGlobals();
    });

    it('starts from the country of the server metadata', async () => {
        configuration.data = { MetadataCountryCode: 'IT' };
        const onAdd = vi.fn();
        await render(onAdd);
        expect(asked).toHaveBeenCalledWith('streaming-movie', { region: 'IT' });

        await type(find('input[name="rowTitle"]'), 'Su Netflix');
        await act(async () => {
            content().focus();
            content().dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', bubbles: true }));
        });
        await act(async () => find<HTMLElement>('[role="option"]').click());
        await act(async () => find<HTMLFormElement>('form').requestSubmit());

        expect(onAdd).toHaveBeenCalledWith(expect.objectContaining({ Data: 'IT,8' }));
    });

    it('asks for the country first when the server has none', async () => {
        configuration.data = { MetadataCountryCode: '' };
        await render();

        expect(content().disabled).toBe(true);
        expect(document.body.textContent).toContain('JellyfishRowPickRegion');
        expect(asked).not.toHaveBeenCalled();
    });
});
