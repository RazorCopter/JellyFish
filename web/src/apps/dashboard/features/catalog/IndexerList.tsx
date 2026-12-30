import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useState } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';
import { getDisplayDateTime } from 'scripts/datetime';

import { useCapabilities, useIndexers } from '../../../modern/features/catalog/hooks';
import type { CatalogIndexer } from '../../../modern/features/catalog/types';
import AddSourceDialog from './AddSourceDialog';
import SourceActions from './SourceActions';
import SourceProblemText from './SourceProblemText';

const IndexerItem: FC<{ indexer: CatalogIndexer }> = ({ indexer: { id, name, isEnabled, suspendedUntil, usesFlareSolverr, problem } }) => (
    <ListItem disableGutters divider>
        <ListItemText
            disableTypography
            primary={<Typography sx={{ overflowWrap: 'anywhere' }}>{name}</Typography>}
            secondary={(
                <Stack direction='row' spacing={1} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center', marginTop: 1 }}>
                    <Chip
                        size='small'
                        color={isEnabled ? 'success' : 'default'}
                        label={globalize.translate(isEnabled ? 'JellyfishIndexerOn' : 'JellyfishIndexerOff')}
                    />
                    <Typography variant='body2' color='text.secondary'>
                        {globalize.translate(usesFlareSolverr ? 'JellyfishIndexerAntiBot' : 'JellyfishIndexerNoAntiBot')}
                    </Typography>
                    {/* Una fonte spenta non si usa comunque: la sospensione confonderebbe */}
                    {isEnabled && (suspendedUntil || problem) && (
                        <Alert severity='warning' sx={{ width: '100%' }}>
                            {suspendedUntil && globalize.translate('JellyfishIndexerSuspended', getDisplayDateTime(suspendedUntil))}
                            {problem && <SourceProblemText problem={problem} />}
                        </Alert>
                    )}
                    <SourceActions source={id} name={name} isEnabled={isEnabled} isSuspended={isEnabled && Boolean(suspendedUntil)} />
                </Stack>
            )}
        />
    </ListItem>
);

/** Le fonti configurate, con i comandi di ognuna. */
const IndexerList = () => {
    const { data: capabilities } = useCapabilities();
    const { data: indexers, error, isLoading } = useIndexers();
    const [ isAdding, setIsAdding ] = useState(false);
    const openAdd = useCallback(() => setIsAdding(true), []);
    const closeAdd = useCallback(() => setIsAdding(false), []);

    return (
        <Stack spacing={2}>
            <Stack direction='row' spacing={2} sx={{ alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap' }}>
                <Typography variant='h2'>{globalize.translate('JellyfishHeaderIndexers')}</Typography>
                {capabilities?.tracker && (
                    <Button variant='contained' onClick={openAdd}>
                        {globalize.translate('JellyfishAddCatalogSource')}
                    </Button>
                )}
            </Stack>
            {isLoading && <Loading />}
            {error && <Alert severity='error'>{error.message}</Alert>}
            {!capabilities?.tracker && <Alert severity='info'>{globalize.translate('JellyfishErrorModuleOff')}</Alert>}
            {Boolean(indexers?.length) && (
                <List disablePadding>
                    {indexers?.map(indexer => <IndexerItem key={indexer.id} indexer={indexer} />)}
                </List>
            )}
            {!error && indexers?.length === 0 && <Typography>{globalize.translate('JellyfishNoIndexers')}</Typography>}
            {isAdding && <AddSourceDialog onClose={closeAdd} />}
        </Stack>
    );
};

export default IndexerList;
