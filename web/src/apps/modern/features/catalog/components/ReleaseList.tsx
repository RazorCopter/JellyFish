import Button from '@mui/material/Button';
import React, { type FC, useCallback, useState } from 'react';

import globalize from 'lib/globalize';

import type { TitleRef } from '../types';
import ReleaseResults from './ReleaseResults';

/** Scelta di versione e qualita' di un film. La ricerca parte solo su richiesta: interroga i tracker. */
const ReleaseList: FC<{ title: TitleRef }> = ({ title }) => {
    const [ isOpen, setIsOpen ] = useState(false);
    const open = useCallback(() => setIsOpen(true), []);

    return (
        <div className='verticalSection'>
            <h2 className='sectionTitle'>{globalize.translate('JellyfishHeaderVersions')}</h2>
            {isOpen ?
                <ReleaseResults title={title} /> :
                <Button variant='outlined' onClick={open}>{globalize.translate('JellyfishSearchVersions')}</Button>}
        </div>
    );
};

export default ReleaseList;
