// Disposizione adattata da Seerr 3.5.2 (src/components/MovieDetails e TvDetails). MIT License, Copyright (c) 2020 sct: vedi ../features/catalog/discover/LICENSE.seerr.
import AccountCircle from '@mui/icons-material/AccountCircle';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import LinearProgress from '@mui/material/LinearProgress';
import React, { type FC, useCallback, useEffect, useState } from 'react';
import { Link, Navigate, useSearchParams } from 'react-router-dom';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';
import datetime from 'scripts/datetime';

import ReleaseList from '../features/catalog/components/ReleaseList';
import SeasonList from '../features/catalog/components/SeasonList';
import { isRequestable, problemLabel, stateLabel } from '../features/catalog/components/stateLabel';
import { companyUrl, genreUrl } from '../features/catalog/discover/links';
import RequestsShell from '../features/catalog/discover/RequestsShell';
import Row from '../features/catalog/discover/Row';
import TitleRow from '../features/catalog/discover/TitleRow';
import WatchButton from '../features/catalog/discover/WatchButton';
import { useCapabilities, useCatalogTitle, useRequestTitle, useTitleDetails } from '../features/catalog/hooks';
import { regionName } from '../features/catalog/names';
import type { CatalogCapabilities, CatalogTitle, TitleDetails, TitleRef, TitleType } from '../features/catalog/types';

const MAX_COMPANIES = 4;

interface LinksProps {
    type: TitleType;
    items: { id: number, name: string }[];
    toUrl: typeof genreUrl;
}

const Links: FC<LinksProps> = ({ type, items, toUrl }) => (
    <>
        {items.map((item, i) => (
            <React.Fragment key={item.id}>
                {i > 0 && ', '}
                <Link to={toUrl(type, item)}>{item.name}</Link>
            </React.Fragment>
        ))}
    </>
);

const Facts: FC<{ type: TitleType, details: TitleDetails }> = ({ type, details }) => {
    const isSeries = type === 'series';
    const facts: [string, React.ReactNode][] = [
        [ 'JellyfishFactScore', details.score && `${details.score.toLocaleString(globalize.getCurrentDateTimeLocale())} / 10` ],
        // Solo il giorno: a mezzanotte UTC, in America sarebbe quello prima
        [ 'JellyfishFactReleased', details.date && datetime.toLocaleDateString(new Date(`${details.date}T12:00:00`)) ],
        [ 'JellyfishFactRuntime', details.runtime && `${details.runtime} min` ],
        [ 'JellyfishFactRating', details.rating ],
        [ isSeries ? 'JellyfishFactCreators' : 'JellyfishFactAuthors', details.authors.join(', ') ],
        [ 'Genres', details.genres.length > 0 && <Links type={type} items={details.genres} toUrl={genreUrl} /> ],
        [
            isSeries ? 'JellyfishNetworks' : 'JellyfishStudios',
            details.companies.length > 0 && <Links type={type} items={details.companies.slice(0, MAX_COMPANIES)} toUrl={companyUrl} />
        ]
    ];

    return (
        <dl className='seerrFacts'>
            {details.streaming.length > 0 && (
                <div className='seerrStreaming'>
                    <dt>{globalize.translate('JellyfishStreaming', regionName(details.streamingRegion))}</dt>
                    <dd>
                        {details.streaming.map(service => (
                            service.imageUrl ? <img key={service.id} src={service.imageUrl} alt={service.name} title={service.name} /> : <span key={service.id}>{service.name}</span>
                        ))}
                        <small>{globalize.translate('JellyfishJustWatch')}</small>
                    </dd>
                </div>
            )}
            {facts.filter(([ , value ]) => value).map(([ label, value ]) => (
                <div key={label}><dt>{globalize.translate(label)}</dt><dd>{value}</dd></div>
            ))}
        </dl>
    );
};

interface PartProps {
    title: CatalogTitle;
    details?: TitleDetails | null;
    capabilities?: CatalogCapabilities;
}

