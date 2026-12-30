import Checkbox from '@mui/material/Checkbox';
import FormControl from '@mui/material/FormControl';
import FormControlLabel from '@mui/material/FormControlLabel';
import FormGroup from '@mui/material/FormGroup';
import FormLabel from '@mui/material/FormLabel';
import TextField from '@mui/material/TextField';
import React, { type ChangeEvent, type FC, useCallback } from 'react';

import globalize from 'lib/globalize';

import { EVENT_LABELS, type TelegramChat } from '../telegram';

export type ChatDraft = Pick<TelegramChat, 'ChatId' | 'ThreadId' | 'Silent' | 'Events'>;

interface TelegramFieldsProps {
    chat: ChatDraft;
    choices: string[];
    onChange: (change: Partial<ChatDraft>) => void;
    chatHelp: string;
}

/** Dove e cosa: uguale per la chat di sistema e per quella di un utente. */
const TelegramFields: FC<TelegramFieldsProps> = ({ chat, choices, onChange, chatHelp }) => {
    const onText = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange({ [e.target.name]: e.target.value }), [ onChange ]);
    const onSilent = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange({ Silent: e.target.checked }), [ onChange ]);
    const onEvent = useCallback((e: ChangeEvent<HTMLInputElement>) => {
        const { name, checked } = e.target;
        onChange({ Events: checked ? [ ...chat.Events, name ] : chat.Events.filter(event => event !== name) });
    }, [ chat.Events, onChange ]);

    return (
        <>
            <TextField name='ChatId' label={globalize.translate('JellyfishTelegramChat')} value={chat.ChatId ?? ''} onChange={onText} helperText={chatHelp} autoComplete='off' fullWidth />
            <TextField
                name='ThreadId'
                label={globalize.translate('JellyfishTelegramThread')}
                value={chat.ThreadId ?? ''}
                onChange={onText}
                helperText={globalize.translate('JellyfishTelegramThreadHelp')}
                autoComplete='off'
                fullWidth
            />
            <FormControlLabel control={<Checkbox name='Silent' checked={chat.Silent} onChange={onSilent} />} label={globalize.translate('JellyfishTelegramSilent')} />
            <FormControl component='fieldset'>
                <FormLabel component='legend'>{globalize.translate('JellyfishTelegramEvents')}</FormLabel>
                <FormGroup>
                    {choices.map(event => (
                        <FormControlLabel
                            key={event}
                            control={<Checkbox name={event} checked={chat.Events.includes(event)} onChange={onEvent} />}
                            label={globalize.translate(EVENT_LABELS[event])}
                        />
                    ))}
                </FormGroup>
            </FormControl>
        </>
    );
};

export default TelegramFields;
