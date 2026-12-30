import React, { type FC } from 'react';

const range = (count: number) => Array.from({ length: count }, (_, i) => i);

export const CardPlaceholders: FC<{ count: number }> = ({ count }) => (
    <>{range(count).map(i => <div key={i} className='seerrCard seerrPlaceholder' />)}</>
);

export const TilePlaceholders: FC<{ count: number }> = ({ count }) => (
    <>{range(count).map(i => <div key={i} className='seerrTile seerrPlaceholder' />)}</>
);
