import Link from '@mui/material/Link';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import Typography from '@mui/material/Typography';
import React from 'react';

import Page from 'components/Page';
import { useSystemInfo } from 'hooks/useSystemInfo';
import globalize from 'lib/globalize';

/** Crediti: nomi originali e licenze dei progetti da cui deriva Jellyfish. */
const CREDITS = [
    { name: 'Jellyfin (server)', license: 'GPL-2.0', url: 'https://github.com/jellyfin/jellyfin' },
    { name: 'Jellyfin Web 12.4', license: 'GPL-2.0-or-later', url: 'https://github.com/jellyfin/jellyfin-web', note: 'JellyfishModified' },
    { name: 'Radarr', license: 'GPL-3.0', url: 'https://github.com/Radarr/Radarr' },
    { name: 'Sonarr', license: 'GPL-3.0', url: 'https://github.com/Sonarr/Sonarr' },
    { name: 'Prowlarr', license: 'GPL-3.0', url: 'https://github.com/Prowlarr/Prowlarr' },
    { name: 'Seerr 3.5.2', license: 'MIT, Copyright (c) 2020 sct', url: 'https://github.com/seerr-team/seerr', note: 'JellyfishSeerrNotice' },
    { name: 'TMDB', license: 'API', url: 'https://www.themoviedb.org', note: 'JellyfishTmdbNotice' },
    { name: 'qBittorrent', license: 'GPL-2.0-or-later', url: 'https://github.com/qbittorrent/qBittorrent' },
    { name: 'Byparr', license: 'GPL-3.0', url: 'https://github.com/ThePhaseless/Byparr' }
];

/** Avviso da riportare con le parti riprese: lo stesso di features/catalog/discover/LICENSE.seerr. */
const SEERR_LICENSE = `MIT License

Copyright (c) 2020 sct

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.`;

export const Component = () => {
    const { data: systemInfo } = useSystemInfo();

    return (
        <Page
            id='aboutPage'
            title={globalize.translate('JellyfishAbout')}
            className='mainAnimatedPage libraryPage noSecondaryNavPage'
        >
            <div className='padded-left padded-right padded-top padded-bottom-page readOnlyContent'>
                <Typography variant='h1' gutterBottom>Jellyfish</Typography>
                <Typography gutterBottom>{globalize.translate('JellyfishAboutText')}</Typography>
                <Typography gutterBottom>
                    {globalize.translate('JellyfishServerVersion')}: {systemInfo?.Version}
                </Typography>
                <Typography gutterBottom>{globalize.translate('JellyfishAboutLicense')}</Typography>
                <h2 className='sectionTitle'>{globalize.translate('JellyfishCredits')}</h2>
                <List>
                    {CREDITS.map(({ name, license, url, note }) => (
                        <ListItem key={name} disableGutters divider>
                            <ListItemText
                                primary={<Link href={url} target='_blank' rel='noopener noreferrer'>{name}</Link>}
                                secondary={note ? `${license} · ${globalize.translate(note)}` : license}
                            />
                        </ListItem>
                    ))}
                </List>
                <details>
                    <summary>Seerr: MIT License</summary>
                    <Typography component='pre' variant='body2' sx={{ whiteSpace: 'pre-wrap' }}>{SEERR_LICENSE}</Typography>
                </details>
            </div>
        </Page>
    );
};

Component.displayName = 'AboutPage';
