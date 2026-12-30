import React from 'react';

import ProfileSettings from '../../features/mediaSettings/ProfileSettings';
import SettingsPage from '../../features/mediaSettings/SettingsPage';

export const Component = () => (
    <SettingsPage id='qualityPage' title='JellyfishQuality' help='JellyfishQualityHelp' content={ProfileSettings} />
);

Component.displayName = 'QualityPage';
