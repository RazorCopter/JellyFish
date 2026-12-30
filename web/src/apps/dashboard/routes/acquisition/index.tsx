import Box from '@mui/material/Box';
import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { useCallback } from 'react';
import { Navigate } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import Page from 'components/Page';
import globalize from 'lib/globalize';

import DemoNotice from '../../../modern/features/catalog/components/DemoNotice';
import { useCapabilities, useSaveIndexer } from '../../../modern/features/catalog/hooks';
import FlareSolverrSection from '../../features/catalog/FlareSolverrSection';
import IndexerList from '../../features/catalog/IndexerList';
import SettingsForm from '../../features/catalog/SettingsForm';

export const Component = () => {
    const { data: capabilities } = useCapabilities();
    const { mutateAsync: saveIndexer } = useSaveIndexer();

    const onSaveIndexer = useCallback((data: FormData) => saveIndexer({
        name: String(data.get('name')),
        url: String(data.get('url')),
        apiKey: String(data.get('apiKey')),
        useFlareSolverr: data.get('useFlareSolverr') === 'on'
    }), [ saveIndexer ]);

    if (!capabilities) return <Loading />;
    if (!capabilities.movies && !capabilities.series && !capabilities.tracker) return <Navigate replace to='/dashboard' />;

    return (
        <Page
            id='acquisitionPage'
            title={globalize.translate('JellyfishAcquisition')}
            className='mainAnimatedPage type-interior'
        >
            <Box className='content-primary'>
                <Stack spacing={4}>
                    <Typography variant='h1'>{globalize.translate('JellyfishAcquisition')}</Typography>
                    <DemoNotice />
                    <IndexerList />
                    <SettingsForm title={globalize.translate('JellyfishHeaderSources')} onSave={onSaveIndexer}>
                        <TextField name='name' label={globalize.translate('LabelName')} required />
                        <TextField name='url' type='url' label={globalize.translate('JellyfishLabelAddress')} required />
                        <TextField name='apiKey' type='password' autoComplete='off' label={globalize.translate('JellyfishLabelApiKey')} required />
                        <FormControlLabel
                            control={<Checkbox name='useFlareSolverr' />}
                            label={globalize.translate('JellyfishUseAntiBot')}
                        />
                    </SettingsForm>
                    <FlareSolverrSection />
                </Stack>
            </Box>
        </Page>
    );
};

Component.displayName = 'AcquisitionPage';
