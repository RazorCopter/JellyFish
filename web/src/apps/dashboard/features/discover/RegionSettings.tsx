import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import React, { type FC, type FormEvent, useCallback, useMemo } from 'react';

import Loading from 'components/loading/LoadingComponent';
import globalize from 'lib/globalize';

import MultiSelect from '../../../modern/features/catalog/components/MultiSelect';
import { byLabel, languageName, regionName } from '../../../modern/features/catalog/names';
import { useCountries } from '../libraries/api/useCountries';
import { useCultures } from '../libraries/api/useCultures';
import { SelectSetting } from '../mediaSettings/Fields';
import { useDraft } from '../mediaSettings/hooks';
import { type DiscoverSettings, useDiscoverSettings, useSaveDiscover } from './hooks';

/** I paesi che il server conosce, con il nome nella lingua dell'interfaccia. */
export const useRegions = () => {
    const { data: countries } = useCountries();
    return useMemo(() => [ ...new Set((countries ?? []).map(country => country.TwoLetterISORegionName ?? '')) ]
        .filter(code => /^[A-Z]{2}$/.test(code))
        .map(code => ({ value: code, label: regionName(code) }))
        .sort(byLabel), [ countries ]);
};

const RegionForm: FC<{ settings: DiscoverSettings }> = ({ settings }) => {
    const { draft, setField } = useDraft(settings);
    const save = useSaveDiscover<DiscoverSettings>('Settings');
    const regions = useRegions();
    const { data: cultures } = useCultures();
    const languages = useMemo(() => [ ...new Set((cultures ?? []).map(culture => culture.TwoLetterISOLanguageName ?? '')) ]
        .filter(code => /^[a-z]{2}$/.test(code))
        .map(code => ({ value: code, label: languageName(code) }))
        .sort(byLabel), [ cultures ]);
    const options = useMemo(() => [ { value: '', label: globalize.translate('JellyfishAnyRegion') }, ...regions ], [ regions ]);
    const streaming = useMemo(() => [ { value: '', label: globalize.translate('JellyfishServerRegion') }, ...regions ], [ regions ]);
    const onSubmit = useCallback((e: FormEvent) => {
        e.preventDefault();
        save.mutate(draft);
    }, [ draft, save ]);

    return (
        <form onSubmit={onSubmit}>
            <Stack spacing={2}>
                <Typography variant='h2'>{globalize.translate('JellyfishRegions')}</Typography>
                <SelectSetting name='DiscoverRegion' label={globalize.translate('JellyfishDiscoverRegion')} value={draft.DiscoverRegion ?? ''} options={options} onChange={setField} help={globalize.translate('JellyfishDiscoverRegionHelp')} />
                <SelectSetting name='StreamingRegion' label={globalize.translate('JellyfishStreamingRegion')} value={draft.StreamingRegion ?? ''} options={streaming} onChange={setField} help={globalize.translate('JellyfishStreamingRegionHelp')} />
                <MultiSelect name='OriginalLanguage' label={globalize.translate('JellyfishOriginalLanguage')} value={draft.OriginalLanguage ?? ''} separator='|' choices={languages} onChange={setField} help={globalize.translate('JellyfishOriginalLanguageHelp')} />
                {save.isError && <Alert role='status' severity='error'>{save.error.message}</Alert>}
                {save.isSuccess && <Alert role='status' severity='success'>{globalize.translate('SettingsSaved')}</Alert>}
                <Button type='submit' size='large' disabled={save.isPending}>{globalize.translate('Save')}</Button>
            </Stack>
        </form>
    );
};

const RegionSettings = () => {
    const { data, error } = useDiscoverSettings();

    // Una rilettura fallita non toglie il modulo: porterebbe via le modifiche
    if (error && !data) return <Alert severity='error'>{error.message}</Alert>;
    return data ? <RegionForm settings={data} /> : <Loading />;
};

export default RegionSettings;
