import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React from 'react';
import { Navigate } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import Page from 'components/Page';
import globalize from 'lib/globalize';

import { useCapabilities } from '../../../modern/features/catalog/hooks';
import TelegramSettings from '../../features/notifications/TelegramSettings';
import TelegramUsers from '../../features/notifications/TelegramUsers';

export const Component = () => {
    const { data: capabilities } = useCapabilities();

    if (capabilities && !capabilities.requests) return <Navigate replace to='/dashboard' />;
    if (!capabilities) return <Loading />;

    return (
        <Page id='notificationsAdminPage' title={globalize.translate('JellyfishNotifications')} className='mainAnimatedPage type-interior'>
            <Box className='content-primary'>
                <Stack spacing={4}>
                    <Stack spacing={1}>
                        <Typography variant='h1'>{globalize.translate('JellyfishNotifications')}</Typography>
                        <Typography color='text.secondary'>{globalize.translate('JellyfishNotificationsHelp')}</Typography>
                    </Stack>
                    <TelegramSettings />
                    <TelegramUsers />
                </Stack>
            </Box>
        </Page>
    );
};

Component.displayName = 'NotificationsAdminPage';
