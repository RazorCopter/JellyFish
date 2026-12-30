import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import FormControlLabel from '@mui/material/FormControlLabel';
import FormGroup from '@mui/material/FormGroup';
import LinearProgress from '@mui/material/LinearProgress';
import React, { type ChangeEvent, type FC, useCallback, useMemo, useState } from 'react';

import globalize from 'lib/globalize';

import { seasonName } from '../components/seasonName';
import { isRequestable, stateLabel } from '../components/stateLabel';
import { useCapabilities, useCatalogTitle, useRequestTitle } from '../hooks';
import type { CatalogSeason, CatalogTitle } from '../types';

interface SeasonChoiceProps {
    season: CatalogSeason;
    isAvailable: boolean;
    isChosen: boolean;
    onChange: (season: number, isChosen: boolean) => void;
}

const SeasonChoice: FC<SeasonChoiceProps> = ({ season, isAvailable, isChosen, onChange }) => {
    const { number } = season;
    const handleChange = useCallback((event: ChangeEvent<HTMLInputElement>) => onChange(number, event.target.checked), [ number, onChange ]);

    return (
        <FormControlLabel
            control={<Checkbox checked={isChosen} disabled={!isAvailable} onChange={handleChange} />}
            label={isAvailable ? seasonName(number) : `${seasonName(number)} · ${stateLabel(season)}`}
        />
    );
};

/** Conferma per un film, scelta delle stagioni per una serie. Usa la richiesta della scheda, con gli stessi permessi e limiti. */
const RequestDialog: FC<{ title: CatalogTitle, onClose: () => void }> = ({ title, onClose }) => {
    const isSeries = title.type === 'series';
    const { data: capabilities } = useCapabilities();
    const { data: known, isPending: isLoading, error: loadError } = useCatalogTitle(title, isSeries);
    const { mutateAsync, isPending: isSending } = useRequestTitle(title);
    const [ excluded, setExcluded ] = useState<number[]>([ 0 ]);
    const [ error, setError ] = useState<string>();

    const canManage = Boolean(capabilities?.canManage);
    const { seasons, available, regular } = useMemo(() => {
        const all = [ ...(known?.seasons ?? []) ].sort((a, b) => (a.number || Infinity) - (b.number || Infinity));
        const requestable = all.filter(season => !season.isPending && isRequestable(season, canManage)).map(season => season.number);
        return { seasons: all, available: requestable, regular: requestable.filter(number => number > 0) };
    }, [ canManage, known ]);
    const chosen = useMemo(() => available.filter(number => !excluded.includes(number)), [ available, excluded ]);
    const hasAll = regular.length > 0 && regular.every(number => chosen.includes(number));

    const onSeason = useCallback((number: number, isChosen: boolean) => {
        setExcluded(list => (isChosen ? list.filter(n => n !== number) : [ ...list, number ]));
    }, []);
    const onAll = useCallback((event: ChangeEvent<HTMLInputElement>) => {
        const isChosen = event.target.checked;
        setExcluded(list => (isChosen ? list.filter(n => n === 0) : [ ...new Set([ ...list, ...regular ]) ]));
    }, [ regular ]);

    const onConfirm = useCallback(async () => {
        setError(undefined);
        try {
            if (!isSeries) {
                await mutateAsync({});
            } else {
                // La serie intera comprende le stagioni future, ma non gli speciali
                if (hasAll) await mutateAsync({});
                for (const season of hasAll ? chosen.filter(number => number === 0) : chosen) {
                    await mutateAsync({ season });
                }
            }
            onClose();
        } catch (e) {
            setError((e as Error).message);
        }
    }, [ chosen, hasAll, isSeries, mutateAsync, onClose ]);

    return (
        <Dialog open onClose={onClose} fullWidth maxWidth='xs' aria-labelledby='requestDialogTitle'>
            <DialogTitle id='requestDialogTitle'>{globalize.translate('JellyfishRequestTitle', title.title)}</DialogTitle>
            <DialogContent>
                {(error || loadError) && <Alert severity='error' sx={{ marginBottom: 2 }}>{error || loadError?.message}</Alert>}
                {!isSeries && globalize.translate('JellyfishRequestConfirm')}
                {isSeries && isLoading && <LinearProgress />}
                {isSeries && !isLoading && !loadError && !available.length && globalize.translate('JellyfishNothingToRequest')}
                {isSeries && available.length > 0 && (
                    <>
                        {globalize.translate('JellyfishRequestSeasons')}
                        <FormGroup sx={{ marginTop: 1 }}>
                            {regular.length > 1 && (
                                <FormControlLabel
                                    control={<Checkbox checked={hasAll} indeterminate={!hasAll && chosen.some(number => number > 0)} onChange={onAll} />}
                                    label={globalize.translate('JellyfishAllSeasons')}
                                />
                            )}
                            {seasons.map(season => (
                                <SeasonChoice
                                    key={season.number}
                                    season={season}
                                    isAvailable={available.includes(season.number)}
                                    isChosen={chosen.includes(season.number)}
                                    onChange={onSeason}
                                />
                            ))}
                        </FormGroup>
                    </>
                )}
            </DialogContent>
            <DialogActions>
                <Button onClick={onClose} color='inherit'>{globalize.translate('ButtonCancel')}</Button>
                <Button variant='contained' onClick={onConfirm} disabled={isSending || (isSeries && !chosen.length)}>
                    {globalize.translate('JellyfishRequest')}
                </Button>
            </DialogActions>
        </Dialog>
    );
};

export default RequestDialog;
