import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Paper from '@mui/material/Paper';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback, useMemo, useState } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import DeleteButton from './DeleteButton';
import { SelectSetting } from './Fields';
import { useDefaultProfile, useSaveDefaultProfile, useSettings, useTemplate } from './hooks';
import ProfileEditor from './ProfileEditor';
import SettingsPanel from './SettingsPanel';
import TitleProfiles from './TitleProfiles';
import type { QualityProfile, SettingsType } from './types';

const ProfileSettings: FC<{ type: SettingsType }> = ({ type }) => {
    const { data: profiles, error } = useSettings<QualityProfile[]>(type, 'Profiles');
    const { data: template, error: templateError } = useTemplate(type, 'Profiles');
    const { data: standard, error: standardError } = useDefaultProfile(type);
    const { mutate: saveDefault, isSuccess, isPending, error: failure } = useSaveDefaultProfile(type);
    const [ isAdding, setIsAdding ] = useState(false);

    const options = useMemo(() => (profiles ?? []).map(({ id, name }) => ({ value: id, label: name })), [ profiles ]);
    const onDefault = useCallback((_: string, id: unknown) => saveDefault(Number(id)), [ saveDefault ]);
    const onAdd = useCallback(() => setIsAdding(value => !value), []);
    const onAdded = useCallback(() => setIsAdding(false), []);

    const problem = error ?? templateError ?? standardError;
    if (problem) return <Alert severity='error'>{problem.message}</Alert>;
    if (!profiles || !template || !standard) return <Loading />;

    return (
        <>
            <div>
                <SelectSetting name='default' label={globalize.translate('JellyfishDefaultProfile')} value={standard.Id} options={options} onChange={onDefault} disabled={isPending} />
                {isSuccess && <Alert role='status' severity='success' sx={{ marginTop: 2 }}>{globalize.translate('SettingsSaved')}</Alert>}
                {failure && <Alert role='status' severity='error' sx={{ marginTop: 2 }}>{failure.message}</Alert>}
            </div>
            <div>
                <Typography variant='h2' sx={{ marginBottom: 2 }}>{globalize.translate('JellyfishProfiles')}</Typography>
                {profiles.map(profile => (
                    <SettingsPanel key={profile.id} name={profile.name} note={profile.id === standard.Id ? globalize.translate('JellyfishDefaultProfileShort') : undefined}>
                        <ProfileEditor type={type} profile={profile} languages={template.languages} />
                        <DeleteButton type={type} kind='Profiles' id={profile.id} name={profile.name} />
                    </SettingsPanel>
                ))}
                <Button variant='outlined' onClick={onAdd} aria-expanded={isAdding} sx={{ marginY: 2 }}>{globalize.translate('JellyfishNewProfile')}</Button>
                {isAdding && (
                    <Paper sx={{ padding: 2 }}>
                        <ProfileEditor type={type} profile={template.profile} languages={template.languages} onSaved={onAdded} />
                    </Paper>
                )}
            </div>
            <TitleProfiles type={type} profiles={profiles} />
        </>
    );
};

export default ProfileSettings;
