import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useMutation } from '@tanstack/react-query';
import React, { type FC, type FormEvent, type PropsWithChildren, useCallback } from 'react';

import globalize from 'lib/globalize';

import { catalogClient } from '../../../modern/features/catalog';

interface SettingsFormProps {
    title?: string;
    onSave: (data: FormData) => Promise<void>;
}

/** Modulo di impostazioni con gli stessi componenti del resto dell'amministrazione. */
const SettingsForm: FC<PropsWithChildren<SettingsFormProps>> = ({ title, onSave, children }) => {
    const save = useMutation({ mutationFn: onSave });

    const onSubmit = useCallback((e: FormEvent<HTMLFormElement>) => {
        e.preventDefault();
        save.mutate(new FormData(e.currentTarget));
    }, [ save ]);

    return (
        <form onSubmit={onSubmit}>
            <Stack spacing={2}>
                {title && <Typography variant='h2'>{title}</Typography>}
                {save.isSuccess && (
                    <Alert role='status' severity={catalogClient.isDemo ? 'info' : 'success'}>
                        {globalize.translate(catalogClient.isDemo ? 'JellyfishDemoNotSaved' : 'SettingsSaved')}
                    </Alert>
                )}
                {save.isError && <Alert role='status' severity='error'>{save.error.message}</Alert>}
                {children}
                <Button type='submit' size='large' disabled={save.isPending}>
                    {globalize.translate('Save')}
                </Button>
            </Stack>
        </form>
    );
};

export default SettingsForm;
