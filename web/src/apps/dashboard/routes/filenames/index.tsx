import React from 'react';

import FileSettings from '../../features/mediaSettings/FileSettings';
import SettingsPage from '../../features/mediaSettings/SettingsPage';

export const Component = () => (
    <SettingsPage id='filenamesPage' title='JellyfishFiles' help='JellyfishFilesHelp' content={FileSettings} />
);

Component.displayName = 'FilenamesPage';
