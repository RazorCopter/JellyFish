import Typography from '@mui/material/Typography';
import React, { type FC } from 'react';

import globalize from 'lib/globalize';
import { getDisplayDateTime } from 'scripts/datetime';

import type { SourceProblem } from '../../../modern/features/catalog/types';

export const reasonOf = ({ kind }: SourceProblem) => globalize.translate(`JellyfishSourceProblem.${kind}`);

/** Il motivo in chiaro; sotto, con le parole del motore, cio' che puo' servire a capire. */
const SourceProblemText: FC<{ problem: SourceProblem }> = ({ problem }) => (
    <>
        <Typography variant='body2'>
            {globalize.translate('JellyfishSourceLastError', getDisplayDateTime(problem.when), reasonOf(problem))}
        </Typography>
        {problem.detail && <Typography variant='caption' sx={{ display: 'block', overflowWrap: 'anywhere' }}>{problem.detail}</Typography>}
    </>
);

export default SourceProblemText;
