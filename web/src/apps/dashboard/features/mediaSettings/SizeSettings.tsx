import Alert from '@mui/material/Alert';
import Paper from '@mui/material/Paper';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableContainer from '@mui/material/TableContainer';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type ChangeEvent, type FC, useCallback, useState } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import SettingsForm from '../catalog/SettingsForm';
import DeleteButton from './DeleteButton';
import { CheckSetting, NumberSetting } from './Fields';
import { useDraft, useSaveSettings, useSettings } from './hooks';
import type { DelayProfile, QualityDefinition, SettingsType } from './types';

const SIZES = [ [ 'minSize', 'JellyfishSizeMin' ], [ 'preferredSize', 'JellyfishSizePreferred' ], [ 'maxSize', 'JellyfishSizeMax' ] ] as const;

interface RowProps {
    definition: QualityDefinition;
    onChange: (id: number, change: Partial<QualityDefinition>) => void;
}

const Row: FC<RowProps> = ({ definition, onChange }) => {
    const { id, quality, title, sizesDiffer } = definition;
    const onTitle = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange(id, { title: e.target.value }), [ id, onChange ]);
    const onSize = useCallback((name: string, value: unknown) => onChange(id, { [name]: value, sizesDiffer: false }), [ id, onChange ]);

    return (
        <TableRow>
            <TableCell sx={{ minWidth: 200 }}>
                <TextField
                    hiddenLabel
                    size='small'
                    value={title}
                    onChange={onTitle}
                    helperText={sizesDiffer ? globalize.translate('JellyfishSizesDiffer') : undefined}
                    slotProps={{ htmlInput: { 'aria-label': `${globalize.translate('JellyfishDefinitionTitle')}: ${quality.name}` } }}
                    required
                    fullWidth
                />
            </TableCell>
            {SIZES.map(([ name, label ]) => (
                <TableCell key={name} sx={{ minWidth: 110 }}>
                    <NumberSetting isCell name={name} label={`${globalize.translate(label)}: ${quality.name}`} value={definition[name]} onChange={onSize} min={0} step='any' />
                </TableCell>
            ))}
        </TableRow>
    );
};

const Definitions: FC<{ type: SettingsType, saved: QualityDefinition[] }> = ({ type, saved }) => {
    const [ rows, setRows ] = useState(saved);
    const { mutateAsync: save } = useSaveSettings<QualityDefinition[]>(type, 'Definitions');
    const onChange = useCallback((id: number, change: Partial<QualityDefinition>) => {
        setRows(current => current.map(row => (row.id === id ? { ...row, ...change } : row)));
    }, []);
    const onSave = useCallback(async () => {
        const changed = rows.filter(row => JSON.stringify(row) !== JSON.stringify(saved.find(({ id }) => id === row.id)));
        if (changed.length) await save(changed);
    }, [ rows, save, saved ]);

    return (
        <SettingsForm title={globalize.translate('JellyfishDefinitions')} onSave={onSave}>
            <Typography color='text.secondary'>{globalize.translate('JellyfishDefinitionsHelp')}</Typography>
            <TableContainer component={Paper}>
                <Table size='small'>
                    <TableHead>
                        <TableRow>
                            <TableCell>{globalize.translate('JellyfishDefinitionTitle')}</TableCell>
                            {SIZES.map(([ name, label ]) => <TableCell key={name}>{globalize.translate(label)}</TableCell>)}
                        </TableRow>
                    </TableHead>
                    <TableBody>
                        {rows.map(row => <Row key={row.id} definition={row} onChange={onChange} />)}
                    </TableBody>
                </Table>
            </TableContainer>
        </SettingsForm>
    );
};

const Delay: FC<{ type: SettingsType, saved: DelayProfile }> = ({ type, saved }) => {
    const { draft, setField } = useDraft(saved);
    const { mutateAsync: save } = useSaveSettings<DelayProfile>(type, 'Delays', saved.id);
    const onSave = useCallback(async () => {
        await save(draft);
    }, [ draft, save ]);
    const hasTags = saved.labels.length > 0;
    const name = hasTags ?
        globalize.translate('JellyfishDelayForTags', saved.labels.join(', ')) :
        globalize.translate('JellyfishDelayForAll');

    return (
        <Paper sx={{ padding: 2, marginTop: 2 }}>
            <SettingsForm onSave={onSave}>
                <Typography variant='h3'>{name}</Typography>
                {hasTags && <Typography color='text.secondary'>{globalize.translate('JellyfishDelayTagsHelp')}</Typography>}
                <NumberSetting name='torrentDelay' label={globalize.translate('JellyfishDelayMinutes')} value={draft.torrentDelay} onChange={setField} min={0} step={1} required />
                <CheckSetting name='bypassIfHighestQuality' label={globalize.translate('JellyfishDelayBypassQuality')} value={draft.bypassIfHighestQuality} onChange={setField} />
                <CheckSetting name='bypassIfAboveCustomFormatScore' label={globalize.translate('JellyfishDelayBypassScore')} value={draft.bypassIfAboveCustomFormatScore} onChange={setField} />
                {draft.bypassIfAboveCustomFormatScore && (
                    <NumberSetting name='minimumCustomFormatScore' label={globalize.translate('JellyfishDelayScore')} value={draft.minimumCustomFormatScore} onChange={setField} step={1} required />
                )}
            </SettingsForm>
            {hasTags && <DeleteButton type={type} kind='Delays' id={saved.id} name={name} />}
        </Paper>
    );
};

const SizeSettings: FC<{ type: SettingsType }> = ({ type }) => {
    const { data: definitions, error } = useSettings<QualityDefinition[]>(type, 'Definitions');
    const { data: delays, error: delaysError } = useSettings<DelayProfile[]>(type, 'Delays');

    const problem = error ?? delaysError;
    if (problem) return <Alert severity='error'>{problem.message}</Alert>;
    if (!definitions || !delays) return <Loading />;

    return (
        <>
            <div>
                <Typography variant='h2'>{globalize.translate('JellyfishDelays')}</Typography>
                <Typography color='text.secondary'>{globalize.translate('JellyfishDelaysHelp')}</Typography>
                {delays.map(delay => <Delay key={delay.id} type={type} saved={delay} />)}
            </div>
            <Definitions type={type} saved={definitions} />
        </>
    );
};

export default SizeSettings;
