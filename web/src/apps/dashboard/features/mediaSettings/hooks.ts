import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useCallback, useState } from 'react';

import { call } from '../../../modern/features/catalog/httpCatalogClient';
import { CATALOG_KEY } from '../../../modern/features/catalog/queryKey';
import type { ProfileTemplate, SettingsKind, SettingsType, TitleProfile } from './types';

const base = (type: SettingsType) => `/Jellyfish/Settings/${type}`;
const keyOf = (type: SettingsType) => [ CATALOG_KEY, 'Settings', type ];

const useRead = <T>(type: SettingsType, path: string) => useQuery({
    queryKey: [ ...keyOf(type), path ],
    queryFn: () => call<T>(`${base(type)}/${path}`),
    // I moduli partono da questi valori: vanno letti di nuovo a ogni apertura della pagina
    gcTime: 0
});

export const useSettings = <T>(type: SettingsType, kind: SettingsKind) => useRead<T>(type, kind);
export const useTemplate = <T = ProfileTemplate>(type: SettingsType, kind: 'Profiles' | 'Formats') => useRead<T>(type, `${kind}/Template`);
export const useDefaultProfile = (type: SettingsType) => useRead<{ Id: number }>(type, 'Profiles/Default');
export const useTitleProfiles = (type: SettingsType) => useRead<TitleProfile[]>(type, 'Titles');

const useWrite = <T, R = void>(type: SettingsType, write: (value: T) => Promise<R>) => {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: write,
        onSuccess: () => queryClient.invalidateQueries({ queryKey: keyOf(type) })
    });
};

/** Senza numero aggiunge, dove si puo'; Naming, Files e Definitions si salvano interi. */
export const useSaveSettings = <T>(type: SettingsType, kind: SettingsKind, id?: number) => useWrite<T, unknown>(type, body => {
    const isList = kind === 'Profiles' || kind === 'Formats' || kind === 'Delays';
    const path = `${base(type)}/${kind}`;
    if (id) return call(`${path}/${id}`, { method: 'PUT', body });
    return call(path, { method: isList ? 'POST' : 'PUT', body });
});

export const useDeleteSettings = (type: SettingsType, kind: SettingsKind, id: number) => useWrite<void>(
    type, () => call(`${base(type)}/${kind}/${id}`, { method: 'DELETE' })
);

export const useSaveDefaultProfile = (type: SettingsType) => useWrite<number>(
    type, Id => call(`${base(type)}/Profiles/Default`, { method: 'PUT', body: { Id } })
);

export const useAssignProfile = (type: SettingsType) => useWrite<{ ProfileId: number, TitleIds: number[] }, { Changed: number }>(
    type, body => call(`${base(type)}/Titles`, { method: 'PUT', body })
);

export const useNamingPreview = (type: SettingsType) => useMutation({
    mutationFn: (body: unknown) => call<Record<string, string>>(`${base(type)}/Naming/Preview`, { method: 'POST', body })
});

/** Copia modificabile di cio' che si e' letto, un campo per volta. */
export const useDraft = <T extends object>(initial: T) => {
    const [ draft, setDraft ] = useState(initial);
    const setField = useCallback((name: string, value: unknown) => setDraft(current => ({ ...current, [name]: value })), []);
    return { draft, setDraft, setField };
};
