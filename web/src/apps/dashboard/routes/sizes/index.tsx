import React from 'react';

import SizeSettings from '../../features/mediaSettings/SizeSettings';
import SettingsPage from '../../features/mediaSettings/SettingsPage';

export const Component = () => (
    <SettingsPage id='sizesPage' title='JellyfishSizes' help='JellyfishSizesHelp' content={SizeSettings} />
);

Component.displayName = 'SizesPage';