interface HeaderProps extends PartProps {
    isBusy: boolean;
    onRequest: () => void;
}

const Header: FC<HeaderProps> = ({ title, details, capabilities, isBusy, onRequest }) => {
    const [ failedPoster, setFailedPoster ] = useState<string>();
    const poster = details?.posterUrl ?? title.posterUrl;
    const onPosterError = useCallback(() => setFailedPoster(poster), [ poster ]);
    const year = details?.year || title.year;
    const canRequest = capabilities?.canRequest && !title.isPending && isRequestable(title, capabilities.canManage);

    return (
        <div className='seerrMedia-header'>
            {poster && poster !== failedPoster && <img className='seerrMedia-poster' src={poster} alt='' onError={onPosterError} />}
            <div className='seerrMedia-title'>
                <span className={`seerrStatus seerrStatus-${title.isPending ? 'pending' : title.state}`}>{stateLabel(title)}</span>
                <h1>{details?.title || title.title}{year ? ` (${year})` : ''}</h1>
                {details && (
                    <p>
                        {[ details.rating, details.runtime && `${details.runtime} min`, details.genres.map(genre => genre.name).join(', ') ]
                            .filter(Boolean).join(' | ')}
                    </p>
                )}
            </div>
            <div className='seerrMedia-actions'>
                {title.itemId && (
                    <Button variant='contained' component={Link} to={`/details?id=${title.itemId}`}>
                        {globalize.translate('JellyfishOpenInLibrary')}
                    </Button>
                )}
                <WatchButton title={title} hasText />
                {canRequest && (
                    <Button variant='contained' onClick={onRequest} disabled={isBusy}>
                        {globalize.translate(title.type === 'series' ? 'JellyfishRequestSeries' : 'JellyfishRequest')}
                    </Button>
                )}
            </div>
        </div>
    );
};

/** Perche' non va avanti, e per chi gestisce dove intervenire. */
const Problem: FC<PartProps> = ({ title, capabilities }) => {
    if (!title.problem) return null;
    // Una ricerca senza risultati si ripete da sola
    const isStuck = title.problem !== 'search';

    return (
        <Alert
            severity='warning'
            sx={{ marginTop: 2 }}
            action={isStuck && capabilities?.canManage && (
                <Button color='inherit' size='small' component={Link} to='/dashboard/downloads'>
                    {globalize.translate('JellyfishDownloads')}
                </Button>
            )}
        >
            {problemLabel(title.problem)}
            {isStuck && !capabilities?.canManage && ` ${globalize.translate('JellyfishProblemAdmin')}`}
        </Alert>
    );
};

/** Cast e titoli vicini a questo, da TMDB. */
const Extras: FC<{ type: TitleType, details: TitleDetails }> = ({ type, details }) => (
    <>
        {details.cast.length > 0 && (
            <Row title={globalize.translate('HeaderCastAndCrew')}>
                {details.cast.map(person => (
                    <div key={`${person.name}-${person.role}`} className='seerrPerson'>
                        {person.imageUrl ? <img src={person.imageUrl} alt='' loading='lazy' /> : <AccountCircle aria-hidden />}
                        <b>{person.name}</b>
                        <span>{person.role}</span>
                    </div>
                ))}
            </Row>
        )}
        <TitleRow
            title={globalize.translate('JellyfishRecommended')}
            list={type === 'series' ? 'series-recommended' : 'movies-recommended'}
            id={details.tmdbId}
        />
        <TitleRow
            title={globalize.translate('JellyfishSimilar')}
            list={type === 'series' ? 'series-similar' : 'movies-similar'}
            id={details.tmdbId}
        />
    </>
);

/**
 * Scheda di un titolo non ancora in libreria, con l'aspetto di quella di Seerr. Stato, stagioni e richieste
 * vengono dal catalogo; sfondo, cast e titoli simili da TMDB, e se non risponde la scheda resta senza.
 * Quando un film arriva in libreria si passa alla scheda di Jellyfin. Una serie arriva a pezzi:
 * chi sta guardando gli episodi non viene spostato, trova il pulsante per aprirla.
 */
