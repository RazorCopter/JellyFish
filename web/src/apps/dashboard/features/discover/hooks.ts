import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

import { call } from '../../../modern/features/catalog/httpCatalogClient';
import { CATALOG_KEY } from '../../../modern/features/catalog/queryKey';

export interface DiscoverSettings {
    DiscoverRegion?: string | null;
    StreamingRegion?: string | null;
    /** Una o piu' lingue, con barre. */
    OriginalLanguage?: string | null;
}

export interface RowDraft {
    /** 0 per una riga non ancora salvata. */
    Id: number;
    Type: string;
    Enabled: boolean;
    Title?: string | null;
    /** Come lo scrive Seerr: vedi ADR 0010. */
    Data?: string | null;
}

export interface Choice {
    Id: number;
    Name: string;
}

const BASE = '/Jellyfish/Discover';
const KEY = [ CATALOG_KEY, 'DiscoverAdmin' ];

const useRead = <T>(path: string, params?: Record<string, string>, enabled = true) => useQuery({
    queryKey: [ ...KEY, path, params ],
    queryFn: () => call<T>(`${BASE}/${path}`, { params }),
    enabled,
    // I moduli partono da questi valori: vanno letti di nuovo a ogni apertura della pagina
    gcTime: 0
});

export const useDiscoverSettings = () => useRead<DiscoverSettings>('Settings');
export const useAllRows = () => useRead<RowDraft[]>('Rows/All');
export const useChoices = (kind: string, params: Record<string, string>, enabled: boolean) => useRead<Choice[]>(`Choices/${kind}`, params, enabled);

/** Senza corpo si torna ai valori iniziali. Cambia anche la pagina Scopri. */
export const useSaveDiscover = <T>(path: 'Settings' | 'Rows') => {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (body?: T) => call(`${BASE}/${path}`, body ? { method: 'PUT', body } : { method: 'DELETE' }),
        onSuccess: () => queryClient.invalidateQueries({ queryKey: [ CATALOG_KEY ] })
    });
};
