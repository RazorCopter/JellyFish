import Box from '@mui/material/Box';
import Stack from '@mui/material/Stack';
import ToggleButton from '@mui/material/ToggleButton';
import ToggleButtonGroup from '@mui/material/ToggleButtonGroup';
import Typography from '@mui/material/Typography';
import React, { type FC, type MouseEvent, useCallback } from 'react';
import { Navigate, useSearchParams } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import Page from 'components/Page';
import globalize from 'lib/globalize';

import { catalogClient } from '../../../modern/features/catalog';
import { useCapabilities } from '../../../modern/features/catalog/hooks';
import type { SettingsType } from './types';

interface SettingsPageProps {
    id: string;
    title: string;
    help: string;
    content: FC<{ type: SettingsType }>;
}

/** Film e serie hanno impostazioni separate: si sceglie in alto, e la scelta resta nell'indirizzo. */
const SettingsPage: FC<SettingsPageProps> = ({ id, title, help, content: Content }) => {
    const { data: capabilities } = useCapabilities();
    const [ params, setParams ] = useSearchParams();
    const onType = useCallback((_: MouseEvent, value: SettingsType | null) => {
        if (value) setParams({ type: value }, { replace: true });
    }, [ setParams ]);

    if (!capabilities) return <Loading />;
    if (catalogClient.isDemo || (!capabilities.movies && !capabilities.series)) return <Navigate replace to='/dashboard' />;

    const hasBoth = capabilities.movies && capabilities.series;
    const only = capabilities.movies ? 'movie' : 'series';
    const chosen = params.get('type') === 'series' ? 'series' : 'movie';
    const type = hasBoth ? chosen : only;

    return (
        <Page id={id} title={globalize.translate(title)} className='mainAnimatedPage type-interior'>
            <Box className='content-primary'>
                <Stack spacing={4}>
                    <Stack spacing={1}>
                        <Typography variant='h1'>{globalize.translate(title)}</Typography>
                        <Typography color='text.secondary'>{globalize.translate(help)}</Typography>
                    </Stack>
                    {hasBoth && (
                        <ToggleButtonGroup exclusive color='primary' value={type} onChange={onType} aria-label={globalize.translate(title)}>
                            <ToggleButton value='movie'>{globalize.translate('Movies')}</ToggleButton>
                            <ToggleButton value='series'>{globalize.translate('Shows')}</ToggleButton>
                        </ToggleButtonGroup>
                    )}
                    <Content key={type} type={type} />
                </Stack>
            </Box>
        </Page>
    );
};

export default SettingsPage;
