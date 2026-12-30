// Disposizione adattata da Seerr 3.5.2 (src/components/RequestList/RequestItem). MIT License, Copyright (c) 2020 sct: vedi ../discover/LICENSE.seerr.
import Movie from '@mui/icons-material/Movie';
import Tv from '@mui/icons-material/Tv';
import Button, { type ButtonProps } from '@mui/material/Button';
import LinearProgress from '@mui/material/LinearProgress';
import React, { type FC, type PropsWithChildren, useCallback, useState } from 'react';
import { Link } from 'react-router-dom';

import globalize from 'lib/globalize';
import datetime from 'scripts/datetime';

import { titleUrl } from '../discover/links';
import type { CatalogRequest } from '../types';
import { scopeName } from './seasonName';
import { problemLabel, requestLabel } from './stateLabel';

import '../discover/discover.scss';

export interface RequestAction {
    label: string;
    variant?: ButtonProps['variant'];
    color?: ButtonProps['color'];
    isAvailable?: (request: CatalogRequest) => boolean;
    onClick: (requestId: number) => void;
}

const ActionButton: FC<{ action: RequestAction, request: CatalogRequest, isBusy: boolean }> = ({ action, request, isBusy }) => {
    const { onClick } = action;
    const { requestId } = request;
    const handleClick = useCallback(() => onClick(requestId), [ onClick, requestId ]);

    return (
        <Button
            size='small'
            variant={action.variant ?? 'outlined'}
            color={action.color}
            onClick={handleClick}
            disabled={isBusy}
            aria-label={[ `${action.label}: ${request.title}`, scopeName(request), request.userName ].filter(Boolean).join(', ')}
        >
            {action.label}
        </Button>
    );
};

const Poster: FC<{ request: CatalogRequest }> = ({ request }) => {
    const [ failed, setFailed ] = useState<string>();
    const onError = useCallback(() => setFailed(request.posterUrl), [ request.posterUrl ]);

    if (request.posterUrl && failed !== request.posterUrl) return <img src={request.posterUrl} alt='' loading='lazy' onError={onError} />;
    return request.type === 'series' ? <Tv aria-hidden /> : <Movie aria-hidden />;
};

/** Colore dell'etichetta: la decisione finche' manca, poi lo stato del titolo. */
const statusOf = ({ status, state }: CatalogRequest) => {
    if (status !== 'approved') return status;
    return state && state !== 'missing' ? state : 'approved';
};

const describeOrigin = ({ userName, createdAt }: CatalogRequest) => {
    const date = datetime.toLocaleDateString(new Date(createdAt));
    return userName ? globalize.translate('JellyfishRequestedBy', userName, date) : globalize.translate('JellyfishRequestedOn', date);
};

/** Una richiesta; i pulsanti, se ci sono, vanno in fondo. */
export const RequestItem: FC<PropsWithChildren<{ request: CatalogRequest }>> = ({ request, children }) => (
    <>
        {request.backdropUrl && (
            <div className='seerrRequest-backdrop'><img src={request.backdropUrl} alt='' loading='lazy' /></div>
        )}
        {/* Lo stesso collegamento e' nel titolo: qui sarebbe un doppione per chi usa la tastiera */}
        <Link className='seerrRequest-poster' to={titleUrl(request)} tabIndex={-1} aria-hidden>
            <Poster request={request} />
        </Link>
        <div className='seerrRequest-info'>
            {request.year > 0 && <div className='seerrRequest-year'>{request.year}</div>}
            <Link className='seerrRequest-name' to={titleUrl(request)}>{request.title}</Link>
            {scopeName(request) && <span className='seerrRequest-scope'>{scopeName(request)}</span>}
        </div>
        <div className='seerrRequest-state'>
            <span className={`seerrStatus seerrStatus-${statusOf(request)}`}>{requestLabel(request)}</span>
            {request.problem && <div>{problemLabel(request.problem)}</div>}
            <div>{describeOrigin(request)}</div>
            {request.state === 'downloading' && (
                <LinearProgress variant='determinate' value={request.progress ?? 0} aria-label={`${request.title}: ${requestLabel(request)}`} sx={{ marginTop: 1 }} />
            )}
        </div>
        {children}
    </>
);

interface RequestListProps {
    requests: CatalogRequest[];
    actions: RequestAction[];
    /** Una decisione e' in corso: niente doppi clic. */
    isBusy: boolean;
}

/** Elenco di richieste, uguale per chi chiede e per chi approva. */
const RequestList: FC<RequestListProps> = ({ requests, actions, isBusy }) => (
    <ul className='catalogRequests seerrRequests' data-theme='dark'>
        {requests.map(request => (
            <li key={request.requestId} className='seerrRequest'>
                <RequestItem request={request}>
                    <div className='seerrRequest-actions'>
                        {actions.filter(action => action.isAvailable?.(request) ?? true).map(action => (
                            <ActionButton key={action.label} action={action} request={request} isBusy={isBusy} />
                        ))}
                    </div>
                </RequestItem>
            </li>
        ))}
    </ul>
);

export default RequestList;
