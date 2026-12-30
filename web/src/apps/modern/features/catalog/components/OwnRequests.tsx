import Alert from '@mui/material/Alert';
import Typography from '@mui/material/Typography';
import React, { useMemo } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import { useDeleteRequest, useOwnRequests } from '../hooks';
import type { CatalogRequest, RequestQuota } from '../types';
import RequestList, { type RequestAction } from './RequestList';

const isWaiting = ({ status }: CatalogRequest) => status === 'pending';
const isDeclined = ({ status }: CatalogRequest) => status === 'declined';

const describeQuota = (key: string, quota?: RequestQuota) => (
    quota ? globalize.translate(key, quota.used, quota.limit, quota.days) : null
);

/** Le richieste di chi guarda, dall'attesa a quando il titolo e' in libreria. */
const OwnRequests = () => {
    const { data, isPending, error } = useOwnRequests(true);
    const { mutate: remove, isPending: isRemoving, error: removeError } = useDeleteRequest();

    const actions = useMemo<RequestAction[]>(() => [
        { label: globalize.translate('JellyfishRequestWithdraw'), isAvailable: isWaiting, onClick: remove },
        { label: globalize.translate('JellyfishRequestRemove'), variant: 'text', isAvailable: isDeclined, onClick: remove }
    ], [ remove ]);

    if (isPending) return <Loading />;

    const quota = [
        describeQuota('JellyfishQuotaMovies', data?.movies),
        describeQuota('JellyfishQuotaSeasons', data?.seasons)
    ].filter(Boolean).join(' · ');

    return (
        <>
            {quota && <Typography color='text.secondary' sx={{ marginBottom: 2 }}>{quota}</Typography>}
            {(removeError || error) && <Alert severity='error' sx={{ marginBottom: 2 }}>{(removeError || error)?.message}</Alert>}
            {data?.items.length === 0 && <Typography>{globalize.translate('JellyfishNoRequests')}</Typography>}
            {data && data.items.length > 0 && (
                <RequestList requests={data.items} actions={actions} isBusy={isRemoving} />
            )}
        </>
    );
};

export default OwnRequests;
