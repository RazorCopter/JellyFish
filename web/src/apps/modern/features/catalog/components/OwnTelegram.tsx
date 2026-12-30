import ExpandMore from '@mui/icons-material/ExpandMore';
import Accordion from '@mui/material/Accordion';
import AccordionDetails from '@mui/material/AccordionDetails';
import AccordionSummary from '@mui/material/AccordionSummary';
import Typography from '@mui/material/Typography';
import React from 'react';

import globalize from 'lib/globalize';

import { useOwnTelegram } from '../telegram';
import TelegramChatForm from './TelegramChatForm';

const TRANSITION = { transition: { unmountOnExit: true } };

/** La chat Telegram di chi guarda, se l'amministratore ha acceso le notifiche. */
const OwnTelegram = () => {
    const { data } = useOwnTelegram();

    if (!data?.Enabled) return null;

    return (
        <Accordion slotProps={TRANSITION} sx={{ '&&': { marginTop: 4 } }}>
            <AccordionSummary expandIcon={<ExpandMore />}>
                <Typography>{globalize.translate('JellyfishTelegramMine')}</Typography>
            </AccordionSummary>
            <AccordionDetails>
                <TelegramChatForm
                    path='Mine'
                    chat={data.Chat}
                    choices={data.Choices}
                    help={data.BotName ? globalize.translate('JellyfishTelegramMineHelp', `@${data.BotName}`) : globalize.translate('JellyfishTelegramUserHelp')}
                    canTest
                />
            </AccordionDetails>
        </Accordion>
    );
};

export default OwnTelegram;
