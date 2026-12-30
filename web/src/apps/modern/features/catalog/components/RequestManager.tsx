import Alert from '@mui/material/Alert';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { useMemo } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import { useApproveRequest, useDeclineRequest, useDeleteRequest, useRequests } from '../hooks';
import RequestList, { type RequestAction } from './RequestList';

/** Richieste di tutti: da approvare e ultime decise. Nella sezione Richieste e nel pannello di controllo. */
const RequestManager = () => {
    const { data: pending, isPending: isLoading, error } = useRequests(true);
    const { data: decided } = useRequests(false);
    const approve = useApproveRequest();
    const decline = useDeclineRequest();
    const remove = useDeleteRequest();

    const pendingActions = useMemo<RequestAction[]>(() => [
        { label: globalize.translate('JellyfishRequestApprove'), variant: 'contained', color: 'success', onClick: approve.mutate },
        { label: globalize.translate('JellyfishRequestDecline'), variant: 'contained', color: 'error', onClick: decline.mutate }
    ], [ approve.mutate, decline.mutate ]);
    const decidedActions = useMemo<RequestAction[]>(() => [
        {
            label: globalize.translate('JellyfishRequestApprove'),
            isAvailable: ({ status }) => status === 'declined',
            onClick: approve.mutate
        },
        { label: globalize.translate('JellyfishRequestRemove'), variant: 'text', onClick: remove.mutate }
    ], [ approve.mutate, remove.mutate ]);

    if (isLoading) return <Loading />;

    const isBusy = approve.isPending || decline.isPending || remove.isPending;
    const failure = approve.error || decline.error || remove.error || error;

    return (
        <Stack spacing={4}>
            {failure && <Alert severity='error'>{failure.message}</Alert>}
            <div>
                <Typography variant='h2' sx={{ marginBottom: 2 }}>{globalize.translate('JellyfishHeaderPendingRequests')}</Typography>
                {pending?.length ?
                    <RequestList requests={pending} actions={pendingActions} isBusy={isBusy} /> :
                    <Typography>{globalize.translate('JellyfishNoPendingRequests')}</Typography>}
            </div>
            {decided && decided.length > 0 && (
                <div>
                    <Typography variant='h2' sx={{ marginBottom: 2 }}>{globalize.translate('JellyfishHeaderDecidedRequests')}</Typography>
                    <RequestList requests={decided} actions={decidedActions} isBusy={isBusy} />
                </div>
            )}
        </Stack>
    );
};

export default RequestManager;
