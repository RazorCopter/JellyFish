import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useMemo, useRef, useState } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import SettingsForm from '../catalog/SettingsForm';
import ConditionEditor, { conditionLabel } from './ConditionEditor';
import DeleteButton from './DeleteButton';
import { CheckSetting, SelectSetting, TextSetting } from './Fields';
import { useDraft, useSaveSettings, useSettings, useTemplate } from './hooks';
import SettingsPanel from './SettingsPanel';
import type { Condition, CustomFormat, SettingsType } from './types';

const NEW_FORMAT: CustomFormat = { id: 0, name: '', includeCustomFormatWhenRenaming: false, specifications: [] };

interface FormatEditorProps {
    type: SettingsType;
    format: CustomFormat;
    conditions: Condition[];
    onSaved?: () => void;
}

const FormatEditor: FC<FormatEditorProps> = ({ type, format, conditions, onSaved }) => {
    const { draft, setField } = useDraft(format);
    // Le condizioni non hanno un numero proprio: serve a non mescolarle quando se ne toglie una
    const nextKey = useRef(format.specifications.length);
    const [ rows, setRows ] = useState(() => format.specifications.map((condition, key) => ({ key, condition })));
    const { mutateAsync: save } = useSaveSettings<CustomFormat>(type, 'Formats', format.id);

    const options = useMemo(() => conditions.map(condition => ({ value: condition.implementation, label: conditionLabel(condition) })), [ conditions ]);
    const onAdd = useCallback((_: string, implementation: unknown) => {
        const template = conditions.find(condition => condition.implementation === implementation);
        if (!template) return;
        const key = nextKey.current++;
        setRows(current => [ ...current, { key, condition: { ...template, name: conditionLabel(template) } } ]);
    }, [ conditions ]);
    const onChange = useCallback((index: number, change: (condition: Condition) => Condition) => {
        setRows(current => current.map((row, i) => (i === index ? { ...row, condition: change(row.condition) } : row)));
    }, []);
    const onRemove = useCallback((index: number) => setRows(current => current.filter((_, i) => i !== index)), []);
    const onSave = useCallback(async () => {
        await save({ ...draft, specifications: rows.map(row => row.condition) });
        onSaved?.();
    }, [ draft, onSaved, rows, save ]);

    return (
        <SettingsForm onSave={onSave}>
            <TextSetting name='name' label={globalize.translate('LabelName')} value={draft.name} onChange={setField} required />
            <CheckSetting
                name='includeCustomFormatWhenRenaming'
                label={globalize.translate('JellyfishFormatInNames')}
                value={draft.includeCustomFormatWhenRenaming}
                onChange={setField}
            />
            <div>
                <Typography variant='h3'>{globalize.translate('JellyfishConditions')}</Typography>
                <Typography variant='body2' color='text.secondary'>{globalize.translate('JellyfishConditionsHelp')}</Typography>
            </div>
            <Stack component='ul' spacing={2} sx={{ listStyle: 'none', padding: 0 }}>
                {rows.map(({ key, condition }, index) => (
                    <ConditionEditor key={key} condition={condition} index={index} onChange={onChange} onRemove={onRemove} />
                ))}
            </Stack>
            <SelectSetting name='condition' label={globalize.translate('JellyfishAddCondition')} value='' options={options} onChange={onAdd} />
        </SettingsForm>
    );
};

const FormatSettings: FC<{ type: SettingsType }> = ({ type }) => {
    const { data: formats, error } = useSettings<CustomFormat[]>(type, 'Formats');
    const { data: conditions, error: templateError } = useTemplate<Condition[]>(type, 'Formats');
    const [ isAdding, setIsAdding ] = useState(false);
    const onAdd = useCallback(() => setIsAdding(value => !value), []);
    const onAdded = useCallback(() => setIsAdding(false), []);

    const problem = error ?? templateError;
    if (problem) return <Alert severity='error'>{problem.message}</Alert>;
    if (!formats || !conditions) return <Loading />;

    return (
        <div>
            {!formats.length && !isAdding && <Typography>{globalize.translate('JellyfishNoFormats')}</Typography>}
            {formats.map(format => (
                <SettingsPanel key={format.id} name={format.name}>
                    <FormatEditor type={type} format={format} conditions={conditions} />
                    <DeleteButton type={type} kind='Formats' id={format.id} name={format.name} />
                </SettingsPanel>
            ))}
            <Button variant='outlined' onClick={onAdd} aria-expanded={isAdding} sx={{ marginY: 2 }}>{globalize.translate('JellyfishNewFormat')}</Button>
            {isAdding && (
                <Paper sx={{ padding: 2 }}>
                    <FormatEditor type={type} format={NEW_FORMAT} conditions={conditions} onSaved={onAdded} />
                </Paper>
            )}
        </div>
    );
};

export default FormatSettings;
