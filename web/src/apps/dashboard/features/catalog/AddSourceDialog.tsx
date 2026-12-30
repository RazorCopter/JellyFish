import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import List from '@mui/material/List';
import ListItemButton from '@mui/material/ListItemButton';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type ChangeEvent, type FC, useCallback, useMemo, useState } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import { useAddIndexer, useIndexerCatalog, useIndexerTemplate } from '../../../modern/features/catalog/hooks';
import type { SourceChanges, SourceTemplate } from '../../../modern/features/catalog/types';
import { SourceForm } from './SourceEditor';

const PRIVACY_LABEL: Record<SourceTemplate['privacy'], string> = {
    public: 'JellyfishPrivacyPublic',
    'semi-private': 'JellyfishPrivacySemiPrivate',
    private: 'JellyfishPrivacyPrivate'
};

const MAX_SHOWN = 60;

const TemplateStep: FC<{ template: SourceTemplate, onBack: () => void, onClose: () => void }> = ({ template, onBack, onClose }) => {
    const { data: settings, error, isFetchedAfterMount } = useIndexerTemplate(template.id);
    const { mutate: add, isPending, error: saveError } = useAddIndexer(template.id);
    const onSave = useCallback((changes: SourceChanges, onSuccess: () => void) => add(changes, { onSuccess }), [ add ]);

    return (
        <>
            <DialogTitle sx={{ overflowWrap: 'anywhere' }}>{globalize.translate('JellyfishSourceAddTitle', template.name)}</DialogTitle>
            {error && (
                <>
                    <DialogContent><Alert severity='error'>{error.message}</Alert></DialogContent>
                    <DialogActions>
                        <Button variant='text' onClick={onBack}>{globalize.translate('ButtonBack')}</Button>
                        <Button variant='text' onClick={onClose}>{globalize.translate('ButtonCancel')}</Button>
                    </DialogActions>
                </>
            )}
            {!error && (settings && isFetchedAfterMount ?
                <SourceForm
                    settings={settings}
                    isPending={isPending}
                    error={saveError}
                    submitLabel={globalize.translate('Add')}
                    onBack={onBack}
                    onSave={onSave}
                    onClose={onClose}
                /> :
                <DialogContent><Loading /></DialogContent>)}
        </>
    );
};

const CatalogItem: FC<{ item: SourceTemplate, onChoose: (item: SourceTemplate) => void }> = ({ item, onChoose }) => {
    const onClick = useCallback(() => onChoose(item), [ item, onChoose ]);

    return (
        <ListItemButton divider onClick={onClick}>
            <ListItemText
                primary={(
                    <Stack direction='row' spacing={1} useFlexGap sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
                        <Typography component='span'>{item.name}</Typography>
                        {item.language && <Chip size='small' label={item.language} />}
                        <Chip size='small' variant='outlined' label={globalize.translate(PRIVACY_LABEL[item.privacy])} />
                    </Stack>
                )}
                secondary={item.description}
            />
        </ListItemButton>
    );
};

/** Sceglie una fonte dal catalogo di Prowlarr (Cardigann o integrata) e ne apre i campi di configurazione. */
const AddSourceDialog: FC<{ onClose: () => void }> = ({ onClose }) => {
    const { data: catalog, error, isLoading } = useIndexerCatalog(true);
    const [ query, setQuery ] = useState('');
    const [ chosen, setChosen ] = useState<SourceTemplate | null>(null);

    const onQuery = useCallback((e: ChangeEvent<HTMLInputElement>) => setQuery(e.target.value), []);
    const onBack = useCallback(() => setChosen(null), []);

    const filtered = useMemo(() => {
        if (!catalog) return [];
        const needle = query.trim().toLowerCase();
        if (!needle) return catalog;
        return catalog.filter(item =>
            item.name.toLowerCase().includes(needle)
            || item.id.toLowerCase().includes(needle)
            || (item.language?.toLowerCase().includes(needle) ?? false)
            || (item.description?.toLowerCase().includes(needle) ?? false)
        );
    }, [ catalog, query ]);

    return (
        <Dialog open onClose={onClose} fullWidth maxWidth='sm'>
            {chosen ? (
                <TemplateStep template={chosen} onBack={onBack} onClose={onClose} />
            ) : (
                <>
                    <DialogTitle>{globalize.translate('JellyfishAddCatalogSource')}</DialogTitle>
                    <DialogContent>
                        <Stack spacing={2} sx={{ marginTop: 1 }}>
                            <TextField
                                label={globalize.translate('JellyfishCatalogSearch')}
                                value={query}
                                onChange={onQuery}
                                name='catalogSearch'
                                autoComplete='off'
                                fullWidth
                            />
                            {isLoading && <Loading />}
                            {error && <Alert severity='error'>{error.message}</Alert>}
                            {!isLoading && !error && filtered.length === 0 && (
                                <Typography color='text.secondary'>{globalize.translate('JellyfishCatalogEmpty')}</Typography>
                            )}
                            {filtered.length > 0 && (
                                <List dense disablePadding sx={{ maxHeight: 360, overflow: 'auto' }}>
                                    {filtered.slice(0, MAX_SHOWN).map(item => <CatalogItem key={item.id} item={item} onChoose={setChosen} />)}
                                </List>
                            )}
                            {filtered.length > MAX_SHOWN && (
                                <Typography variant='body2' color='text.secondary'>
                                    {globalize.translate('JellyfishCatalogMore', String(MAX_SHOWN), String(filtered.length))}
                                </Typography>
                            )}
                        </Stack>
                    </DialogContent>
                    <DialogActions>
                        <Button variant='text' onClick={onClose}>{globalize.translate('ButtonCancel')}</Button>
                    </DialogActions>
                </>
            )}
        </Dialog>
    );
};

export default AddSourceDialog;
