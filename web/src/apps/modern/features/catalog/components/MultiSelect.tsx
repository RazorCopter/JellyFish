import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import React, { type ChangeEvent, type FC, useCallback, useMemo } from 'react';

export interface Choice {
    value: string;
    label: string;
}

interface MultiSelectProps {
    /** Nome del campo nei dati. */
    name: string;
    label: string;
    /** I valori scelti, uniti dal separatore. */
    value?: string;
    separator: string;
    choices: Choice[];
    onChange: (name: string, value: string) => void;
    help?: string;
}

/** Scelta di piu' voci. Un valore fuori elenco resta, con il suo codice. */
const MultiSelect: FC<MultiSelectProps> = ({ name, label, value, separator, choices, onChange, help }) => {
    const chosen = useMemo(() => (value ? value.split(separator) : []), [ separator, value ]);
    const all = useMemo(() => [
        ...choices,
        ...chosen.filter(code => !choices.some(choice => choice.value === code)).map(code => ({ value: code, label: code }))
    ], [ choices, chosen ]);
    const onInput = useCallback((e: ChangeEvent<HTMLInputElement>) => {
        onChange(name, (e.target.value as unknown as string[]).join(separator));
    }, [ name, onChange, separator ]);

    return (
        <TextField
            select
            name={name}
            label={label}
            value={chosen}
            onChange={onInput}
            helperText={help}
            slotProps={{ select: { multiple: true } }}
            fullWidth
        >
            {all.map(choice => <MenuItem key={choice.value} value={choice.value}>{choice.label}</MenuItem>)}
        </TextField>
    );
};

export default MultiSelect;
