import Alert from '@mui/material/Alert';
import React from 'react';

import globalize from 'lib/globalize';

import { catalogClient } from '..';

const DemoNotice = () => (
    catalogClient.isDemo ?
        <Alert role='note' severity='info' sx={{ marginBottom: 2 }}>{globalize.translate('JellyfishDemoData')}</Alert> :
        null
);

export default DemoNotice;
