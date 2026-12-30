import Alert from '@mui/material/Alert';
import React, { type FC } from 'react';

import { useDiscoverGenres } from '../hooks';
import type { TitleType } from '../types';
import { TilePlaceholders } from './Placeholders';
import { GenreTile } from './Tiles';

const GenreGrid: FC<{ type: TitleType }> = ({ type }) => {
    const { data, isPending, error } = useDiscoverGenres(type);

    return (
        <>
            {error && <Alert severity='error'>{error.message}</Alert>}
            <div className='seerrGrid seerrGrid-wide'>
                {isPending && <TilePlaceholders count={12} />}
                {data?.map(genre => <GenreTile key={genre.id} type={type} genre={genre} />)}
            </div>
        </>
    );
};

export default GenreGrid;
