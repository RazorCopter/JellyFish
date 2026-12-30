import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type ChangeEvent, type FC, type FormEvent, useCallback, useState } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import TelegramFields from '../../../modern/features/catalog/components/TelegramFields';
import { EVENT_LABELS, type TelegramSettings as Settings, useSaveTelegram, useTelegram, useTestTelegram } from '../../../modern/features/catalog/telegram';

const EVENTS = Object.keys(EVENT_LABELS);

const SettingsForm: FC<{ settings: Settings }> = ({ settings }) => {
    // Il token salvato non arriva mai fin qui
    const [ draft, setDraft ] = useState<Settings>({ ...settings, Token: '' });
    const save = useSaveTelegram<Settings>('Telegram');
    const test = useTestTelegram('Telegram');
    // L'esito sta a parte: la mutazione si azzera, per non tenere il token nella sua cache
    const [ isSaved, setSaved ] = useState(false);
    const onChange = useCallback((change: Partial<Settings>) => setDraft(current => ({ ...current, ...change })), []);
    const onText = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange({ [e.target.name]: e.target.value }), [ onChange ]);
    const onCheck = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange({ [e.target.name]: e.target.checked }), [ onChange ]);
    const onSubmit = useCallback((e: FormEvent) => {
        e.preventDefault();
        test.reset();
        setSaved(false);
        save.mutate(draft, {
            onSuccess: () => {
                // Vuoto = il server tiene quello salvato. Uno scritto nel frattempo resta
                setDraft(current => current.Token === draft.Token ? { ...current, Token: '' } : current);
                setSaved(true);
                save.reset();
            }
        });
    }, [ draft, save, test ]);
    const onTest = useCallback(() => {
        save.reset();
        setSaved(false);
        test.mutate(draft);
    }, [ draft, save, test ]);
    const error = save.error ?? test.error;

    return (
        <form onSubmit={onSubmit}>
            <Stack spacing={2}>
                <Typography variant='h2'>Telegram</Typography>
                <FormControlLabel control={<Checkbox name='Enabled' checked={draft.Enabled} onChange={onCheck} />} label={globalize.translate('JellyfishTelegramEnabled')} />
                <TextField
                    name='Token'
                    type='password'
                    label={globalize.translate('JellyfishTelegramToken')}
                    value={draft.Token}
                    onChange={onText}
                    helperText={globalize.translate(settings.HasToken ? 'JellyfishTelegramTokenKeep' : 'JellyfishTelegramTokenHelp')}
                    autoComplete='new-password'
                    fullWidth
                />
                <TextField name='BotName' label={globalize.translate('JellyfishTelegramBot')} value={draft.BotName ?? ''} onChange={onText} helperText={globalize.translate('JellyfishTelegramBotHelp')} autoComplete='off' fullWidth />
                <TelegramFields chat={draft} choices={EVENTS} onChange={onChange} chatHelp={globalize.translate('JellyfishTelegramChatHelp')} />
                <FormControlLabel control={<Checkbox name='WithPoster' checked={draft.WithPoster} onChange={onCheck} />} label={globalize.translate('JellyfishTelegramPoster')} />
                <TextField name='LinkUrl' type='url' label={globalize.translate('JellyfishTelegramLink')} value={draft.LinkUrl ?? ''} onChange={onText} helperText={globalize.translate('JellyfishTelegramLinkHelp')} fullWidth />
                {error && <Alert role='status' severity='error'>{error.message}</Alert>}
                {(isSaved || test.isSuccess) && (
                    <Alert role='status' severity='success'>{globalize.translate(test.isSuccess ? 'JellyfishTelegramTestSent' : 'SettingsSaved')}</Alert>
                )}
                <Stack direction='row' spacing={2}>
                    <Button type='submit' size='large' disabled={save.isPending}>{globalize.translate('Save')}</Button>
                    <Button variant='outlined' size='large' onClick={onTest} disabled={test.isPending}>{globalize.translate('JellyfishTelegramTest')}</Button>
                </Stack>
            </Stack>
        </form>
    );
};

const TelegramSettings = () => {
    const { data, error } = useTelegram();

    // Una rilettura fallita non toglie il modulo: porterebbe via le modifiche
    if (error && !data) return <Alert severity='error'>{error.message}</Alert>;
    return data ? <SettingsForm settings={data} /> : <Loading />;
};

export default TelegramSettings;
