import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import React, { type FC, useCallback, useState } from 'react';

import ConfirmDialog from 'components/ConfirmDialog';
import globalize from 'lib/globalize';

import { useDeleteSource, useResumeIndexer, useTestSource, useUpdateSource } from '../../../modern/features/catalog/hooks';
import type { SourceRef } from '../../../modern/features/catalog/types';
import SourceEditor from './SourceEditor';
import { reasonOf } from './SourceProblemText';

const SwitchButton: FC<{ source: SourceRef, isEnabled: boolean }> = ({ source, isEnabled }) => {
    const { mutate, isPending, error } = useUpdateSource(source);
    const onClick = useCallback(() => mutate({ isEnabled: !isEnabled }), [ mutate, isEnabled ]);
    return (
        <>
            <Button size='small' variant='text' onClick={onClick} disabled={isPending}>
                {globalize.translate(isEnabled ? 'JellyfishSourceTurnOff' : 'JellyfishSourceTurnOn')}
            </Button>
            {error && <Alert role='status' severity='error'>{error.message}</Alert>}
        </>
    );
};

const ResumeButton: FC<{ id: number }> = ({ id }) => {
    const { mutate, isPending, error } = useResumeIndexer(id);
    const onClick = useCallback(() => mutate(undefined), [ mutate ]);
    return (
        <>
            <Button size='small' variant='text' onClick={onClick} disabled={isPending}>{globalize.translate('JellyfishSourceResume')}</Button>
            {error && <Alert role='status' severity='error'>{error.message}</Alert>}
        </>
    );
};

interface SourceActionsProps {
    source: SourceRef;
    name: string;
    /** Assente per FlareSolverr, che non si spegne. */
    isEnabled?: boolean;
    isSuspended?: boolean;
}

/** Comandi di una fonte, o di FlareSolverr. */
const SourceActions: FC<SourceActionsProps> = ({ source, name, isEnabled, isSuspended }) => {
    const [ open, setOpen ] = useState<'edit' | 'delete'>();
    const test = useTestSource(source);
    const remove = useDeleteSource(source);
    const { mutate: runTest, reset: resetTest } = test;
    const { mutate: runRemove } = remove;

    const onTest = useCallback(() => runTest(undefined), [ runTest ]);
    const onEdit = useCallback(() => {
        // L'esito di prima non vale piu' per le impostazioni nuove
        resetTest();
        setOpen('edit');
    }, [ resetTest ]);
    const onDelete = useCallback(() => setOpen('delete'), []);
    const onClose = useCallback(() => setOpen(undefined), []);
    const onConfirm = useCallback(() => {
        setOpen(undefined);
        runRemove(undefined);
    }, [ runRemove ]);

    const isSolver = source === 'flaresolverr';
    const error = test.error ?? remove.error;

    return (
        <Stack spacing={1} sx={{ width: '100%' }}>
            <Stack direction='row' spacing={1} useFlexGap sx={{ flexWrap: 'wrap' }}>
                <Button size='small' variant='text' onClick={onEdit}>{globalize.translate('JellyfishSourceEdit')}</Button>
                <Button size='small' variant='text' onClick={onTest} disabled={test.isPending}>{globalize.translate('JellyfishSourceTest')}</Button>
                {isEnabled !== undefined && <SwitchButton source={source} isEnabled={isEnabled} />}
                {isSuspended && !isSolver && <ResumeButton id={source} />}
                <Button size='small' variant='text' color='error' onClick={onDelete} disabled={remove.isPending}>{globalize.translate('Delete')}</Button>
            </Stack>
            {test.isPending && <Alert role='status' severity='info'>{globalize.translate('JellyfishSourceTesting')}</Alert>}
            {test.isSuccess && (test.data ? (
                <Alert role='status' severity='error' sx={{ overflowWrap: 'anywhere' }}>
                    {`${globalize.translate('JellyfishSourceTest')}: ${reasonOf(test.data)}`}{test.data.detail && ` (${test.data.detail})`}
                </Alert>
            ) : (
                <Alert role='status' severity='success'>{globalize.translate(isSolver ? 'JellyfishSolverWorks' : 'JellyfishSourceWorks')}</Alert>
            ))}
            {error && <Alert role='status' severity='error'>{error.message}</Alert>}
            {open === 'edit' && <SourceEditor source={source} name={name} onClose={onClose} />}
            <ConfirmDialog
                open={open === 'delete'}
                title={globalize.translate('JellyfishDeleteConfirm', name)}
                text={globalize.translate(isSolver ? 'JellyfishSolverDeleteText' : 'JellyfishSourceDeleteText')}
                confirmButtonText={globalize.translate('Delete')}
                confirmButtonColor='error'
                onCancel={onClose}
                onConfirm={onConfirm}
            />
        </Stack>
    );
};

export default SourceActions;
