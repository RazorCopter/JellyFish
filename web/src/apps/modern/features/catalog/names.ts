import globalize from 'lib/globalize';

const nameOf = (type: 'region' | 'language', code: string) => {
    try {
        return new Intl.DisplayNames([ globalize.getCurrentLocale() || 'en' ], { type }).of(code) ?? code;
    } catch {
        // Un codice che il browser non conosce
        return code;
    }
};

/** Nome di un paese, come IT, nella lingua dell'interfaccia. */
export const regionName = (code = '') => (code ? nameOf('region', code) : '');

/** Nome di una lingua, come it, nella lingua dell'interfaccia. */
export const languageName = (code: string) => nameOf('language', code);

/** Le lingue originali piu' frequenti su TMDB; le altre si scelgono nel Pannello di controllo. */
export const COMMON_LANGUAGES = [ 'ar', 'cs', 'da', 'de', 'el', 'en', 'es', 'fi', 'fr', 'he', 'hi', 'hu', 'it', 'ja', 'ko', 'nl', 'no', 'pl', 'pt', 'ro', 'ru', 'sv', 'th', 'tr', 'uk', 'zh' ];

export const byLabel = (a: { label: string }, b: { label: string }) => a.label.localeCompare(b.label, globalize.getCurrentLocale() || undefined);
