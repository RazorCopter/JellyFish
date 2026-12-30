import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import List from '@mui/material/List';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React from 'react';
import { Navigate } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import Page from 'components/Page';
import globalize from 'lib/globalize';

import { catalogClient } from '../../../modern/features/catalog';
import DemoNotice from '../../../modern/features/catalog/components/DemoNotice';
import { useCapabilities, useDownloadClient, useDownloads } from '../../../modern/features/catalog/hooks';
import DownloadItem from '../../features/catalog/DownloadItem';
import PathMappingFields, { readPathMappings } from '../../features/catalog/PathMappingFields';
import SettingsForm from '../../features/catalog/SettingsForm';

/** I campi di un modulo spento non ci sono: il server lascia le sue impostazioni come sono. */
const optional = (data: FormData, name: string) => (data.has(name) ? String(data.get(name)) : undefined);

const saveClient = (data: FormData) => catalogClient.saveDownloadClient({
    host: String(data.get('host')),
    port: Number(data.get('port')),
    username: String(data.get('username')),
    password: String(data.get('password')),
    category: optional(data, 'category'),
    rootFolder: optional(data, 'rootFolder'),
    seriesCategory: optional(data, 'seriesCategory'),
    seriesRootFolder: optional(data, 'seriesRootFolder'),
    pathMappings: readPathMappings(data)
});

export const Component = () => {
    const { data: capabilities } = useCapabilities();
    const { data: downloads, error } = useDownloads();
    const { data: saved, isPending: isLoadingClient } = useDownloadClient();

    if (!capabilities || ((capabilities.movies || capabilities.series) && isLoadingClient)) return <Loading />;
    if (!capabilities.movies && !capabilities.series) return <Navigate replace to='/dashboard' />;

    return (
        <Page
            id='downloadsPage'
            title={globalize.translate('JellyfishDownloads')}
            className='mainAnimatedPage type-interior'
        >
            <Box className='content-primary'>
                <Stack spacing={4}>
                    <Typography variant='h1'>{globalize.translate('JellyfishDownloads')}</Typography>
                    <DemoNotice />
                    {error && <Alert severity='error'>{error.message}</Alert>}
                    {downloads?.length ? (
                        <List>
                            {downloads.map(download => (
                                <DownloadItem key={`${download.type}-${download.downloadId}`} download={download} />
                            ))}
                        </List>
                    ) : (
                        !error && <Typography>{globalize.translate('JellyfishNoDownloads')}</Typography>
                    )}
                    <SettingsForm title={globalize.translate('JellyfishHeaderDownloadClient')} onSave={saveClient}>
                        <TextField name='host' defaultValue={saved?.host} label={globalize.translate('JellyfishLabelHost')} required />
                        <TextField name='port' type='number' defaultValue={saved?.port ?? 8080} label={globalize.translate('JellyfishLabelPort')} required />
                        <TextField name='username' defaultValue={saved?.username} autoComplete='off' label={globalize.translate('LabelUsername')} />
                        <TextField
                            name='password'
                            type='password'
                            autoComplete='new-password'
                            label={globalize.translate('LabelPassword')}
                            helperText={globalize.translate('JellyfishPasswordKeepHelp')}
                        />
                        {capabilities.movies && (
                            <>
                                <TextField name='category' defaultValue={saved?.category ?? 'film'} label={globalize.translate('JellyfishLabelCategory')} />
                                <TextField
                                    name='rootFolder'
                                    defaultValue={saved?.rootFolder}
                                    label={globalize.translate('JellyfishLabelRootFolder')}
                                    // Con due moduli se ne puo' usare uno solo; una cartella salvata non si puo' togliere
                                    required={!capabilities.series || Boolean(saved?.rootFolder)}
                                />
                            </>
                        )}
                        {capabilities.series && (
                            <>
                                <TextField name='seriesCategory' defaultValue={saved?.seriesCategory ?? 'serie'} label={globalize.translate('JellyfishLabelSeriesCategory')} />
                                <TextField
                                    name='seriesRootFolder'
                                    defaultValue={saved?.seriesRootFolder}
                                    label={globalize.translate('JellyfishLabelSeriesRootFolder')}
                                    required={!capabilities.movies || Boolean(saved?.seriesRootFolder)}
                                />
                            </>
                        )}
                        <PathMappingFields saved={saved?.pathMappings} />
                    </SettingsForm>
                </Stack>
            </Box>
        </Page>
    );
};

Component.displayName = 'DownloadsPage';
