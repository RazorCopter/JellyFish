import React from 'react';

import globalize from 'lib/globalize';

import { RequestItem } from '../components/RequestList';
import { useCapabilities, useOwnRequests, useRequests } from '../hooks';
import { viewUrl } from './links';
import Row from './Row';

const MAX_REQUESTS = 20;

/** Ultime richieste: di tutti per chi le gestisce, altrimenti le proprie. Senza richieste non c'e'. */
const RequestRow = () => {
    const { data: capabilities } = useCapabilities();
    const canManage = Boolean(capabilities?.canManage);
    const { data: own } = useOwnRequests(Boolean(capabilities) && !canManage);
    const { data: pending } = useRequests(true);
    const { data: decided } = useRequests(false);
    const requests = (canManage ? [ ...(pending ?? []), ...(decided ?? []) ] : own?.items ?? [])
        .sort((a, b) => b.createdAt.localeCompare(a.createdAt))
        .slice(0, MAX_REQUESTS);

    if (!requests.length) return null;

    const cards = requests.map(entry => <div key={entry.requestId} className='seerrRequest'><RequestItem request={entry} /></div>);

    return (
        <Row title={globalize.translate('JellyfishRecentRequests')} url={viewUrl(canManage ? 'manage' : 'mine')}>
            {cards}
        </Row>
    );
};

export default RequestRow;
