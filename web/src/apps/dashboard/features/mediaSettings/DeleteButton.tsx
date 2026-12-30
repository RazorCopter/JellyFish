import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import React, { type FC, useCallback, useState } from 'react';

import ConfirmDialog from 'components/ConfirmDialog';
import globalize from 'lib/globalize';

import { useDeleteSettings } from './hooks';
import type { SettingsKind, SettingsType } from './types';

interface DeleteButtonProps {
    type: SettingsType;
    kind: SettingsKind;
    id: number;
    name: string;
}

const DeleteButton: FC<DeleteButtonProps> = ({ type, kind, id, name }) => {
    const [ isOpen, setIsOpen ] = useState(false);
    const { mutate: remove, isPending, error } = useDeleteSettings(type, kind, id);
    const onOpen = useCallback(() => setIsOpen(true), []);
    const onCancel = useCallback(() => setIsOpen(false), []);
    const onConfirm = useCallback(() => {
        setIsOpen(false);
        remove();
    }, [ remove ]);

    return (
        <>
            {error && <Alert role='status' severity='error' sx={{ marginTop: 2 }}>{error.message}</Alert>}
            <Button color='error' onClick={onOpen} disabled={isPending} sx={{ marginTop: 2 }}>{globalize.translate('Delete')}</Button>
            <ConfirmDialog
                open={isOpen}
                title={globalize.translate('JellyfishDeleteConfirm', name)}
                text={globalize.translate('JellyfishDeleteConfirmText')}
                confirmButtonText={globalize.translate('Delete')}
                confirmButtonColor='error'
                onCancel={onCancel}
                onConfirm={onConfirm}
            />
        </>
    );
};

export default DeleteButton;