const TitlePage = ({ type, id }: TitleRef) => {
    const isSeries = type === 'series';
    const { data: capabilities, isPending: isCapabilitiesPending } = useCapabilities();
    const { data: title, isPending, error } = useCatalogTitle({ type, id });
    const { data: details } = useTitleDetails({ type, id });
    const request = useRequestTitle({ type, id });
    const [ isFollowing, setIsFollowing ] = useState(false);

    useEffect(() => {
        if (isSeries && title && !title.itemId) setIsFollowing(true);
    }, [ isSeries, title ]);

    const onRequest = useCallback(() => request.mutate({}), [ request ]);

    if (title?.itemId && !isFollowing) return <Navigate replace to={`/details?id=${title.itemId}`} />;
    if (capabilities && !(isSeries ? capabilities.series : capabilities.movies)) return <Navigate replace to='/home' />;
    if (isPending || isCapabilitiesPending) return <Loading />;

    return (
        <RequestsShell id='catalogTitlePage' title={details?.title || title?.title}>
            {title && details?.backdropUrl && <div className='seerrBackdrop'><img src={details.backdropUrl} alt='' /></div>}
            {(error || request.error) && (
                <Alert severity='error' sx={{ marginTop: 2 }}>{(request.error || error)?.message}</Alert>
            )}
            {!title ? (
                !error && <Alert severity='warning' sx={{ marginTop: 2 }}>{globalize.translate('JellyfishTitleNotFound')}</Alert>
            ) : (
                <>
                    <Header title={title} details={details} capabilities={capabilities} isBusy={request.isPending} onRequest={onRequest} />

                    {request.isSuccess && title.isPending && (
                        <Alert role='status' severity='info' sx={{ marginTop: 2 }}>{globalize.translate('JellyfishRequestSent')}</Alert>
                    )}

                    <Problem title={title} capabilities={capabilities} />

                    {title.state === 'downloading' && (
                        <LinearProgress
                            variant='determinate'
                            value={title.progress ?? 0}
                            aria-label={stateLabel(title)}
                            sx={{ marginTop: 2 }}
                        />
                    )}

                    <div className='seerrMedia-body'>
                        <div>
                            {details?.tagline && <p className='seerrMedia-tagline'>{details.tagline}</p>}
                            <h2>{globalize.translate('JellyfishOverview')}</h2>
                            <p className='overview'>{details?.overview || title.overview || globalize.translate('JellyfishNoOverview')}</p>
                            {isSeries && (
                                <SeasonList
                                    title={title}
                                    canRequest={Boolean(capabilities?.canRequest)}
                                    canManage={Boolean(capabilities?.canManage)}
                                />
                            )}
                            {!isSeries && capabilities?.canManage && title.state !== 'available' && <ReleaseList title={title} />}
                        </div>
                        {details && <Facts type={type} details={details} />}
                    </div>

                    {details && <Extras type={type} details={details} />}
                </>
            )}
        </RequestsShell>
    );
};

/** Un'altra serie o film e' un'altra scheda: la chiave azzera lo stato della precedente. */
export const Component = () => {
    const [ searchParams ] = useSearchParams();
    const tvdbId = Number(searchParams.get('tvdbId'));
    const title: TitleRef = tvdbId ?
        { type: 'series', id: tvdbId } :
        { type: 'movie', id: Number(searchParams.get('tmdbId')) };

    if (!Number.isInteger(title.id) || title.id <= 0) {
        return (
            <RequestsShell id='catalogTitlePage'>
                <Alert severity='warning' sx={{ marginTop: 2 }}>{globalize.translate('JellyfishTitleNotFound')}</Alert>
            </RequestsShell>
        );
    }

    return <TitlePage key={`${title.type}-${title.id}`} {...title} />;
};

Component.displayName = 'CatalogTitlePage';
