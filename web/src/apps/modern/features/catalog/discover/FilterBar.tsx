// Filtri e ordinamento come in Seerr 3.5.2 (src/components/Discover/FilterSlideover). MIT License, Copyright (c) 2020 sct: vedi LICENSE.seerr.
import FilterList from '@mui/icons-material/FilterList';
import Button from '@mui/material/Button';
import MenuItem from '@mui/material/MenuItem';
import TextField from '@mui/material/TextField';
import { useQuery } from '@tanstack/react-query';
import React, { type ChangeEvent, type FC, type FormEvent, useCallback, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';

import globalize from 'lib/globalize';

import MultiSelect from '../components/MultiSelect';
import { useDiscoverGenres } from '../hooks';
import { call } from '../httpCatalogClient';
import { byLabel, COMMON_LANGUAGES, languageName } from '../names';
import { CATALOG_KEY } from '../queryKey';
import type { DiscoverFilter, DiscoverFilterName, TitleType } from '../types';
import { FILTER_NAMES, filteredUrl } from './links';

const DEFAULT_SORT = 'popularity.desc';
const SORTS: [ string, string ][] = [
    [ DEFAULT_SORT, 'JellyfishSortPopularity' ],
    [ 'date.desc', 'JellyfishSortNewest' ],
    [ 'date.asc', 'JellyfishSortOldest' ],
    [ 'score.desc', 'JellyfishSortScore' ],
    [ 'title.asc', 'JellyfishSortTitle' ]
];

/** Il tipo del campo e i suoi limiti, che sono quelli del server. */
const FIELDS: { name: DiscoverFilterName, label: string, type: 'date' | 'number', max?: number, step?: number }[] = [
    { name: 'from', label: 'JellyfishFilterFrom', type: 'date' },
    { name: 'to', label: 'JellyfishFilterTo', type: 'date' },
    { name: 'minScore', label: 'JellyfishFilterScore', type: 'number', max: 10, step: 0.5 },
    { name: 'minVotes', label: 'JellyfishFilterVotes', type: 'number', max: 1_000_000 },
    { name: 'minRuntime', label: 'JellyfishFilterMinRuntime', type: 'number', max: 1000 },
    { name: 'maxRuntime', label: 'JellyfishFilterMaxRuntime', type: 'number', max: 1000 }
];

const useServices = (type: TitleType, enabled: boolean) => useQuery({
    queryKey: [ CATALOG_KEY, 'StreamingServices', type ],
    queryFn: () => call<{ Id: number, Name: string }[]>(`/Jellyfish/Discover/Choices/streaming-${type}`),
    enabled,
    staleTime: Infinity
});

/** Sopra un elenco completo di film o serie. Si applica tutto insieme, e resta nell'indirizzo. */
const FilterBar: FC<{ type: TitleType, filter: DiscoverFilter }> = ({ type, filter }) => {
    const navigate = useNavigate();
    const count = Object.keys(filter).filter(name => name !== 'sort').length;
    const [ isOpen, setIsOpen ] = useState(false);
    const [ draft, setDraft ] = useState(filter);
    const [ applied, setApplied ] = useState(filter);
    // L'indirizzo e' cambiato: la bozza ne segue solo i campi diversi, gli altri possono essere scritti a meta'
    const changed = FILTER_NAMES.filter(name => applied[name] !== filter[name]);
    if (changed.length > 0) {
        setApplied(filter);
        setDraft(current => ({ ...current, ...Object.fromEntries(changed.map(name => [ name, filter[name] ])) }));
    }
    const { data: genres } = useDiscoverGenres(type, isOpen);
    const { data: services } = useServices(type, isOpen);

    const apply = useCallback((value: DiscoverFilter) => {
        const chosen = Object.fromEntries(Object.entries(value).filter(([ name, text ]) => text && !(name === 'sort' && text === DEFAULT_SORT)));
        navigate(filteredUrl(type === 'series' ? 'series' : 'movies', chosen), { replace: true });
    }, [ navigate, type ]);
    const setField = useCallback((name: string, value: string) => setDraft(current => ({ ...current, [name]: value })), []);
    const onField = useCallback((e: ChangeEvent<HTMLInputElement>) => setField(e.target.name, e.target.value), [ setField ]);
    const onSort = useCallback((e: ChangeEvent<HTMLInputElement>) => apply({ ...filter, sort: e.target.value }), [ apply, filter ]);
    const onToggle = useCallback(() => setIsOpen(current => !current), []);
    const onReset = useCallback(() => {
        setDraft({ sort: filter.sort });
        setIsOpen(false);
        apply({ sort: filter.sort });
    }, [ apply, filter.sort ]);
    const onSubmit = useCallback((e: FormEvent) => {
        e.preventDefault();
        setIsOpen(false);
        apply(draft);
    }, [ apply, draft ]);

    const genreChoices = useMemo(() => (genres ?? []).map(genre => ({ value: String(genre.id), label: genre.name })), [ genres ]);
    const serviceChoices = useMemo(() => (services ?? []).map(service => ({ value: String(service.Id), label: service.Name })), [ services ]);
    const languages = useMemo(() => [
        { value: 'all', label: globalize.translate('JellyfishAnyLanguage') },
        ...COMMON_LANGUAGES.map(code => ({ value: code, label: languageName(code) })).sort(byLabel)
    ], []);

    return (
        <div className='seerrFilters'>
            <div className='seerrFilters-bar'>
                <TextField select size='small' name='sort' label={globalize.translate('LabelSortBy')} value={filter.sort ?? DEFAULT_SORT} onChange={onSort}>
                    {SORTS.map(([ value, label ]) => <MenuItem key={value} value={value}>{globalize.translate(label)}</MenuItem>)}
                </TextField>
                <Button variant='outlined' startIcon={<FilterList aria-hidden />} onClick={onToggle} aria-expanded={isOpen}>
                    {globalize.translate('Filters')}{count > 0 && ` (${count})`}
                </Button>
                {count > 0 && <Button variant='text' onClick={onReset}>{globalize.translate('JellyfishFilterReset')}</Button>}
            </div>
            {isOpen && (
                <form className='seerrFilters-fields' onSubmit={onSubmit}>
                    <MultiSelect name='genres' label={globalize.translate('Genres')} value={draft.genres} separator=',' choices={genreChoices} onChange={setField} />
                    <TextField
                        select
                        name='originalLanguage'
                        label={globalize.translate('JellyfishOriginalLanguage')}
                        value={languages.some(language => language.value === draft.originalLanguage) ? draft.originalLanguage : ''}
                        onChange={onField}
                    >
                        <MenuItem value=''>{globalize.translate('JellyfishFilterDefault')}</MenuItem>
                        {languages.map(language => <MenuItem key={language.value} value={language.value}>{language.label}</MenuItem>)}
                    </TextField>
                    {FIELDS.map(({ name, label, type: kind, max, step }) => (
                        <TextField
                            key={name}
                            name={name}
                            type={kind}
                            label={globalize.translate(label)}
                            value={draft[name] ?? ''}
                            onChange={onField}
                            slotProps={{ inputLabel: { shrink: true }, htmlInput: kind === 'number' ? { min: 0, max, step } : undefined }}
                        />
                    ))}
                    <MultiSelect name='services' label={globalize.translate('JellyfishFilterServices')} value={draft.services} separator='|' choices={serviceChoices} onChange={setField} />
                    <div className='seerrFilters-actions'>
                        <Button type='submit' variant='contained'>{globalize.translate('JellyfishFilterApply')}</Button>
                    </div>
                </form>
            )}
        </div>
    );
};

export default FilterBar;
