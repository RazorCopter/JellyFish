import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useRef, useState } from 'react';

import globalize from 'lib/globalize';

import type { PathMapping } from '../../../modern/features/catalog/types';

const REMOTE = 'remotePath';
const LOCAL = 'localPath';

/** Legge le righe dal modulo: i due elenchi hanno lo stesso ordine. */
export const readPathMappings = (data: FormData): PathMapping[] => {
    const local = data.getAll(LOCAL);
    return data.getAll(REMOTE).map((remotePath, i) => ({ remotePath: String(remotePath), localPath: String(local[i]) }));
};

interface RowProps {
    id: number;
    mapping?: PathMapping;
    onRemove: (id: number) => void;
}

const Row: FC<RowProps> = ({ id, mapping, onRemove }) => {
    const onClick = useCallback(() => onRemove(id), [ id, onRemove ]);

    return (
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
            <TextField name={REMOTE} defaultValue={mapping?.remotePath} label={globalize.translate('JellyfishLabelRemotePath')} required fullWidth />
            <TextField name={LOCAL} defaultValue={mapping?.localPath} label={globalize.translate('JellyfishLabelLocalPath')} required fullWidth />
            <Button onClick={onClick}>{globalize.translate('ButtonRemove')}</Button>
        </Stack>
    );
};

/** Corrispondenze fra i percorsi del client di download e quelli del server (contenitori, altri computer). */
const PathMappingFields: FC<{ saved?: PathMapping[] }> = ({ saved = [] }) => {
    const nextId = useRef(saved.length);
    const [ rows, setRows ] = useState<{ id: number, mapping?: PathMapping }[]>(() => saved.map((mapping, id) => ({ id, mapping })));

    const onAdd = useCallback(() => {
        const id = nextId.current++;
        setRows(current => [ ...current, { id } ]);
    }, []);
    const onRemove = useCallback((id: number) => setRows(current => current.filter(row => row.id !== id)), []);

    return (
        <Stack spacing={2}>
            <Typography variant='h3'>{globalize.translate('JellyfishHeaderPathMappings')}</Typography>
            <Typography variant='body2' color='text.secondary'>{globalize.translate('JellyfishPathMappingsHelp')}</Typography>
            {rows.map(row => <Row key={row.id} id={row.id} mapping={row.mapping} onRemove={onRemove} />)}
            <Button variant='outlined' onClick={onAdd} sx={{ alignSelf: 'flex-start' }}>
                {globalize.translate('JellyfishAddPathMapping')}
            </Button>
        </Stack>
    );
};

export default PathMappingFields;
