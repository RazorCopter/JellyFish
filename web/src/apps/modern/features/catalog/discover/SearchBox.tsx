import Search from '@mui/icons-material/Search';
import React, { type ChangeEvent, type FC, type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';

import globalize from 'lib/globalize';

import { searchUrl } from './links';

const DELAY_MS = 500;

/** Cerca mentre si scrive, come in Seerr. Vuota, dai risultati si torna a Scopri. */
const SearchBox: FC = () => {
    const navigate = useNavigate();
    const { pathname, search } = useLocation();
    const params = new URLSearchParams(search);
    const isSearching = pathname === '/requests' && params.get('view') === 'search';
    const current = isSearching ? params.get('query') ?? '' : '';
    const [ text, setText ] = useState(current);
    const timer = useRef<ReturnType<typeof setTimeout>>();

    // Indietro e avanti del browser
    useEffect(() => setText(current), [ current ]);
    useEffect(() => () => clearTimeout(timer.current), []);

    const open = useCallback((value: string) => {
        clearTimeout(timer.current);
        const query = value.trim();
        if (query === current) return;
        // Le lettere scritte una dopo l'altra non riempiono la cronologia
        if (query) navigate(searchUrl(query), { replace: isSearching });
        else if (isSearching) navigate('/requests');
    }, [ current, isSearching, navigate ]);

    const onChange = useCallback((event: ChangeEvent<HTMLInputElement>) => {
        const { value } = event.target;
        setText(value);
        clearTimeout(timer.current);
        timer.current = setTimeout(() => open(value), DELAY_MS);
    }, [ open ]);
    const onSubmit = useCallback((event: FormEvent) => {
        event.preventDefault();
        open(text);
    }, [ open, text ]);

    return (
        <form className='seerrSearch' role='search' onSubmit={onSubmit}>
            <Search aria-hidden />
            <input
                type='search'
                name='discoverQuery'
                autoComplete='off'
                maxLength={200}
                value={text}
                onChange={onChange}
                placeholder={globalize.translate('JellyfishDiscoverSearch')}
                aria-label={globalize.translate('JellyfishDiscoverSearch')}
            />
        </form>
    );
};

export default SearchBox;
