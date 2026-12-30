import ExpandMore from '@mui/icons-material/ExpandMore';
import Accordion from '@mui/material/Accordion';
import AccordionDetails from '@mui/material/AccordionDetails';
import AccordionSummary from '@mui/material/AccordionSummary';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import LinearProgress from '@mui/material/LinearProgress';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useState } from 'react';

import globalize from 'lib/globalize';
import datetime from 'scripts/datetime';

import { useRequestTitle } from '../hooks';
import type { CatalogEpisode, CatalogSeason, CatalogTitle, DownloadProblem, EpisodeScope, TitleRef, TitleState } from '../types';
import ReleaseResults from './ReleaseResults';
import { seasonName } from './seasonName';
import { isRequestable, problemLabel, stateLabel } from './stateLabel';

const TRANSITION = { transition: { unmountOnExit: true } };

interface Permissions {
    canRequest: boolean;
    canManage: boolean;
}

interface ScopeActionsProps extends Permissions {
    title: TitleRef;
    scope: EpisodeScope;
    /** Nome della stagione o dell'episodio, per chi usa un lettore di schermo. */
    name: string;
    state: TitleState;
    problem?: DownloadProblem;
    itemId?: string;
    /** Gia' richiesta dall'utente, da approvare. */
    isPending?: boolean;
}

/** Richiesta e versioni di una stagione o di un episodio; per chi non puo' farlo resta solo l'apertura. */
const ScopeActions: FC<ScopeActionsProps> = ({ title, scope, name, state, problem, itemId, isPending, canRequest, canManage }) => {
    const [ isOpen, setIsOpen ] = useState(false);
    const request = useRequestTitle(title);

    const onRequest = useCallback(() => request.mutate(scope), [ request, scope ]);
    const onToggle = useCallback(() => setIsOpen(value => !value), []);

    return (
        <>
            <Stack direction='row' spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
                {itemId && (
                    <Button
                        size='small'
                        variant='outlined'
                        href={`#/details?id=${itemId}`}
                        aria-label={`${globalize.translate('JellyfishOpen')}: ${name}`}
                    >
                        {globalize.translate('JellyfishOpen')}
                    </Button>
                )}
                {canRequest && !isPending && isRequestable({ state, problem }, canManage) && (
                    <Button
                        size='small'
                        variant='contained'
                        onClick={onRequest}
                        disabled={request.isPending}
                        aria-label={`${globalize.translate('JellyfishRequest')}: ${name}`}
                    >
                        {globalize.translate('JellyfishRequest')}
                    </Button>
                )}
                {canManage && (
                    <Button
                        size='small'
                        variant='outlined'
                        onClick={onToggle}
                        aria-expanded={isOpen}
                        aria-label={`${globalize.translate('JellyfishVersions')}: ${name}`}
                    >
                        {globalize.translate('JellyfishVersions')}
                    </Button>
                )}
            </Stack>
            {request.error && <Alert severity='error'>{request.error.message}</Alert>}
            {isOpen && <Box sx={{ width: '100%' }}><ReleaseResults title={title} scope={scope} /></Box>}
        </>
    );
};

interface EpisodeRowProps extends Permissions {
    title: TitleRef;
    season: number;
    episode: CatalogEpisode;
}

const EpisodeRow: FC<EpisodeRowProps> = ({ title, season, episode, ...permissions }) => {
    const name = `${episode.number}. ${episode.title}`;
    const date = episode.airDate && datetime.toLocaleDateString(new Date(episode.airDate));

    return (
        <Box component='li' sx={{ paddingY: 1.5, borderTop: 1, borderColor: 'divider' }}>
            <Stack direction='row' spacing={2} useFlexGap sx={{ flexWrap: 'wrap', alignItems: 'center' }}>
                <Box sx={{ flex: '1 1 14rem', minWidth: 0 }}>
                    <Typography sx={{ overflowWrap: 'anywhere' }}>{name}</Typography>
                    <Typography variant='body2' color='text.secondary'>
                        {[ date, stateLabel(episode), problemLabel(episode.problem) ].filter(Boolean).join(' · ')}
                    </Typography>
                    {episode.state === 'downloading' && (
                        <LinearProgress variant='determinate' value={episode.progress ?? 0} aria-label={`${name}: ${stateLabel(episode)}`} />
                    )}
                </Box>
                <ScopeActions
                    title={title}
                    scope={{ season, episode: episode.number }}
                    name={`${seasonName(season)}, ${name}`}
                    state={episode.state}
                    problem={episode.problem}
                    itemId={episode.itemId}
                    {...permissions}
                />
            </Stack>
        </Box>
    );
};

interface SeasonPanelProps extends Permissions {
    title: TitleRef;
    season: CatalogSeason;
    isInitiallyOpen: boolean;
}

const SeasonPanel: FC<SeasonPanelProps> = ({ title, season, isInitiallyOpen, canRequest, canManage }) => (
    <Accordion defaultExpanded={isInitiallyOpen} slotProps={TRANSITION}>
        <AccordionSummary expandIcon={<ExpandMore />}>
            <Typography>{seasonName(season.number)} · {stateLabel(season)}</Typography>
        </AccordionSummary>
        <AccordionDetails>
            <ScopeActions
                title={title}
                scope={{ season: season.number }}
                name={seasonName(season.number)}
                state={season.state}
                problem={season.problem}
                isPending={season.isPending}
                canRequest={canRequest}
                canManage={canManage}
            />
            <Box component='ul' sx={{ listStyle: 'none', padding: 0, marginY: 1 }}>
                {season.episodes.map(episode => (
                    <EpisodeRow
                        key={episode.number}
                        title={title}
                        season={season.number}
                        episode={episode}
                        // Un utente chiede stagioni intere: il singolo episodio e' una scelta di chi gestisce
                        canRequest={canRequest && canManage}
                        canManage={canManage}
                    />
                ))}
            </Box>
        </AccordionDetails>
    </Accordion>
);

/**
 * Stagioni ed episodi di una serie, con lo stato di ciascuno. Usato nella scheda del catalogo e in quella
 * di Jellyfin, dove e' fuori dal router: collegamenti semplici, niente `Link`.
 */
const SeasonList: FC<Permissions & { title: CatalogTitle }> = ({ title, ...permissions }) => {
    // Gli speciali in fondo, come nel resto dell'interfaccia
    const seasons = [ ...(title.seasons ?? []) ].sort((a, b) => (a.number || Infinity) - (b.number || Infinity));

    if (!seasons.length) return null;

    return (
        <div className='verticalSection catalogSeasons'>
            <h2 className='sectionTitle'>{globalize.translate('JellyfishHeaderEpisodes')}</h2>
            {seasons.map(season => (
                <SeasonPanel
                    key={season.number}
                    title={title}
                    season={season}
                    isInitiallyOpen={seasons.length === 1}
                    {...permissions}
                />
            ))}
        </div>
    );
};

export default SeasonList;
