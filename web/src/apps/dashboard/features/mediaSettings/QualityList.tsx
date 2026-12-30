import ArrowDownward from '@mui/icons-material/ArrowDownward';
import ArrowUpward from '@mui/icons-material/ArrowUpward';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import IconButton from '@mui/material/IconButton';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type ChangeEvent, type Dispatch, type FC, type SetStateAction, useCallback } from 'react';

import globalize from 'lib/globalize';

import { groupWithNext, itemId, itemName, moveItem, renameGroup, setAllowed, ungroup } from './profileItems';
import type { ProfileItem, QualityProfile } from './types';

interface RowProps {
    item: ProfileItem;
    /** Posto nel profilo, dove l'ultima e' la migliore. */
    index: number;
    count: number;
    setProfile: Dispatch<SetStateAction<QualityProfile>>;
}

const Row: FC<RowProps> = ({ item, index, count, setProfile }) => {
    const name = itemName(item);
    const isGroup = !item.quality;
    const onAllowed = useCallback((e: ChangeEvent<HTMLInputElement>) => {
        const allowed = e.target.checked;
        setProfile(profile => setAllowed(profile, index, allowed));
    }, [ index, setProfile ]);
    const onUp = useCallback(() => setProfile(profile => moveItem(profile, index, 1)), [ index, setProfile ]);
    const onDown = useCallback(() => setProfile(profile => moveItem(profile, index, -1)), [ index, setProfile ]);
    const onGroup = useCallback(() => setProfile(profile => groupWithNext(profile, index)), [ index, setProfile ]);
    const onUngroup = useCallback(() => setProfile(profile => ungroup(profile, index)), [ index, setProfile ]);
    const onRename = useCallback((e: ChangeEvent<HTMLInputElement>) => {
        const value = e.target.value;
        setProfile(profile => renameGroup(profile, index, value));
    }, [ index, setProfile ]);

    return (
        <Stack component='li' direction='row' sx={{ alignItems: 'center', justifyContent: 'flex-end', flexWrap: 'wrap', borderBottom: 1, borderColor: 'divider', paddingY: 0.5 }}>
            <Box sx={{ flexGrow: 1, flexBasis: isGroup ? 260 : 150 }}>
                {isGroup ? (
                    <>
                        <Stack direction='row' sx={{ alignItems: 'center' }}>
                            <Checkbox checked={item.allowed} onChange={onAllowed} slotProps={{ input: { 'aria-label': name } }} />
                            <TextField hiddenLabel size='small' value={name} onChange={onRename} slotProps={{ htmlInput: { 'aria-label': globalize.translate('LabelName') } }} required fullWidth />
                        </Stack>
                        <Typography variant='body2' color='text.secondary' sx={{ marginLeft: 5.5 }}>
                            {item.items.map(itemName).reverse().join(', ')}
                        </Typography>
                    </>
                ) : (
                    <FormControlLabel control={<Checkbox checked={item.allowed} onChange={onAllowed} />} label={name} />
                )}
            </Box>
            {isGroup && (
                <Button variant='text' onClick={onUngroup} aria-label={globalize.translate('JellyfishUngroupHelp', name)}>{globalize.translate('JellyfishUngroup')}</Button>
            )}
            {index > 0 && (
                <Button variant='text' onClick={onGroup} aria-label={globalize.translate('JellyfishGroupWithNextHelp', name)}>{globalize.translate('JellyfishGroupWithNext')}</Button>
            )}
            <IconButton onClick={onUp} disabled={index === count - 1} aria-label={globalize.translate('JellyfishMoveUp', name)}><ArrowUpward /></IconButton>
            <IconButton onClick={onDown} disabled={index === 0} aria-label={globalize.translate('JellyfishMoveDown', name)}><ArrowDownward /></IconButton>
        </Stack>
    );
};

/** Dalla migliore in alto, al contrario di come le conserva il motore. */
const QualityList: FC<Pick<RowProps, 'setProfile'> & { items: ProfileItem[] }> = ({ items, setProfile }) => (
    <Box component='ul' sx={{ listStyle: 'none', margin: 0, padding: 0 }}>
        {items.map((item, index) => (
            <Row key={itemId(item)} item={item} index={index} count={items.length} setProfile={setProfile} />
        )).reverse()}
    </Box>
);

export default QualityList;
