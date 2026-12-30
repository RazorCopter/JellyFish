import React from 'react';

import FormatSettings from '../../features/mediaSettings/FormatSettings';
import SettingsPage from '../../features/mediaSettings/SettingsPage';

export const Component = () => (
    <SettingsPage id='formatsPage' title='JellyfishFormats' help='JellyfishFormatsHelp' content={FormatSettings} />
);

Component.displayName = 'FormatsPage';
