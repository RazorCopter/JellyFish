import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

import { call } from './httpCatalogClient';
import { CATALOG_KEY } from './queryKey';

/** Notifiche Telegram (ADR 0010), come arrivano dal server. Il token non torna mai: si sa solo se c'e'. */
export interface TelegramSettings {
    Enabled: boolean;
    HasToken?: boolean;
    /** Solo verso il server; vuoto = resta quello salvato. */
    Token?: string;
    BotName?: string | null;
    ChatId?: string | null;
    ThreadId?: string | null;
    Silent: boolean;
    WithPoster: boolean;
    Events: string[];
    LinkUrl?: string | null;
}

export interface TelegramChat {
    /** Vuoto = nessun messaggio. */
    ChatId?: string | null;
    ThreadId?: string | null;
    Silent: boolean;
    Events: string[];
}

interface WithChoices {
    Chat?: TelegramChat | null;
    /** Gli eventi che si possono scegliere. */
    Choices: string[];
}

export interface TelegramUser extends WithChoices {
    UserId: string;
    Name: string;
}

export interface OwnTelegram extends WithChoices {
    Enabled: boolean;
    BotName?: string | null;
}

export const EVENT_LABELS: Record<string, string> = {
    pending: 'JellyfishEventPending',
    autoapproved: 'JellyfishEventAutoApproved',
    approved: 'JellyfishEventApproved',
    declined: 'JellyfishEventDeclined',
    available: 'JellyfishEventAvailable',
    failed: 'JellyfishEventFailed'
};

const BASE = '/Jellyfish/Notifications';
const KEY = [ CATALOG_KEY, 'Notifications' ];

const useRead = <T>(path: string, enabled = true) => useQuery({
    queryKey: [ ...KEY, path ],
    queryFn: () => call<T>(`${BASE}/${path}`),
    enabled,
    // I moduli partono da questi valori: vanno letti di nuovo a ogni apertura della pagina
    gcTime: 0
});

export const useTelegram = () => useRead<TelegramSettings>('Telegram');
export const useTelegramUsers = () => useRead<TelegramUser[]>('Telegram/Users');
export const useOwnTelegram = () => useRead<OwnTelegram>('Mine');

export const useSaveTelegram = <T>(path: string) => {
    const queryClient = useQueryClient();
    return useMutation({
        mutationFn: (body: T) => call(`${BASE}/${path}`, { method: 'PUT', body }),
        // Il corpo puo' portare il token del bot: non resta in cache
        gcTime: 0,
        onSuccess: () => queryClient.invalidateQueries({ queryKey: KEY })
    });
};

/** Manda un messaggio di prova; il motivo di un rifiuto e' nell'errore. */
export const useTestTelegram = (path: string) => useMutation({
    mutationFn: (body?: unknown) => call(`${BASE}/${path}/Test`, { method: 'POST', body }),
    gcTime: 0
});
