import ArrowDownward from '@mui/icons-material/ArrowDownward';
import ArrowUpward from '@mui/icons-material/ArrowUpward';
import Delete from '@mui/icons-material/Delete';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import IconButton from '@mui/material/IconButton';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type ChangeEvent, type Dispatch, type FC, type SetStateAction, useCallback, useMemo, useState } from 'react';

import ConfirmDialog from 'components/ConfirmDialog';
import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import { ROW_LABELS } from '../../../modern/features/catalog/discover/rows';
import { useCapabilities } from '../../../modern/features/catalog/hooks';
import { useSyncedDraft } from '../../../modern/features/catalog/useSyncedDraft';
import { type RowDraft, useAllRows, useDiscoverSettings, useSaveDiscover } from './hooks';
import NewRow from './NewRow';
import { OWN_ROWS, rowTypeLabel } from './rowTypes';

/** Due righe possono essere uguali in tutto, e quelle nuove non hanno ancora un numero: serve un segno solo di questa pagina. */
interface LocalRow extends RowDraft {
    key: number;
}

let lastKey = 0;
const toLocal = (row: RowDraft): LocalRow => ({ ...row, key: ++lastKey });
const toServer = ({ Id, Type, Enabled, Title, Data }: LocalRow): RowDraft => ({ Id, Type, Enabled, Title, Data });
const isSame = (a: LocalRow[], b: LocalRow[]) => JSON.stringify(a.map(toServer)) === JSON.stringify(b.map(toServer));

interface RowProps {
    row: LocalRow;
    index: number;
    count: number;
    setRows: Dispatch<SetStateAction<LocalRow[]>>;
}

const move = (rows: LocalRow[], from: number, to: number) => {
    const result = [ ...rows ];
    result.splice(to, 0, ...result.splice(from, 1));
    return result;
};

const Row: FC<RowProps> = ({ row, index, count, setRows }) => {
    const { key } = row;
    const isOwn = !ROW_LABELS[row.Type];
    const name = isOwn ? row.Title ?? '' : globalize.translate(ROW_LABELS[row.Type]);
    const onEnabled = useCallback((e: ChangeEvent<HTMLInputElement>) => {
        const Enabled = e.target.checked;
        setRows(rows => rows.map(old => (old.key === key ? { ...old, Enabled } : old)));
    }, [ key, setRows ]);
    const onUp = useCallback(() => setRows(rows => move(rows, index, index - 1)), [ index, setRows ]);
    const onDown = useCallback(() => setRows(rows => move(rows, index, index + 1)), [ index, setRows ]);
    const onDelete = useCallback(() => setRows(rows => rows.filter(old => old.key !== key)), [ key, setRows ]);

    return (
        <Stack component='li' direction='row' sx={{ alignItems: 'center', borderBottom: 1, borderColor: 'divider', paddingY: 0.5 }}>
            <Box sx={{ flexGrow: 1, minWidth: 0 }}>
                <FormControlLabel control={<Checkbox checked={row.Enabled} onChange={onEnabled} />} label={name} />
                {isOwn && <Typography variant='body2' color='text.secondary' sx={{ marginLeft: 4 }}>{rowTypeLabel(row.Type)}</Typography>}
            </Box>
            {isOwn && <IconButton onClick={onDelete} aria-label={`${globalize.translate('Delete')}: ${name}`}><Delete /></IconButton>}
            <IconButton onClick={onUp} disabled={index === 0} aria-label={globalize.translate('JellyfishMoveUp', name)}><ArrowUpward /></IconButton>
            <IconButton onClick={onDown} disabled={index === count - 1} aria-label={globalize.translate('JellyfishMoveDown', name)}><ArrowDownward /></IconButton>
        </Stack>
    );
};

interface RowsFormProps {
    initial: RowDraft[];
    region: string;
}

const RowsForm: FC<RowsFormProps> = ({ initial, region }) => {
    const saved = useMemo(() => initial.map(toLocal), [ initial ]);
    const { draft: rows, setDraft: setRows, isChanged, isSent, markSent, discard } = useSyncedDraft(saved, isSame);
    const save = useSaveDiscover<RowDraft[]>('Rows');
    const [ isResetting, setIsResetting ] = useState(false);
    const { data: capabilities } = useCapabilities();
    const types = useMemo(() => OWN_ROWS.filter(type => (
        type === 'search' || (type.startsWith('movies') ? capabilities?.movies : capabilities?.series)
    )), [ capabilities ]);
    // Dopo una modifica il messaggio del salvataggio non vale piu'
    const isSaved = save.isSuccess && (!isChanged || isSent);
    const onAdd = useCallback((row: RowDraft) => setRows(old => [ ...old, toLocal(row) ]), [ setRows ]);
    const onSave = useCallback(() => {
        markSent();
        save.mutate(rows.map(toServer));
    }, [ markSent, rows, save ]);
    const onAskReset = useCallback(() => setIsResetting(true), []);
    const onCancel = useCallback(() => setIsResetting(false), []);
    const onReset = useCallback(() => {
        setIsResetting(false);
        save.mutate(undefined, { onSuccess: discard });
    }, [ discard, save ]);

    return (
        <Stack spacing={2}>
            <Typography variant='h2'>{globalize.translate('JellyfishDiscoverRows')}</Typography>
            <Typography color='text.secondary'>{globalize.translate('JellyfishDiscoverRowsHelp')}</Typography>
            <Box component='ul' sx={{ listStyle: 'none', margin: 0, padding: 0 }}>
                {rows.map((row, index) => <Row key={row.key} row={row} index={index} count={rows.length} setRows={setRows} />)}
            </Box>
            <NewRow types={types} region={region} onAdd={onAdd} />
            {save.isError && <Alert role='status' severity='error'>{save.error.message}</Alert>}
            {isSaved && <Alert role='status' severity='success'>{globalize.translate('SettingsSaved')}</Alert>}
            <Stack direction='row' spacing={2}>
                <Button size='large' onClick={onSave} disabled={save.isPending}>{globalize.translate('JellyfishSaveRows')}</Button>
                <Button size='large' variant='text' onClick={onAskReset} disabled={save.isPending}>{globalize.translate('Reset')}</Button>
            </Stack>
            <ConfirmDialog
                open={isResetting}
                title={globalize.translate('JellyfishResetRows')}
                text={globalize.translate('JellyfishResetRowsText')}
                confirmButtonText={globalize.translate('Reset')}
                confirmButtonColor='error'
                onCancel={onCancel}
                onConfirm={onReset}
            />
        </Stack>
    );
};

const RowSettings = () => {
    const { data: rows, error: rowsError } = useAllRows();
    const { data: settings, error: settingsError } = useDiscoverSettings();
    const error = rowsError ?? settingsError;

    // Una rilettura fallita non toglie il modulo: porterebbe via le modifiche
    return (
        <>
            {error && <Alert severity='error'>{error.message}</Alert>}
            {rows && settings && <RowsForm initial={rows} region={settings.StreamingRegion ?? ''} />}
            {!error && !(rows && settings) && <Loading />}
        </>
    );
};

export default RowSettings;
