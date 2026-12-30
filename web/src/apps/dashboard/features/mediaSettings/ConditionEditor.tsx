import Button from '@mui/material/Button';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback } from 'react';

import globalize from 'lib/globalize';

import { CheckSetting, NumberSetting, SelectSetting, TextSetting } from './Fields';
import type { Condition, ConditionField } from './types';

const FIELD_LABELS: Record<string, string> = {
    min: 'JellyfishFieldMin',
    max: 'JellyfishFieldMax',
    exceptLanguage: 'JellyfishFieldExceptLanguage'
};

/** Un tipo che questa versione non conosce si mostra con il nome che gli da' il motore. */
export const conditionLabel = ({ implementation, implementationName }: Condition) => {
    const key = `JellyfishCondition.${implementation}`;
    const label = globalize.translate(key);
    return label === key ? implementationName : label;
};

interface ConditionEditorProps {
    condition: Condition;
    index: number;
    onChange: (index: number, change: (condition: Condition) => Condition) => void;
    onRemove: (index: number) => void;
}

const ConditionEditor: FC<ConditionEditorProps> = ({ condition, index, onChange, onRemove }) => {
    const onRemoveClick = useCallback(() => onRemove(index), [ index, onRemove ]);
    const setField = useCallback((name: string, value: unknown) => {
        onChange(index, current => ({ ...current, [name]: value }));
    }, [ index, onChange ]);
    const setValue = useCallback((name: string, value: unknown) => {
        onChange(index, current => ({ ...current, fields: current.fields.map(field => (field.name === name ? { ...field, value } : field)) }));
    }, [ index, onChange ]);

    const renderField = ({ name, type, value, label: engineLabel, selectOptions }: ConditionField) => {
        const label = FIELD_LABELS[name] ? globalize.translate(FIELD_LABELS[name]) : conditionLabel(condition) || engineLabel || name;
        const props = { name, label, value, onChange: setValue };
        switch (type) {
            case 'select': return <SelectSetting {...props} key={name} options={(selectOptions ?? []).map(option => ({ value: option.value, label: option.name }))} />;
            case 'checkbox': return <CheckSetting {...props} key={name} />;
            case 'number': return <NumberSetting {...props} key={name} min={0} step='any' required />;
            default: return <TextSetting {...props} key={name} required />;
        }
    };

    return (
        <Paper variant='outlined' component='li' sx={{ padding: 2 }}>
            <Stack spacing={2}>
                <Stack direction='row' sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
                    <Typography>{conditionLabel(condition)}</Typography>
                    <Button variant='text' onClick={onRemoveClick}>{globalize.translate('ButtonRemove')}</Button>
                </Stack>
                <TextSetting name='name' label={globalize.translate('LabelName')} value={condition.name} onChange={setField} required />
                {condition.fields.map(renderField)}
                <Stack direction='row'>
                    <CheckSetting name='negate' label={globalize.translate('JellyfishNegate')} value={condition.negate} onChange={setField} />
                    <CheckSetting name='required' label={globalize.translate('JellyfishRequired')} value={condition.required} onChange={setField} />
                </Stack>
            </Stack>
        </Paper>
    );
};

export default ConditionEditor;
