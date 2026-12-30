import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React from 'react';

import globalize from 'lib/globalize';

import TelegramChatForm from '../../../modern/features/catalog/components/TelegramChatForm';
import { useTelegramUsers } from '../../../modern/features/catalog/telegram';
import SettingsPanel from '../mediaSettings/SettingsPanel';

/** Le chat dei singoli utenti: ognuno puo' anche scegliere la sua da «Le mie richieste». */
const TelegramUsers = () => {
    const { data: users, error } = useTelegramUsers();

    return (
        <Stack spacing={2}>
            <Typography variant='h2'>{globalize.translate('JellyfishTelegramUsers')}</Typography>
            <Typography color='text.secondary'>{globalize.translate('JellyfishTelegramUsersHelp')}</Typography>
            {error && <Alert severity='error'>{error.message}</Alert>}
            <Box>
                {users?.map(user => (
                    <SettingsPanel key={user.UserId} name={user.Name} note={user.Chat ? globalize.translate('JellyfishTelegramHasChat') : undefined}>
                        <TelegramChatForm
                            path={`Telegram/Users/${encodeURIComponent(user.UserId)}`}
                            chat={user.Chat}
                            choices={user.Choices}
                            help={globalize.translate('JellyfishTelegramUserHelp')}
                        />
                    </SettingsPanel>
                ))}
            </Box>
        </Stack>
    );
};

export default TelegramUsers;
