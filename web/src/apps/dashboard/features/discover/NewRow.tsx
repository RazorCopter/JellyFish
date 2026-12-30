import Autocomplete from '@mui/material/Autocomplete';
import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import React, { type ChangeEvent, type FC, type FormEvent, type SyntheticEvent, useCallback, useEffect, useMemo, useState } from 'react';

import { useConfiguration } from 'hooks/useConfiguration';
import globalize from 'lib/globalize';

import { useDiscoverCompanies, useDiscoverGenres } from '../../../modern/features/catalog/hooks';
import { SelectSetting } from '../mediaSettings/Fields';
import { type Choice, type RowDraft, useChoices } from './hooks';
import { useRegions } from './RegionSettings';
import { OWN_ROWS, rowTypeLabel } from './rowTypes';

const SEARCH_DELAY_MS = 400;
const NONE: Choice[] = [];

const optionLabel = (option: Choice) => option.Name;
const isSameOption = (a: Choice, b: Choice) => a.Id === b.Id;
// La scelta l'ha gia' fatta TMDB
const keepAll = (options: Choice[]) => options;

/** Il testo, un attimo dopo l'ultimo tasto. */
const useSettled = (text: string) => {
    const [ settled, setSettled ] = useState(text);
    useEffect(() => {
        const timer = setTimeout(() => setSettled(text), SEARCH_DELAY_MS);
        return () => clearTimeout(timer);
    }, [ text ]);
    return settled.trim();
};

/** Da dove vengono le voci fra cui scegliere, secondo il tipo di riga. */
const useOptions = (type: string, text: string, region: string) => {
    const kind = type.startsWith('series') ? 'series' : 'movie';
    const isGenre = type.endsWith('-genre');
    const isNetwork = type === 'series-network';
    const isStreaming = type.endsWith('-streaming');
    const byName = type.endsWith('-keyword') ? 'keyword' : 'studio';
    const hasNames = byName === 'keyword' || type === 'movies-studio';
    const { data: genres } = useDiscoverGenres(kind, isGenre);
    const { data: networks } = useDiscoverCompanies('series', isNetwork);
    const { data: found } = useChoices(byName, { query: text }, hasNames && Boolean(text));
    const { data: services } = useChoices(`streaming-${kind}`, { region }, isStreaming && Boolean(region));

    return useMemo(() => {
        if (hasNames) return found ?? NONE;
        if (isStreaming) return services ?? NONE;
        return ((isGenre ? genres : networks) ?? []).map(({ id, name }) => ({ Id: id, Name: name }));
    }, [ found, genres, hasNames, isGenre, isStreaming, networks, services ]);
};

interface NewRowProps {
    types: string[];
    region: string;
    onAdd: (row: RowDraft) => void;
}

/** Riga nuova, dei tipi che ha Seerr. Si salva insieme alle altre. */
const NewRow: FC<NewRowProps> = ({ types, region: savedRegion, onAdd }) => {
    const [ type, setType ] = useState(types[0]);
    const [ title, setTitle ] = useState('');
    const [ search, setSearch ] = useState('');
    // Finche' non se ne sceglie un altro vale il paese salvato, che puo' cambiare a pagina aperta;
    // vuoto = quello dei metadati del server. La riga lo porta scritto: DiscoverService legge i primi due caratteri.
    const [ ownRegion, setOwnRegion ] = useState<string>();
    const { data: configuration } = useConfiguration();
    const region = ownRegion ?? (savedRegion || configuration?.MetadataCountryCode || '');
    const [ text, setText ] = useState('');
    const [ chosen, setChosen ] = useState<Choice[]>(NONE);
    const regions = useRegions();
    const isSearch = type === 'search';
    const isStreaming = type.endsWith('-streaming');
    const isMultiple = isStreaming || type.endsWith('-keyword');
    const isByName = type.endsWith('-keyword') || type === 'movies-studio';
    const needsRegion = isStreaming && !region;
    const settled = useSettled(text);
    const options = useOptions(type, settled, region);
    const typeOptions = useMemo(() => OWN_ROWS.filter(own => types.includes(own)).map(own => ({ value: own, label: rowTypeLabel(own) })), [ types ]);

    const onType = useCallback((_: string, value: unknown) => {
        setType(String(value));
        setChosen(NONE);
        setText('');
    }, []);
    const onRegion = useCallback((_: string, value: unknown) => {
        setOwnRegion(String(value));
        setChosen(NONE);
    }, []);
    const onTitle = useCallback((e: ChangeEvent<HTMLInputElement>) => setTitle(e.target.value), []);
    const onSearch = useCallback((e: ChangeEvent<HTMLInputElement>) => setSearch(e.target.value), []);
    const onText = useCallback((_: SyntheticEvent, value: string) => setText(value), []);
    const onChosen = useCallback((_: SyntheticEvent, value: Choice | Choice[] | null) => setChosen([ value ?? [] ].flat()), []);
    const help = (needsRegion && 'JellyfishRowPickRegion') || (isByName && 'JellyfishRowTypeToSearch');
    const renderInput = useCallback((params: object) => (
        <TextField {...params} label={globalize.translate('JellyfishRowContent')} helperText={help ? globalize.translate(help) : undefined} />
    ), [ help ]);

    const ids = chosen.map(choice => choice.Id);
    const list = isStreaming ? `${region},${ids.join('|')}` : ids.join(',');
    const data = isSearch ? search.trim() : list;
    const isReady = Boolean(title.trim()) && (isSearch ? Boolean(data) : !needsRegion && ids.length > 0);
    const onSubmit = useCallback((e: FormEvent) => {
        e.preventDefault();
        onAdd({ Id: 0, Type: type, Enabled: true, Title: title.trim(), Data: data });
        setTitle('');
        setSearch('');
        setText('');
        setChosen(NONE);
    }, [ data, onAdd, title, type ]);

    return (
        <form onSubmit={onSubmit}>
            <Stack spacing={2}>
                <Typography variant='h3'>{globalize.translate('JellyfishNewRow')}</Typography>
                <SelectSetting name='rowType' label={globalize.translate('JellyfishConditionType')} value={type} options={typeOptions} onChange={onType} />
                <TextField name='rowTitle' label={globalize.translate('LabelTitle')} value={title} onChange={onTitle} slotProps={{ htmlInput: { maxLength: 100 } }} autoComplete='off' fullWidth />
                {isStreaming && <SelectSetting name='rowRegion' label={globalize.translate('JellyfishStreamingRegion')} value={region} options={regions} onChange={onRegion} />}
                {isSearch ? (
                    <TextField name='rowSearch' label={globalize.translate('JellyfishRowSearch')} value={search} onChange={onSearch} slotProps={{ htmlInput: { maxLength: 200 } }} autoComplete='off' fullWidth />
                ) : (
                    <Autocomplete
                        key={`${type}-${region}`}
                        multiple={isMultiple}
                        disabled={needsRegion}
                        options={options}
                        value={isMultiple ? chosen : chosen[0] ?? null}
                        onChange={onChosen}
                        onInputChange={onText}
                        getOptionLabel={optionLabel}
                        isOptionEqualToValue={isSameOption}
                        filterOptions={isByName ? keepAll : undefined}
                        renderInput={renderInput}
                    />
                )}
                <Button type='submit' variant='outlined' disabled={!isReady}>{globalize.translate('Add')}</Button>
            </Stack>
        </form>
    );
};

export default NewRow;
