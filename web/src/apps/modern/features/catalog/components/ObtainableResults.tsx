import Alert from '@mui/material/Alert';
import React, { type FC } from 'react';
import { Link } from 'react-router-dom';

import globalize from 'lib/globalize';

import { useCapabilities, useCatalogSearch } from '../hooks';
import type { CatalogTitle, TitleType } from '../types';
import DemoNotice from './DemoNotice';
import { stateLabel } from './stateLabel';

const describe = (title: CatalogTitle) => [
    title.year || null,
    title.type === 'series' ? globalize.translate('Series') : null,
    stateLabel(title)
].filter(Boolean).join(' · ');

interface ObtainableResultsProps {
    query: string;
    /** Solo film o solo serie, se la ricerca parte da una libreria di quel tipo. */
    type?: TitleType;
}

/**
 * Titoli non ancora in libreria, sotto i risultati di Jellyfin e con le stesse schede
 * (classi di cardbuilder), cosi' la ricerca resta una sola.
 */
const ObtainableResults: FC<ObtainableResultsProps> = ({ query, type }) => {
    const { data: capabilities } = useCapabilities();
    const { data, error } = useCatalogSearch(query, Boolean(capabilities?.movies || capabilities?.series));
    const titles = data?.filter(title => !type || title.type === type);

    if (error) {
        return (
            <div className='verticalSection padded-left padded-right'>
                <Alert severity='error'>{error.message}</Alert>
            </div>
        );
    }

    if (!titles?.length) return null;

    return (
        <div className='verticalSection padded-left padded-right padded-bottom-page'>
            <h2 className='sectionTitle sectionTitle-cards'>
                {globalize.translate('JellyfishHeaderNotInLibrary')}
            </h2>
            <DemoNotice />
            <div className='itemsContainer vertical-wrap'>
                {titles.map(title => (
                    <div key={`${title.type}-${title.id}`} className='card overflowPortraitCard card-hoverable'>
                        <div className='cardBox'>
                            <div className='cardScalable'>
                                <div className='cardPadder cardPadder-overflowPortrait' />
                                <Link
                                    to={`/title?${title.type === 'series' ? 'tvdbId' : 'tmdbId'}=${title.id}`}
                                    className='cardContent cardImageContainer defaultCardBackground defaultCardBackground1'
                                    aria-label={`${title.title}, ${describe(title)}`}
                                    style={title.posterUrl ? { backgroundImage: `url("${title.posterUrl}")` } : undefined}
                                >
                                    {!title.posterUrl && <div className='cardText cardDefaultText'>{title.title}</div>}
                                </Link>
                            </div>
                            <div className='cardText cardTextCentered cardText-first'>{title.title}</div>
                            <div className='cardText cardTextCentered cardText-secondary'>
                                {describe(title)}
                            </div>
                        </div>
                    </div>
                ))}
            </div>
        </div>
    );
};

export default ObtainableResults;
