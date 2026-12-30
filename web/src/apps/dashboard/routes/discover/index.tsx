import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React from 'react';
import { Navigate } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import Page from 'components/Page';
import globalize from 'lib/globalize';

import { catalogClient } from '../../../modern/features/catalog';
import { useCapabilities } from '../../../modern/features/catalog/hooks';
import RegionSettings from '../../features/discover/RegionSettings';
import RowSettings from '../../features/discover/RowSettings';

export const Component = () => {
    const { data: capabilities } = useCapabilities();

    if (!capabilities) return <Loading />;
    if (catalogClient.isDemo || (!capabilities.movies && !capabilities.series)) return <Navigate replace to='/dashboard' />;

    return (
        <Page id='discoverAdminPage' title={globalize.translate('JellyfishDiscover')} className='mainAnimatedPage type-interior'>
            <Box className='content-primary'>
                <Stack spacing={4}>
                    <Stack spacing={1}>
                        <Typography variant='h1'>{globalize.translate('JellyfishDiscover')}</Typography>
                        <Typography color='text.secondary'>{globalize.translate('JellyfishDiscoverHelp')}</Typography>
                    </Stack>
                    <RegionSettings />
                    <RowSettings />
                </Stack>
            </Box>
        </Page>
    );
};

Component.displayName = 'DiscoverAdminPage';
