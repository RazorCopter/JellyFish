import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import LinearProgress from '@mui/material/LinearProgress';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useState } from 'react';

import ConfirmDialog from 'components/ConfirmDialog';
import globalize from 'lib/globalize';

import { problemLabel } from '../../../modern/features/catalog/components/stateLabel';
import { useRemoveDownload } from '../../../modern/features/catalog/hooks';
import type { CatalogDownload } from '../../../modern/features/catalog/types';

const code = (prefix: string, number: number) => prefix + String(number).padStart(2, '0');

/** Es. "Titolo · S02E01, E02 · WEBDL-1080p · 40%" */
const describe = ({ title, season, episodes, quality, progress }: CatalogDownload) => [
    title,
    season === undefined ? null : code('S', season) + (episodes ?? []).map(n => code('E', n)).join(', '),
    quality,
    `${progress}%`
].filter(Boolean).join(' · ');

/** Un download; se si e' fermato, il motivo e le due vie d'uscita. Entrambe cancellano dei file: si chiede conferma. */
const DownloadItem: FC<{ download: CatalogDownload }> = ({ download }) => {
    const { type, downloadId, title, problem, details, progress } = download;
    const [ isRetry, setIsRetry ] = useState(false);
    const [ isAsking, setIsAsking ] = useState(false);
    const remove = useRemoveDownload();

    const askRetry = useCallback(() => {
        setIsRetry(true);
        setIsAsking(true);
    }, []);
    const askRemove = useCallback(() => {
        setIsRetry(false);
        setIsAsking(true);
    }, []);
    const onCancel = useCallback(() => setIsAsking(false), []);
    const onConfirm = useCallback(() => {
        setIsAsking(false);
        remove.mutate({ type, downloadId, isRetry });
    }, [ remove, type, downloadId, isRetry ]);

    const action = globalize.translate(isRetry ? 'JellyfishDownloadRetry' : 'JellyfishDownloadRemove');

    return (
        <ListItem disableGutters divider>
            <ListItemText
                disableTypography
                primary={<Typography sx={{ overflowWrap: 'anywhere' }}>{describe(download)}</Typography>}
                secondary={problem ? (
                    <Stack spacing={1} sx={{ marginTop: 1 }}>
                        <Alert severity='warning' sx={{ overflowWrap: 'anywhere' }}>
                            {problemLabel(problem)}
                            {problem === 'import' && ` ${globalize.translate('JellyfishProblemImportHelp')}`}
                            {details.map(detail => <Typography key={detail} variant='body2'>{detail}</Typography>)}
                        </Alert>
                        {remove.error && <Alert severity='error'>{remove.error.message}</Alert>}
                        <Stack direction='row' spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
                            <Button
                                size='small'
                                variant='contained'
                                onClick={askRetry}
                                disabled={remove.isPending}
                                aria-label={`${globalize.translate('JellyfishDownloadRetry')}: ${title}`}
                            >
                                {globalize.translate('JellyfishDownloadRetry')}
                            </Button>
                            <Button
                                size='small'
                                variant='outlined'
                                onClick={askRemove}
                                disabled={remove.isPending}
                                aria-label={`${globalize.translate('JellyfishDownloadRemove')}: ${title}`}
                            >
                                {globalize.translate('JellyfishDownloadRemove')}
                            </Button>
                        </Stack>
                    </Stack>
                ) : (
                    <LinearProgress variant='determinate' value={progress} aria-label={title} />
                )}
            />
            <ConfirmDialog
                open={isAsking}
                title={action}
                text={globalize.translate(isRetry ? 'JellyfishDownloadRetryHelp' : 'JellyfishDownloadRemoveHelp', title)}
                confirmButtonText={action}
                confirmButtonColor='error'
                onCancel={onCancel}
                onConfirm={onConfirm}
            />
        </ListItem>
    );
};

export default DownloadItem;
