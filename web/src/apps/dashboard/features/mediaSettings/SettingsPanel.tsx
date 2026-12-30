import ExpandMore from '@mui/icons-material/ExpandMore';
import Accordion from '@mui/material/Accordion';
import AccordionDetails from '@mui/material/AccordionDetails';
import AccordionSummary from '@mui/material/AccordionSummary';
import Typography from '@mui/material/Typography';
import React, { type FC, type PropsWithChildren } from 'react';

const TRANSITION = { transition: { unmountOnExit: true } };

/** Una voce di un elenco: chiudendola, le modifiche non salvate si perdono. */
const SettingsPanel: FC<PropsWithChildren<{ name: string, note?: string }>> = ({ name, note, children }) => (
    <Accordion slotProps={TRANSITION}>
        <AccordionSummary expandIcon={<ExpandMore />}>
            <Typography>{name}{note ? ` · ${note}` : ''}</Typography>
        </AccordionSummary>
        <AccordionDetails>{children}</AccordionDetails>
    </Accordion>
);

export default SettingsPanel;
