import Alert from '@mui/material/Alert';
import React, { type FC, useCallback } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import SettingsForm from '../catalog/SettingsForm';
import { CheckSetting, NumberSetting, SelectSetting, TextSetting } from './Fields';
import { useDraft, useSaveSettings, useSettings } from './hooks';
import NamingSettings from './NamingSettings';
import type { SettingsType, Values } from './types';

const propers = () => [
    { value: 'preferAndUpgrade', label: globalize.translate('JellyfishPropersUpgrade') },
    { value: 'doNotUpgrade', label: globalize.translate('JellyfishPropersNoUpgrade') },
    { value: 'doNotPrefer', label: globalize.translate('JellyfishPropersNoPrefer') }
];

const FileManagement: FC<{ type: SettingsType, saved: Values }> = ({ type, saved }) => {
    const { draft, setField } = useDraft(saved);
    const { mutateAsync: save } = useSaveSettings<Values>(type, 'Files');
    const onSave = useCallback(async () => {
        await save(draft);
    }, [ draft, save ]);
    const emptyFolders = type === 'movie' ? 'createEmptyMovieFolders' : 'createEmptySeriesFolders';
    const unmonitor = type === 'movie' ? 'autoUnmonitorPreviouslyDownloadedMovies' : 'autoUnmonitorPreviouslyDownloadedEpisodes';

    return (
        <SettingsForm title={globalize.translate('JellyfishFileManagement')} onSave={onSave}>
            <SelectSetting name='downloadPropersAndRepacks' label={globalize.translate('JellyfishPropers')} value={draft.downloadPropersAndRepacks} options={propers()} onChange={setField} />
            <CheckSetting name='copyUsingHardlinks' label={globalize.translate('JellyfishHardlinks')} value={draft.copyUsingHardlinks} onChange={setField} />
            <CheckSetting name={emptyFolders} label={globalize.translate('JellyfishCreateEmptyFolders')} value={draft[emptyFolders]} onChange={setField} />
            <CheckSetting name='deleteEmptyFolders' label={globalize.translate('JellyfishDeleteEmptyFolders')} value={draft.deleteEmptyFolders} onChange={setField} />
            <CheckSetting name={unmonitor} label={globalize.translate('JellyfishUnmonitorDeleted')} value={draft[unmonitor]} onChange={setField} />
            <CheckSetting name='importExtraFiles' label={globalize.translate('JellyfishExtraFiles')} value={draft.importExtraFiles} onChange={setField} />
            {draft.importExtraFiles && (
                <TextSetting name='extraFileExtensions' label={globalize.translate('JellyfishExtraExtensions')} value={draft.extraFileExtensions} onChange={setField} />
            )}
            <TextSetting name='recycleBin' label={globalize.translate('JellyfishRecycleBin')} help={globalize.translate('JellyfishRecycleBinHelp')} value={draft.recycleBin} onChange={setField} />
            <NumberSetting name='recycleBinCleanupDays' label={globalize.translate('JellyfishRecycleBinDays')} value={draft.recycleBinCleanupDays} onChange={setField} min={0} step={1} required />
            <NumberSetting
                name='minimumFreeSpaceWhenImporting'
                label={globalize.translate('JellyfishMinimumFreeSpace')}
                value={draft.minimumFreeSpaceWhenImporting}
                onChange={setField}
                min={100}
                step={1}
                required
            />
            <CheckSetting name='setPermissionsLinux' label={globalize.translate('JellyfishSetPermissions')} value={draft.setPermissionsLinux} onChange={setField} />
            {draft.setPermissionsLinux && (
                <>
                    <TextSetting name='chmodFolder' label={globalize.translate('JellyfishFolderMode')} value={draft.chmodFolder} onChange={setField} required />
                    <TextSetting name='chownGroup' label={globalize.translate('JellyfishFolderGroup')} value={draft.chownGroup} onChange={setField} />
                </>
            )}
        </SettingsForm>
    );
};

const FileSettings: FC<{ type: SettingsType }> = ({ type }) => {
    const { data: naming, error } = useSettings<Values>(type, 'Naming');
    const { data: files, error: filesError } = useSettings<Values>(type, 'Files');

    const problem = error ?? filesError;
    if (problem) return <Alert severity='error'>{problem.message}</Alert>;
    if (!naming || !files) return <Loading />;

    return (
        <>
            <NamingSettings type={type} saved={naming} />
            <FileManagement type={type} saved={files} />
        </>
    );
};

export default FileSettings;
