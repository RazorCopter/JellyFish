import Alert from '@mui/material/Alert';
import React, { type FC } from 'react';

import { useCapabilities, useCatalogTitle } from '../hooks';
import type { TitleRef } from '../types';
import DemoNotice from './DemoNotice';
import ReleaseList from './ReleaseList';
import SeasonList from './SeasonList';

/** Episodi che mancano a una serie gia' in libreria, con richiesta e versioni. */
const LibrarySeries: FC<{ title: TitleRef, canRequest: boolean, canManage: boolean }> = ({ title, ...permissions }) => {
    const { data, error } = useCatalogTitle(title);

    if (error) return <Alert severity='error'>{error.message}</Alert>;

    return data ? <SeasonList title={data} {...permissions} /> : null;
};

/**
 * Versioni di un titolo gia' in libreria, dentro la scheda di Jellyfin. E' montato anche fuori
 * dal router (renderComponent): non usare qui `Link` o altri hook di navigazione.
 */
const LibraryTitleVersions: FC<TitleRef> = ({ type, id }) => {
    const { data: capabilities } = useCapabilities();
    const title = { type, id };

    if (type === 'series') {
        if (!capabilities?.series || !(capabilities.canRequest || capabilities.canManage)) return null;

        return (
            <>
                <DemoNotice />
                <LibrarySeries title={title} canRequest={capabilities.canRequest} canManage={capabilities.canManage} />
            </>
        );
    }

    if (!capabilities?.movies || !capabilities.canManage) return null;

    return (
        <>
            <DemoNotice />
            <ReleaseList title={title} />
        </>
    );
};

export default LibraryTitleVersions;
