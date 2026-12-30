import Alert from '@mui/material/Alert';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { useCallback } from 'react';

import globalize from 'lib/globalize';

import { useCapabilities, useSaveFlareSolverr, useSource } from '../../../modern/features/catalog/hooks';
import SettingsForm from './SettingsForm';
import SourceActions from './SourceActions';

/** Il risolutore anti-bot (in produzione Byparr, che parla come FlareSolverr): ce n'e' uno solo, quindi o si aggiunge o si gestisce. */
const FlareSolverrSection = () => {
    const { data: capabilities } = useCapabilities();
    const { data: solver, error } = useSource('flaresolverr', Boolean(capabilities?.tracker && capabilities.canManage));
    const { mutateAsync: save } = useSaveFlareSolverr();

    const onSave = useCallback((data: FormData) => save({
        url: String(data.get('url')),
        timeoutSeconds: Number(data.get('timeout'))
    }), [ save ]);

    if (!solver) {
        return (
            <>
                {error && <Alert severity='error'>{error.message}</Alert>}
                <SettingsForm title={globalize.translate('JellyfishHeaderAntiBot')} onSave={onSave}>
                    <TextField name='url' type='url' label={globalize.translate('JellyfishLabelAddress')} required />
                    <TextField name='timeout' type='number' defaultValue={60} label={globalize.translate('JellyfishLabelTimeout')} />
                </SettingsForm>
            </>
        );
    }

    return (
        <Stack spacing={2} className='flareSolverr'>
            <Typography variant='h2'>{globalize.translate('JellyfishHeaderAntiBot')}</Typography>
            <Typography sx={{ overflowWrap: 'anywhere' }}>{globalize.translate('JellyfishSolverName')}</Typography>
            <SourceActions source='flaresolverr' name={globalize.translate('JellyfishSolverName')} />
        </Stack>
    );
};

export default FlareSolverrSection;
