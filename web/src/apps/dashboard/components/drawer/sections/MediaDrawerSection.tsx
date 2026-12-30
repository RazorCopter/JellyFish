import AutoAwesome from '@mui/icons-material/AutoAwesome';
import Download from '@mui/icons-material/Download';
import DriveFileRenameOutline from '@mui/icons-material/DriveFileRenameOutline';
import HighQuality from '@mui/icons-material/HighQuality';
import Info from '@mui/icons-material/Info';
import NotificationsActive from '@mui/icons-material/NotificationsActive';
import PlaylistAddCheck from '@mui/icons-material/PlaylistAddCheck';
import Straighten from '@mui/icons-material/Straighten';
import TravelExplore from '@mui/icons-material/TravelExplore';
import Tune from '@mui/icons-material/Tune';
import Badge from '@mui/material/Badge';
import List from '@mui/material/List';
import ListItemIcon from '@mui/material/ListItemIcon';
import ListItemText from '@mui/material/ListItemText';
import ListSubheader from '@mui/material/ListSubheader';
import React from 'react';

import ListItemLink from 'components/ListItemLink';
import globalize from 'lib/globalize';

import { catalogClient } from '../../../../modern/features/catalog';
import { useCapabilities, useRequests } from '../../../../modern/features/catalog/hooks';

const SETTINGS = [
    { path: 'discover', icon: <AutoAwesome />, label: 'JellyfishDiscover' },
    { path: 'quality', icon: <HighQuality />, label: 'JellyfishQuality' },
    { path: 'formats', icon: <Tune />, label: 'JellyfishFormats' },
    { path: 'filenames', icon: <DriveFileRenameOutline />, label: 'JellyfishFiles' },
    { path: 'sizes', icon: <Straighten />, label: 'JellyfishSizes' }
];

/** Gestione dei contenuti per compito. I moduli spenti non lasciano voci. */
const MediaDrawerSection = () => {
    const { data: capabilities } = useCapabilities();
    const { data: requests } = useRequests(true);
    const hasDownloads = Boolean(capabilities?.movies || capabilities?.series);
    const hasAcquisition = Boolean(hasDownloads || capabilities?.tracker);

    return (
        <List
            aria-labelledby={hasAcquisition ? 'media-subheader' : undefined}
            subheader={hasAcquisition ? (
                <ListSubheader component='div' id='media-subheader'>
                    {globalize.translate('JellyfishHeaderContent')}
                </ListSubheader>
            ) : undefined}
        >
            {capabilities?.requests && (
                <ListItemLink to='/dashboard/requests'>
                    <ListItemIcon>
                        <Badge badgeContent={requests?.length} color='primary'><PlaylistAddCheck /></Badge>
                    </ListItemIcon>
                    <ListItemText primary={globalize.translate('JellyfishRequests')} />
                </ListItemLink>
            )}
            {capabilities?.requests && (
                <ListItemLink to='/dashboard/notifications'>
                    <ListItemIcon><NotificationsActive /></ListItemIcon>
                    <ListItemText primary={globalize.translate('JellyfishNotifications')} />
                </ListItemLink>
            )}
            {hasAcquisition && (
                <ListItemLink to='/dashboard/acquisition'>
                    <ListItemIcon><TravelExplore /></ListItemIcon>
                    <ListItemText primary={globalize.translate('JellyfishAcquisition')} />
                </ListItemLink>
            )}
            {hasDownloads && (
                <ListItemLink to='/dashboard/downloads'>
                    <ListItemIcon><Download /></ListItemIcon>
                    <ListItemText primary={globalize.translate('JellyfishDownloads')} />
                </ListItemLink>
            )}
            {/* Non ci sono impostazioni inventate da mostrare con i dati di prova */}
            {hasDownloads && !catalogClient.isDemo && SETTINGS.map(({ path, icon, label }) => (
                <ListItemLink key={path} to={`/dashboard/${path}`}>
                    <ListItemIcon>{icon}</ListItemIcon>
                    <ListItemText primary={globalize.translate(label)} />
                </ListItemLink>
            ))}
            <ListItemLink to='/about'>
                <ListItemIcon><Info /></ListItemIcon>
                <ListItemText primary={globalize.translate('JellyfishAbout')} />
            </ListItemLink>
        </List>
    );
};

export default MediaDrawerSection;
