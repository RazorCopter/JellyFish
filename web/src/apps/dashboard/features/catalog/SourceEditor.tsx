import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type ChangeEvent, type FC, type FormEvent, useCallback, useState } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import { useSource, useUpdateSource } from '../../../modern/features/catalog/hooks';
import type { SourceChanges, SourceField, SourceRef, SourceSettings } from '../../../modern/features/catalog/types';
import { CheckSetting, SelectSetting, TextSetting } from '../mediaSettings/Fields';
import SettingsPanel from '../mediaSettings/SettingsPanel';

const INPUT_TYPES: Partial<Record<SourceField['type'], string>> = { secret: 'password', number: 'number', decimal: 'number' };

interface FieldInputProps {
    field: SourceField;
    /** Assente se non e' stato toccato. */
    draft?: string;
    onChange: (name: string, value: unknown) => void;
}

const FieldInput: FC<FieldInputProps> = ({ field: { name, label, help, unit, type, value, hasSecret, isUnused, options }, draft, onChange }) => {
    const onInput = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange(name, e.target.value), [ name, onChange ]);
    const current = draft ?? value ?? '';
    const fullLabel = unit ? `${label} (${unit})` : label;
    const notes = [ isUnused && globalize.translate('JellyfishSourceUnused'), hasSecret && globalize.translate('JellyfishSourceSecretKept'), help ].filter(Boolean).join(' ') || undefined;
    const common = { name, label: fullLabel, help: notes, onChange };

    switch (type) {
        case 'check':
            return (
                <div>
                    <CheckSetting {...common} value={current === 'true'} />
                    {notes && <Typography variant='caption' color='text.secondary' component='p'>{notes}</Typography>}
                </div>
            );
        case 'select':
            return <SelectSetting {...common} value={current} options={options ?? []} />;
        case 'text':
            return <TextSetting {...common} value={current} />;
        default:
    }

    const isMulti = type === 'multi';
    return (
        <TextField
            name={name}
            label={fullLabel}
            helperText={notes}
            value={isMulti ? current.split(',').filter(Boolean) : current}
            onChange={onInput}
            type={INPUT_TYPES[type]}
            select={isMulti}
            slotProps={{ htmlInput: type === 'decimal' ? { step: 'any' } : undefined, select: isMulti ? { multiple: true } : undefined }}
            autoComplete={type === 'secret' ? 'new-password' : 'off'}
            fullWidth
        >
            {options?.map(option => <MenuItem key={option.value} value={option.value}>{option.label}</MenuItem>)}
        </TextField>
    );
};

interface SourceFormProps {
    isSolver?: boolean;
    settings: SourceSettings;
    isPending: boolean;
    error: Error | null;
    submitLabel?: string;
    /** Si puo' tornare al passo di prima. */
    onBack?: () => void;
    onSave: (changes: SourceChanges, onSuccess: () => void) => void;
    onClose: () => void;
}

export const SourceForm: FC<SourceFormProps> = ({ isSolver = false, settings, isPending, error, submitLabel, onBack, onSave, onClose }) => {
    const [ name, setName ] = useState(settings.name);
    const [ isEnabled, setIsEnabled ] = useState(settings.isEnabled);
    const [ useFlareSolverr, setUseFlareSolverr ] = useState(settings.useFlareSolverr);
    // Solo cio' che si tocca: il resto non si manda e non cambia
    const [ values, setValues ] = useState<Record<string, string>>({});

    const onName = useCallback((_: string, value: unknown) => setName(String(value)), []);
    const onEnabled = useCallback((_: string, value: unknown) => setIsEnabled(Boolean(value)), []);
    const onSolver = useCallback((_: string, value: unknown) => setUseFlareSolverr(Boolean(value)), []);
    const onField = useCallback((field: string, value: unknown) => setValues(current => ({ ...current, [field]: String(value) })), []);
    const onSubmit = useCallback((e: FormEvent) => {
        e.preventDefault();
        onSave(isSolver ? { values } : { name, isEnabled, useFlareSolverr, values }, onClose);
    }, [ onSave, isSolver, name, isEnabled, useFlareSolverr, values, onClose ]);

    const inputs = (fields: SourceField[]) => fields.map(field => <FieldInput key={field.name} field={field} draft={values[field.name]} onChange={onField} />);
    const isExtra = (field: SourceField) => field.isAdvanced || field.isUnused;
    const extra = settings.fields.filter(isExtra);

    return (
        <form onSubmit={onSubmit} autoComplete='off'>
            <DialogContent>
                <Stack spacing={2}>
                    {!settings.isComplete && <Alert severity='warning'>{globalize.translate('JellyfishSourceIncomplete')}</Alert>}
                    {!isSolver && (
                        <>
                            <TextSetting name='sourceName' label={globalize.translate('LabelName')} value={name} onChange={onName} required />
                            <CheckSetting name='sourceEnabled' label={globalize.translate('JellyfishSourceEnabled')} value={isEnabled} onChange={onEnabled} />
                            <CheckSetting name='sourceSolver' label={globalize.translate('JellyfishUseAntiBot')} value={useFlareSolverr} onChange={onSolver} />
                        </>
                    )}
                    {inputs(settings.fields.filter(field => !isExtra(field)))}
                    {extra.length > 0 && (
                        <SettingsPanel name={globalize.translate('JellyfishSourceAdvanced')}>
                            <Stack spacing={2}>{inputs(extra)}</Stack>
                        </SettingsPanel>
                    )}
                    {error && <Alert role='status' severity='error'>{error.message}</Alert>}
                </Stack>
            </DialogContent>
            <DialogActions>
                {onBack && <Button variant='text' onClick={onBack} sx={{ marginInlineEnd: 'auto' }}>{globalize.translate('ButtonBack')}</Button>}
                <Button variant='text' onClick={onClose}>{globalize.translate('ButtonCancel')}</Button>
                <Button type='submit' disabled={isPending}>{submitLabel ?? globalize.translate('Save')}</Button>
            </DialogActions>
        </form>
    );
};

/** Tutte le impostazioni che il motore dichiara per una fonte, o per FlareSolverr. */
const SourceEditor: FC<{ source: SourceRef, name: string, onClose: () => void }> = ({ source, name, onClose }) => {
    // Mentre si scrive il modulo non deve cambiare da solo: i valori letti all'apertura restano quelli
    const { data: settings, error, isFetchedAfterMount } = useSource(source);
    const { mutate: save, isPending, error: saveError } = useUpdateSource(source);
    const onSave = useCallback((changes: SourceChanges, onSuccess: () => void) => save(changes, { onSuccess }), [ save ]);

    return (
        <Dialog open onClose={onClose} fullWidth maxWidth='sm'>
            <DialogTitle sx={{ overflowWrap: 'anywhere' }}>{globalize.translate('JellyfishSourceEditTitle', name)}</DialogTitle>
            {error && <DialogContent><Alert severity='error'>{error.message}</Alert></DialogContent>}
            {!error && (settings && isFetchedAfterMount ?
                <SourceForm isSolver={source === 'flaresolverr'} settings={settings} isPending={isPending} error={saveError} onSave={onSave} onClose={onClose} /> :
                <DialogContent><Loading /></DialogContent>)}
        </Dialog>
    );
};

export default SourceEditor;
