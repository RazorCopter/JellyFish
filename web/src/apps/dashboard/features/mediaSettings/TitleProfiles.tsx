import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import List from '@mui/material/List';
import ListItemButton from '@mui/material/ListItemButton';
import ListItemIcon from '@mui/material/ListItemIcon';
import ListItemText from '@mui/material/ListItemText';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useMemo, useState } from 'react';

import globalize from 'lib/globalize';

import { SelectSetting, TextSetting } from './Fields';
import { useAssignProfile, useDraft, useTitleProfiles } from './hooks';
import type { QualityProfile, SettingsType, TitleProfile } from './types';

const PAGE = 200;

interface RowProps {
    title: TitleProfile;
    profile?: string;
    isSelected: boolean;
    onToggle: (id: number) => void;
}

const Row: FC<RowProps> = ({ title, profile, isSelected, onToggle }) => {
    const onClick = useCallback(() => onToggle(title.Id), [ onToggle, title.Id ]);
    return (
        <ListItemButton dense onClick={onClick} role='checkbox' aria-checked={isSelected}>
            <ListItemIcon><Checkbox edge='start' checked={isSelected} tabIndex={-1} disableRipple slotProps={{ input: { 'aria-hidden': true } }} /></ListItemIcon>
            <ListItemText primary={title.Year ? `${title.Title} (${title.Year})` : title.Title} secondary={profile} />
        </ListItemButton>
    );
};

/** Il profilo dei titoli che ci sono gia', uno o molti insieme. */
const TitleProfiles: FC<{ type: SettingsType, profiles: QualityProfile[] }> = ({ type, profiles }) => {
    const { data: titles, error } = useTitleProfiles(type);
    const { mutate: assign, data: result, isPending, error: failure } = useAssignProfile(type);
    const { draft: { text, shown, wanted }, setField } = useDraft<{ text: string, shown: number, wanted?: number }>({ text: '', shown: 0 });
    const [ selected, setSelected ] = useState<ReadonlySet<number>>(new Set());
    const [ limit, setLimit ] = useState(PAGE);

    const names = useMemo(() => new Map(profiles.map(({ id, name }) => [ id, name ])), [ profiles ]);
    const options = useMemo(() => profiles.map(({ id, name }) => ({ value: id, label: name })), [ profiles ]);
    const filters = useMemo(() => [ { value: 0, label: globalize.translate('JellyfishAnyProfile') }, ...options ], [ options ]);
    const found = useMemo(() => {
        const words = text.trim().toLocaleLowerCase();
        return (titles ?? []).filter(title => (!shown || title.ProfileId === shown) && title.Title.toLocaleLowerCase().includes(words));
    }, [ shown, text, titles ]);
    // Si cambia solo cio' che il filtro lascia vedere
    const chosen = useMemo(() => found.filter(title => selected.has(title.Id)).map(title => title.Id), [ found, selected ]);

    const onToggle = useCallback((id: number) => setSelected(current => {
        const next = new Set(current);
        if (!next.delete(id)) next.add(id);
        return next;
    }), []);
    const isAll = found.length > 0 && chosen.length === found.length;
    const onAll = useCallback(() => setSelected(new Set(isAll ? [] : found.map(title => title.Id))), [ found, isAll ]);
    const onMore = useCallback(() => setLimit(value => value + PAGE), []);
    const onAssign = useCallback(() => {
        if (wanted) assign({ ProfileId: wanted, TitleIds: chosen }, { onSuccess: () => setSelected(new Set()) });
    }, [ assign, chosen, wanted ]);

    if (error) return <Alert severity='error'>{error.message}</Alert>;
    if (!titles?.length) return null;

    return (
        <Stack spacing={2}>
            <div>
                <Typography variant='h2'>{globalize.translate('JellyfishTitleProfiles')}</Typography>
                <Typography color='text.secondary'>{globalize.translate('JellyfishTitleProfilesHelp')}</Typography>
            </div>
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                <TextSetting name='text' label={globalize.translate('JellyfishFilterTitle')} value={text} onChange={setField} />
                <SelectSetting name='shown' label={globalize.translate('JellyfishFilterProfile')} value={shown} options={filters} onChange={setField} />
            </Stack>
            <FormControlLabel
                control={<Checkbox checked={isAll} indeterminate={chosen.length > 0 && !isAll} onChange={onAll} disabled={!found.length} />}
                label={globalize.translate('JellyfishSelectShown', found.length)}
            />
            <Paper variant='outlined' sx={{ maxHeight: 420, overflowY: 'auto' }}>
                <List disablePadding>
                    {found.slice(0, limit).map(title => (
                        <Row key={title.Id} title={title} profile={names.get(title.ProfileId)} isSelected={selected.has(title.Id)} onToggle={onToggle} />
                    ))}
                </List>
                {found.length > limit && <Button onClick={onMore} fullWidth>{globalize.translate('JellyfishShowMore')}</Button>}
            </Paper>
            {result && <Alert role='status' severity='success'>{globalize.translate('JellyfishAssignedProfile', result.Changed)}</Alert>}
            {failure && <Alert role='status' severity='error'>{failure.message}</Alert>}
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                <SelectSetting name='wanted' label={globalize.translate('JellyfishNewProfileForTitles')} value={wanted} options={options} onChange={setField} />
                <Button onClick={onAssign} disabled={!wanted || !chosen.length || isPending} sx={{ flexShrink: 0 }}>
                    {globalize.translate('JellyfishAssignProfile', chosen.length)}
                </Button>
            </Stack>
        </Stack>
    );
};

export default TitleProfiles;
