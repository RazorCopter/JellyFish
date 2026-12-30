import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useMemo } from 'react';

import globalize from 'lib/globalize';

import SettingsForm from '../catalog/SettingsForm';
import { CheckSetting, NumberSetting, SelectSetting, TextSetting } from './Fields';
import { useDraft, useSaveSettings } from './hooks';
import { itemId, itemName } from './profileItems';
import QualityList from './QualityList';
import type { ProfileTemplate, QualityProfile, SettingsType } from './types';

interface ProfileEditorProps {
    type: SettingsType;
    profile: QualityProfile;
    languages: ProfileTemplate['languages'];
    onSaved?: () => void;
}

const ProfileEditor: FC<ProfileEditorProps> = ({ type, profile, languages, onSaved }) => {
    const { draft, setDraft, setField } = useDraft(profile);
    const { mutateAsync: save } = useSaveSettings<QualityProfile>(type, 'Profiles', profile.id);

    const onSave = useCallback(async () => {
        await save(draft);
        onSaved?.();
    }, [ draft, onSaved, save ]);
    const onLanguage = useCallback((_: string, id: unknown) => {
        setDraft(current => ({ ...current, language: languages.find(language => language.id === id) }));
    }, [ languages, setDraft ]);
    const onScore = useCallback((format: string, score: unknown) => setDraft(current => ({
        ...current,
        formatItems: current.formatItems.map(item => (String(item.format) === format ? { ...item, score: Number(score ?? 0) } : item))
    })), [ setDraft ]);

    const cutoffs = useMemo(() => draft.items
        .filter(item => item.allowed)
        .map(item => ({ value: itemId(item), label: itemName(item) }))
        .reverse(), [ draft.items ]);
    const languageOptions = useMemo(() => languages.map(({ id, name }) => ({ value: id, label: name })), [ languages ]);

    return (
        <SettingsForm onSave={onSave}>
            <TextSetting name='name' label={globalize.translate('LabelName')} value={draft.name} onChange={setField} required />
            {draft.language && languages.length > 0 && (
                <SelectSetting name='language' label={globalize.translate('JellyfishProfileLanguage')} value={draft.language.id} options={languageOptions} onChange={onLanguage} />
            )}
            <CheckSetting name='upgradeAllowed' label={globalize.translate('JellyfishUpgradeAllowed')} value={draft.upgradeAllowed} onChange={setField} />
            <SelectSetting name='cutoff' label={globalize.translate('JellyfishCutoff')} value={draft.cutoff} options={cutoffs} onChange={setField} disabled={!draft.upgradeAllowed} />
            <div>
                <Typography variant='h3'>{globalize.translate('JellyfishQualities')}</Typography>
                <Typography variant='body2' color='text.secondary'>{globalize.translate('JellyfishQualitiesHelp')}</Typography>
                <QualityList items={draft.items} setProfile={setDraft} />
            </div>
            <Typography variant='h3'>{globalize.translate('JellyfishScores')}</Typography>
            {draft.formatItems.length ? (
                <>
                    {draft.formatItems.map(({ format, name, score }) => (
                        <NumberSetting key={format} name={String(format)} label={name} value={score} onChange={onScore} step={1} required />
                    ))}
                    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
                        <NumberSetting name='minFormatScore' label={globalize.translate('JellyfishMinFormatScore')} value={draft.minFormatScore} onChange={setField} step={1} required />
                        <NumberSetting
                            name='cutoffFormatScore'
                            label={globalize.translate('JellyfishCutoffFormatScore')}
                            value={draft.cutoffFormatScore}
                            onChange={setField}
                            step={1}
                            disabled={!draft.upgradeAllowed}
                            required
                        />
                        <NumberSetting
                            name='minUpgradeFormatScore'
                            label={globalize.translate('JellyfishMinUpgradeFormatScore')}
                            value={draft.minUpgradeFormatScore}
                            onChange={setField}
                            min={1}
                            step={1}
                            disabled={!draft.upgradeAllowed}
                            required
                        />
                    </Stack>
                </>
            ) : <Typography color='text.secondary'>{globalize.translate('JellyfishNoFormats')}</Typography>}
        </SettingsForm>
    );
};

export default ProfileEditor;
