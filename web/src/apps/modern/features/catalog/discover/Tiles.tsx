// Adattato da Seerr 3.5.2 (src/components/GenreCard e CompanyCard). MIT License, Copyright (c) 2020 sct: vedi LICENSE.seerr.
import React, { type FC, useCallback, useState } from 'react';
import { Link } from 'react-router-dom';

import type { DiscoverCompany, DiscoverGenre, TitleType } from '../types';
import { companyUrl, genreUrl } from './links';

export const GenreTile: FC<{ type: TitleType, genre: DiscoverGenre }> = ({ type, genre }) => (
    <Link className='seerrTile seerrTile-genre' to={genreUrl(type, genre)} style={{ backgroundColor: genre.color }}>
        {genre.imageUrl && <img src={genre.imageUrl} alt='' loading='lazy' />}
        <span>{genre.name}</span>
    </Link>
);

export const CompanyTile: FC<{ type: TitleType, company: DiscoverCompany }> = ({ type, company }) => {
    const [ hasImage, setHasImage ] = useState(Boolean(company.imageUrl));
    const onImageError = useCallback(() => setHasImage(false), []);

    return (
        <Link className='seerrTile seerrTile-company' to={companyUrl(type, company)}>
            {hasImage ?
                <img src={company.imageUrl} alt={company.name} loading='lazy' onError={onImageError} /> :
                <span>{company.name}</span>}
        </Link>
    );
};
