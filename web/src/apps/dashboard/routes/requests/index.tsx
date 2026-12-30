import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React from 'react';
import { Navigate } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import Page from 'components/Page';
import globalize from 'lib/globalize';

import RequestManager from '../../../modern/features/catalog/components/RequestManager';
import { useCapabilities } from '../../../modern/features/catalog/hooks';
import RequestPolicySettings from '../../features/catalog/RequestPolicySettings';

export const Component = () => {
    const { data: capabilities } = useCapabilities();

    if (capabilities && !capabilities.requests) return <Navigate replace to='/dashboard' />;
    if (!capabilities) return <Loading />;

    return (
        <Page
            id='requestsAdminPage'
            title={globalize.translate('JellyfishRequests')}
            className='mainAnimatedPage type-interior'
        >
            <Box className='content-primary'>
                <Stack spacing={4}>
                    <Typography variant='h1'>{globalize.translate('JellyfishRequests')}</Typography>
                    <RequestManager />
                    <RequestPolicySettings />
                </Stack>
            </Box>
        </Page>
    );
};

Component.displayName = 'RequestsAdminPage';
