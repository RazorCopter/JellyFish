import ExpandMore from '@mui/icons-material/ExpandMore';
import Accordion from '@mui/material/Accordion';
import AccordionDetails from '@mui/material/AccordionDetails';
import AccordionSummary from '@mui/material/AccordionSummary';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useState } from 'react';

import globalize from 'lib/globalize';

import { useRequestPolicies, useSaveRequestPolicy } from '../../../modern/features/catalog/hooks';
import type { RequestPolicy } from '../../../modern/features/catalog/types';
import SettingsForm from './SettingsForm';

const TRANSITION = { transition: { unmountOnExit: true } };
const LIMIT = { htmlInput: { min: 0, max: 1000 } };
const DAYS = { htmlInput: { min: 1, max: 365 } };

const readLimit = (value: FormDataEntryValue | null) => (value ? Number(value) : undefined);

const readPolicy = (data: FormData): RequestPolicy => ({
    canRequest: data.get('canRequest') === 'on',
    autoApprove: data.get('autoApprove') === 'on',
    movieLimit: readLimit(data.get('movieLimit')),
    movieDays: Number(data.get('movieDays')),
    seasonLimit: readLimit(data.get('seasonLimit')),
    seasonDays: Number(data.get('seasonDays'))
});

interface PolicyPanelProps {
    /** Assente: valori predefiniti. */
    userId?: string;
    name: string;
    policy: RequestPolicy;
    isCustom?: boolean;
}

const PolicyPanel: FC<PolicyPanelProps> = ({ userId, name, policy, isCustom }) => {
    const { mutateAsync: save } = useSaveRequestPolicy(userId);
    const { mutate: reset, isPending: isResetting, error } = useSaveRequestPolicy(userId);
    // I campi leggono i valori solo quando nascono: dopo il ritorno ai predefiniti si ricreano
    const [ version, setVersion ] = useState(0);

    const onSave = useCallback((data: FormData) => save(readPolicy(data)), [ save ]);
    const onReset = useCallback(() => {
        reset(undefined, { onSuccess: () => setVersion(value => value + 1) });
    }, [ reset ]);

    return (
        <Accordion slotProps={TRANSITION}>
            <AccordionSummary expandIcon={<ExpandMore />}>
                <Typography>{name}{isCustom ? ` · ${globalize.translate('JellyfishRequestCustom')}` : ''}</Typography>
            </AccordionSummary>
            <AccordionDetails>
                <SettingsForm key={version} onSave={onSave}>
                    <FormControlLabel
                        control={<Checkbox name='canRequest' defaultChecked={policy.canRequest} />}
                        label={globalize.translate('JellyfishLabelCanRequest')}
                    />
                    <FormControlLabel
                        control={<Checkbox name='autoApprove' defaultChecked={policy.autoApprove} />}
                        label={globalize.translate('JellyfishLabelAutoApprove')}
                    />
                    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                        <TextField name='movieLimit' type='number' defaultValue={policy.movieLimit} label={globalize.translate('JellyfishLabelMovieLimit')} slotProps={LIMIT} fullWidth />
                        <TextField name='movieDays' type='number' defaultValue={policy.movieDays} label={globalize.translate('JellyfishLabelLimitDays')} slotProps={DAYS} required fullWidth />
                    </Stack>
                    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                        <TextField name='seasonLimit' type='number' defaultValue={policy.seasonLimit} label={globalize.translate('JellyfishLabelSeasonLimit')} slotProps={LIMIT} fullWidth />
                        <TextField name='seasonDays' type='number' defaultValue={policy.seasonDays} label={globalize.translate('JellyfishLabelLimitDays')} slotProps={DAYS} required fullWidth />
                    </Stack>
                </SettingsForm>
                {error && <Alert severity='error' sx={{ marginTop: 2 }}>{error.message}</Alert>}
                {isCustom && (
                    <Button onClick={onReset} disabled={isResetting} sx={{ marginTop: 2 }}>
                        {globalize.translate('JellyfishRequestUseDefaults')}
                    </Button>
                )}
            </AccordionDetails>
        </Accordion>
    );
};

/** Chi puo' richiedere, quanto, e se serve un'approvazione. */
const RequestPolicySettings = () => {
    const { data, error } = useRequestPolicies();

    return (
        <div>
            <Typography variant='h2'>{globalize.translate('JellyfishHeaderRequestLimits')}</Typography>
            <Typography color='text.secondary' sx={{ marginY: 1 }}>{globalize.translate('JellyfishRequestLimitsHelp')}</Typography>
            {error && <Alert severity='error'>{error.message}</Alert>}
            {data && (
                <>
                    <PolicyPanel name={globalize.translate('JellyfishRequestDefaults')} policy={data.defaultPolicy} />
                    {data.users.map(user => (
                        <PolicyPanel
                            key={user.id}
                            userId={user.id}
                            name={user.name}
                            policy={user.policy ?? data.defaultPolicy}
                            isCustom={Boolean(user.policy)}
                        />
                    ))}
                </>
            )}
        </div>
    );
};

export default RequestPolicySettings;
