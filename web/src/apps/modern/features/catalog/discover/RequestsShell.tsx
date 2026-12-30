import AutoAwesome from '@mui/icons-material/AutoAwesome';
import Inbox from '@mui/icons-material/Inbox';
import Schedule from '@mui/icons-material/Schedule';
import React, { type FC, type PropsWithChildren, useEffect } from 'react';
import { Link } from 'react-router-dom';

import Page from 'components/Page';
import globalize from 'lib/globalize';

import DemoNotice from '../components/DemoNotice';
import { useCapabilities, useRequests } from '../hooks';
import { type RequestsView, viewUrl } from './links';
import SearchBox from './SearchBox';
import { useScrollMemory } from './useScrollMemory';
import WatchlistNotice from './WatchlistNotice';

import './discover.scss';

interface RequestsShellProps {
    id: string;
    title?: string;
    /** Voce del menu da evidenziare. */
    view?: RequestsView;
}

/** Cornice comune della sezione Richieste: menu a lato (in alto sul telefono) e ricerca, come in Seerr. */
const RequestsShell: FC<PropsWithChildren<RequestsShellProps>> = ({ id, title, view, children }) => {
    const { data: capabilities } = useCapabilities();
    const { data: pending } = useRequests(true);
    useScrollMemory();

    // Page lo imposta solo alla prima apertura: qui la pagina resta e cambia il contenuto
    useEffect(() => {
        if (title) document.title = title;
    }, [ title ]);

    const items = [
        { view: 'discover' as const, label: 'JellyfishDiscover', icon: AutoAwesome, isShown: true, count: 0 },
        { view: 'mine' as const, label: 'JellyfishMyRequests', icon: Schedule, isShown: capabilities?.requests, count: 0 },
        { view: 'manage' as const, label: 'JellyfishManageRequests', icon: Inbox, isShown: capabilities?.requests && capabilities.canManage, count: pending?.length ?? 0 }
    ];

    return (
        <Page id={id} title={title} className='mainAnimatedPage libraryPage noSecondaryNavPage'>
            {/* I colori sono quelli di Seerr con ogni tema: anche i componenti dentro devono essere scuri */}
            <div className='seerr' data-theme='dark'>
                <nav className='seerrNav' aria-label={globalize.translate('JellyfishRequests')}>
                    {items.filter(item => item.isShown).map(({ view: target, label, icon: ItemIcon, count }) => (
                        <Link key={target} to={viewUrl(target)} aria-current={target === view ? 'page' : undefined}>
                            <ItemIcon aria-hidden />
                            {globalize.translate(label)}
                            {count > 0 && <span className='seerrNav-count'>{count}</span>}
                        </Link>
                    ))}
                </nav>
                <div className='seerrMain'>
                    <SearchBox />
                    <DemoNotice />
                    <WatchlistNotice />
                    {children}
                </div>
            </div>
        </Page>
    );
};

export default RequestsShell;
