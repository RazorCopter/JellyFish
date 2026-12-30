import Button from '@mui/material/Button';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback } from 'react';

import globalize from 'lib/globalize';

import { catalogClient } from '..';
import { useDownloadRelease, useReleases } from '../hooks';
import type { CatalogRelease, EpisodeScope, TitleRef } from '../types';

const NO_SCOPE: EpisodeScope = {};

const formatSize = (bytes: number) => `${(bytes / 1e9).toFixed(1)} GB`;

interface ReleaseRowProps {
    release: CatalogRelease;
    isSending: boolean;
    onDownload: (id: string) => void;
}

const ReleaseRow: FC<ReleaseRowProps> = ({ release, isSending, onDownload }) => {
    const onClick = useCallback(() => onDownload(release.id), [ release.id, onDownload ]);

    return (
        <ListItem
            divider
            secondaryAction={
                <Button
                    onClick={onClick}
                    disabled={!release.approved || isSending}
                    aria-label={`${globalize.translate('Download')}: ${release.title}`}
                >
                    {globalize.translate('Download')}
                </Button>
            }
        >
            <ListItemText
                primary={release.title}
                secondary={[ release.quality, formatSize(release.size), ...release.rejections ].join(' · ')}
                sx={{ paddingRight: 8, overflowWrap: 'anywhere' }}
            />
        </ListItem>
    );
};

interface ReleaseResultsProps {
    title: TitleRef;
    scope?: EpisodeScope;
}

/** Versioni trovate. Va montato solo su richiesta dell'utente: interroga subito i tracker. */
const ReleaseResults: FC<ReleaseResultsProps> = ({ title, scope = NO_SCOPE }) => {
    const { data: releases, isFetching, error } = useReleases(title, scope, true);
    const download = useDownloadRelease(title);

    return (
        <>
            {isFetching && <Typography role='status'>{globalize.translate('JellyfishSearching')}</Typography>}
            {(error || download.error) && (
                <Typography role='status' color='error'>{(download.error || error)?.message}</Typography>
            )}
            {download.isSuccess && (
                <Typography role='status'>
                    {globalize.translate(catalogClient.isDemo ? 'JellyfishDemoDownloadStarted' : 'JellyfishDownloadStarted')}
                </Typography>
            )}
            {releases && !releases.length && <Typography role='status'>{globalize.translate('JellyfishNoVersions')}</Typography>}
            {releases && releases.length > 0 && (
                <List>
                    {releases.map(release => (
                        <ReleaseRow
                            key={release.id}
                            release={release}
                            isSending={download.isPending}
                            onDownload={download.mutate}
                        />
                    ))}
                </List>
            )}
        </>
    );
};

export default ReleaseResults;
