import Star from '@mui/icons-material/Star';
import StarBorder from '@mui/icons-material/StarBorder';
import Button from '@mui/material/Button';
import React, { type FC, useCallback } from 'react';

import toast from 'components/toast/toast';
import globalize from 'lib/globalize';

import { useIsWatched, useWatch } from '../hooks';
import type { CatalogTitle } from '../types';

interface WatchButtonProps {
    title: CatalogTitle;
    /** Nella scheda e' un pulsante con il testo, sulle locandine un segno. */
    hasText?: boolean;
}

/** Mette il titolo nella lista di chi guarda, o lo toglie. */
const WatchButton: FC<WatchButtonProps> = ({ title, hasText }) => {
    const isWatched = useIsWatched(title);
    const { mutate: watch, isPending } = useWatch(title);
    const onClick = useCallback(() => watch(!isWatched, { onError: error => toast(error.message) }), [ isWatched, watch ]);

    if (isWatched === undefined) return null;

    const label = globalize.translate(isWatched ? 'JellyfishWatchlistRemove' : 'JellyfishWatchlistAdd');
    const icon = isWatched ? <Star aria-hidden /> : <StarBorder aria-hidden />;

    if (hasText) {
        return <Button variant='outlined' startIcon={icon} onClick={onClick} disabled={isPending}>{label}</Button>;
    }

    return (
        <button type='button' className='seerrWatch' onClick={onClick} disabled={isPending} aria-pressed={isWatched} aria-label={`${globalize.translate('JellyfishWatchlist')}: ${title.title}`} title={label}>
            {icon}
        </button>
    );
};

export default WatchButton;
