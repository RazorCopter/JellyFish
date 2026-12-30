import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import React, { type ChangeEvent, type FC, useCallback } from 'react';

interface FieldProps {
    /** Nome del campo nei dati. */
    name: string;
    label: string;
    onChange: (name: string, value: unknown) => void;
    help?: string;
    disabled?: boolean;
}

export const TextSetting: FC<FieldProps & { value: unknown, required?: boolean }> = ({ name, label, value, onChange, help, required, disabled }) => {
    const onInput = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange(name, e.target.value), [ name, onChange ]);
    return (
        <TextField
            name={name}
            label={label}
            value={value ?? ''}
            onChange={onInput}
            helperText={help}
            required={required}
            disabled={disabled}
            autoComplete='off'
            fullWidth
        />
    );
};

interface NumberSettingProps extends FieldProps {
    value: unknown;
    min?: number;
    step?: number | 'any';
    required?: boolean;
    /** Il nome lo da' gia' la tabella: l'etichetta resta solo per chi non la vede. */
    isCell?: boolean;
}

export const NumberSetting: FC<NumberSettingProps> = ({ name, label, value, onChange, help, min, step, required, isCell, disabled }) => {
    const onInput = useCallback((e: ChangeEvent<HTMLInputElement>) => {
        onChange(name, e.target.value === '' ? undefined : Number(e.target.value));
    }, [ name, onChange ]);
    return (
        <TextField
            name={name}
            type='number'
            label={isCell ? undefined : label}
            hiddenLabel={isCell}
            value={value ?? ''}
            onChange={onInput}
            helperText={help}
            required={required}
            disabled={disabled}
            size={isCell ? 'small' : undefined}
            slotProps={{ htmlInput: { min, step, 'aria-label': isCell ? label : undefined } }}
            fullWidth
        />
    );
};

export const CheckSetting: FC<FieldProps & { value: unknown }> = ({ name, label, value, onChange, disabled }) => {
    const onInput = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange(name, e.target.checked), [ name, onChange ]);
    return <FormControlLabel control={<Checkbox name={name} checked={Boolean(value)} onChange={onInput} disabled={disabled} />} label={label} />;
};

export interface Option {
    value: string | number;
    label: string;
}

export const SelectSetting: FC<FieldProps & { value: unknown, options: Option[] }> = ({ name, label, value, options, onChange, help, disabled }) => {
    const onInput = useCallback((e: ChangeEvent<HTMLInputElement>) => onChange(name, e.target.value), [ name, onChange ]);
    return (
        <TextField
            select
            name={name}
            label={label}
            // Un valore fuori elenco non si perde: resta finche' non se ne sceglie un altro
            value={options.some(option => option.value === value) ? value : ''}
            onChange={onInput}
            helperText={help}
            disabled={disabled}
            fullWidth
        >
            {options.map(option => <MenuItem key={option.value} value={option.value}>{option.label}</MenuItem>)}
        </TextField>
    );
};
