import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import React, { useCallback } from 'react';

import globalize from 'lib/globalize';

import { useWatchlist } from '../hooks';

/** Senza la lista non si sa quali titoli segnare: le stelle non ci sono, e qui si dice perche'. */
const WatchlistNotice = () => {
    const { data, isError, refetch } = useWatchlist(false);
    const onRetry = useCallback(() => {
        refetch().catch(() => undefined);
    }, [ refetch ]);

    if (data || !isError) return null;

    return (
        <Alert
            severity='warning'
            sx={{ marginBottom: 2 }}
            action={<Button variant='text' color='inherit' onClick={onRetry}>{globalize.translate('Retry')}</Button>}
        >
            {globalize.translate('JellyfishWatchlistDown')}
        </Alert>
    );
};

export default WatchlistNotice;
