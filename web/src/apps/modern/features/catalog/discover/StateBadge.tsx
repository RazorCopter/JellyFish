import Check from '@mui/icons-material/Check';
import Download from '@mui/icons-material/Download';
import Notifications from '@mui/icons-material/Notifications';
import PriorityHigh from '@mui/icons-material/PriorityHigh';
import Remove from '@mui/icons-material/Remove';
import Schedule from '@mui/icons-material/Schedule';
import React, { type FC } from 'react';

import type { CatalogTitle } from '../types';

const ICONS = {
    available: Check,
    partial: Remove,
    downloading: Download,
    requested: Schedule,
    failed: PriorityHigh,
    pending: Notifications
};

/** Spunta, orologio, campanella: lo stato in un angolo della locandina, come in Seerr. Il testo e' nel collegamento. */
const StateBadge: FC<{ title: CatalogTitle }> = ({ title }) => {
    const state = title.isPending ? 'pending' : title.state;
    if (state === 'missing') return null;

    const StateIcon = ICONS[state];
    return <span className={`seerrState seerrState-${state}`}><StateIcon aria-hidden /></span>;
};

export default StateBadge;
