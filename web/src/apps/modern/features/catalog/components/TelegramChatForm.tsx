import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, type FormEvent, useCallback } from 'react';

import globalize from 'lib/globalize';

import { type TelegramChat, useSaveTelegram, useTestTelegram } from '../telegram';
import { useSyncedDraft } from '../useSyncedDraft';
import TelegramFields, { type ChatDraft } from './TelegramFields';

interface TelegramChatFormProps {
    /** Rotta a cui salvare. */
    path: string;
    chat?: TelegramChat | null;
    choices: string[];
    help: string;
    /** Solo la propria: la prova va alla chat salvata. */
    canTest?: boolean;
}

/** Il server toglie gli spazi e tiene gli eventi in un ordine suo. */
const content = ({ ChatId, ThreadId, Silent, Events }: ChatDraft) => JSON.stringify([ ChatId?.trim() || '', ThreadId?.trim() || '', Silent, [ ...Events ].sort((a, b) => a.localeCompare(b)) ]);
const isSame = (a: ChatDraft, b: ChatDraft) => content(a) === content(b);

/** Chat di un utente. Senza chat salvata sono gia' scelti tutti gli eventi. */
const TelegramChatForm: FC<TelegramChatFormProps> = ({ path, chat, choices, help, canTest }) => {
    const { draft, setDraft, isChanged, markSent } = useSyncedDraft<ChatDraft>(chat ?? { Silent: false, Events: choices }, isSame);
    const save = useSaveTelegram<ChatDraft>(path);
    const test = useTestTelegram(path);
    const onChange = useCallback((change: Partial<ChatDraft>) => setDraft(current => ({ ...current, ...change })), [ setDraft ]);
    const onSubmit = useCallback((e: FormEvent) => {
        e.preventDefault();
        test.reset();
        markSent();
        save.mutate(draft);
    }, [ draft, markSent, save, test ]);
    const onTest = useCallback(() => {
        save.reset();
        test.mutate(undefined);
    }, [ save, test ]);
    const error = save.error ?? test.error;

    return (
        <form onSubmit={onSubmit}>
            <Stack spacing={2}>
                <TelegramFields chat={draft} choices={choices} onChange={onChange} chatHelp={help} />
                {error && <Alert role='status' severity='error'>{error.message}</Alert>}
                {(save.isSuccess || test.isSuccess) && (
                    <Alert role='status' severity='success'>{globalize.translate(test.isSuccess ? 'JellyfishTelegramTestSent' : 'SettingsSaved')}</Alert>
                )}
                <Stack direction='row' spacing={2}>
                    <Button type='submit' disabled={save.isPending}>{globalize.translate('Save')}</Button>
                    {canTest && chat?.ChatId && <Button variant='outlined' onClick={onTest} disabled={test.isPending || isChanged}>{globalize.translate('JellyfishTelegramTest')}</Button>}
                </Stack>
                {canTest && chat?.ChatId && isChanged && (
                    <Typography variant='body2' color='text.secondary'>{globalize.translate('JellyfishTelegramTestSaved')}</Typography>
                )}
            </Stack>
        </form>
    );
};

export default TelegramChatForm;
