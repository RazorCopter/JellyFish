import type { CatalogClient } from './catalogClient';
import { offCatalogClient } from './offCatalogClient';
import type { CatalogDownload, CatalogEpisode, CatalogRelease, CatalogSeason, CatalogTitle, EpisodeScope, TitleRef, TitleState } from './types';

/** Dati di prova in memoria, con titoli inventati. Nulla viene inviato o conservato. */

const DOWNLOAD_SECONDS = 30;
const SUSPENDED_MS = 60 * 60 * 1000;

const episodes = (...names: string[]): CatalogEpisode[] => names.map((title, i) => ({
    number: i + 1,
    title,
    airDate: `2023-03-0${i + 1}T20:00:00Z`,
    state: 'missing'
}));

const titles: CatalogTitle[] = [
    { type: 'movie', id: 900001, title: 'La marea di vetro', year: 2024, state: 'missing', overview: 'Una biologa segue una luce che risale dal fondo del porto.' },
    { type: 'movie', id: 900002, title: 'Il faro di carta', year: 2021, state: 'missing', overview: 'Due fratelli ricostruiscono un faro a partire dalle lettere del nonno.' },
    { type: 'movie', id: 900003, title: 'Orbita lenta', year: 2025, state: 'requested', overview: 'L\'equipaggio di una stazione dimenticata aspetta un segnale da casa.' },
    { type: 'movie', id: 900004, title: 'Notte sul molo nove', year: 2019, state: 'missing', overview: 'Un guardiano notturno trova una valigia che nessuno ha perso.' },
    {
        type: 'series',
        id: 900101,
        title: 'Il porto delle maree',
        year: 2023,
        state: 'missing',
        overview: 'Ogni inverno il paese ritrova sulla spiaggia un oggetto dell\'anno seguente.',
        seasons: [
            { number: 1, state: 'missing', episodes: episodes('La prima cassa', 'Controcorrente', 'Bassa marea') },
            { number: 2, state: 'missing', episodes: episodes('Il ritorno', 'Acqua alta') }
        ]
    }
];

interface Started extends EpisodeScope {
    time: number;
    quality: string;
}

const started = new Map<CatalogTitle, Started[]>();

const isIn = (scope: EpisodeScope, season?: number, episode?: number) => (
    (scope.season === undefined || scope.season === season)
    && (scope.episode === undefined || scope.episode === episode)
);

const progressOf = ({ time }: Started) => Math.min(100, Math.floor((Date.now() - time) / (DOWNLOAD_SECONDS * 10)));

const summary = (parts: { state: TitleState, progress?: number }[]): { state: TitleState, progress?: number } => {
    const coming = parts.filter(p => p.state === 'downloading');
    if (coming.length) {
        return { state: 'downloading', progress: Math.round(coming.reduce((sum, p) => sum + (p.progress ?? 0), 0) / coming.length) };
    }

    const [ first ] = parts;
    if (parts.every(p => p.state === first.state)) return { state: first.state };
    return { state: parts.some(p => p.state === 'missing') ? 'partial' : 'requested' };
};

const current = (title: CatalogTitle): CatalogTitle => {
    const update = <T extends { state: TitleState }>(part: T, season?: number, episode?: number): T => {
        const download = started.get(title)?.find(d => isIn(d, season, episode));
        if (!download) return { ...part };

        const progress = progressOf(download);
        return progress < 100 ? { ...part, state: 'downloading', progress } : { ...part, state: 'available' };
    };

    if (!title.seasons) return update(title);

    const seasons = title.seasons.map((season): CatalogSeason => {
        const own = season.episodes.map(episode => update(episode, season.number, episode.number));
        return { ...season, ...summary(own), episodes: own };
    });
    return { ...title, ...summary(seasons.flatMap(s => s.episodes)), seasons };
};

const find = ({ type, id }: TitleRef) => titles.find(t => t.type === type && t.id === id);

const code = (prefix: string, number?: number) => (
    number === undefined ? '' : prefix + String(number).padStart(2, '0')
);

const releases = (title: CatalogTitle, scope: EpisodeScope): CatalogRelease[] => {
    const part = code('S', scope.season) + code('E', scope.episode);
    const name = `${title.title.replace(/\W+/g, '.')}.${part || title.year}`;
    // L'id dice a quale parte della serie appartiene la versione
    const id = [ scope.season ?? '', scope.episode ?? '' ].join('-');
    return [
        { id: `a-${id}`, title: `${name}.1080p.WEB-DL.ITA`, quality: 'WEBDL-1080p', size: 4_800_000_000, approved: true, rejections: [] },
        { id: `b-${id}`, title: `${name}.2160p.BluRay.ITA`, quality: 'Bluray-2160p', size: 42_000_000_000, approved: true, rejections: [] },
        { id: `c-${id}`, title: `${name}.CAM`, quality: 'CAM', size: 1_500_000_000, approved: false, rejections: [ 'CAM' ] }
    ];
};

const toNumber = (value?: string) => (value ? Number(value) : undefined);

export const fakeCatalogClient: CatalogClient = {
    // Le richieste da approvare non hanno dati di prova
    ...offCatalogClient,
    isDemo: true,
    getCapabilities: isAdmin => Promise.resolve({
        movies: true,
        series: true,
        tracker: true,
        requests: false,
        canRequest: true,
        canManage: isAdmin
    }),
    search: query => {
        const needle = query.trim().toLocaleLowerCase();
        return Promise.resolve(needle ?
            titles.map(current).filter(t => t.state !== 'available' && t.title.toLocaleLowerCase().includes(needle)) :
            []);
    },
    getDiscoverRows: () => Promise.resolve([ { type: 'trending' }, { type: 'movies' }, { type: 'series' } ]),
    getDiscoverList: ({ list, query }) => {
        const type = list.startsWith('movies') ? 'movie' : 'series';
        const needle = query?.trim().toLocaleLowerCase() ?? '';
        const isMixed = list === 'trending' || list === 'search';
        return Promise.resolve({ items: titles.map(current).filter(t => (isMixed || t.type === type) && t.title.toLocaleLowerCase().includes(needle)) });
    },
    getTitle: ref => {
        const title = find(ref);
        return Promise.resolve(title ? current(title) : null);
    },
    request: (ref, scope = {}) => {
        const title = find(ref);
        if (title && !title.seasons) title.state = 'requested';
        for (const season of title?.seasons ?? []) {
            for (const episode of season.episodes) {
                if (isIn(scope, season.number, episode.number)) episode.state = 'requested';
            }
        }
        return Promise.resolve();
    },
    getReleases: (ref, scope = {}) => {
        const title = find(ref);
        return Promise.resolve(title ? releases(title, scope) : []);
    },
    download: (ref, releaseId) => {
        const title = find(ref);
        const [ , season, episode ] = releaseId.split('-');
        const scope = { season: toNumber(season), episode: toNumber(episode) };
        const release = title && releases(title, scope).find(r => r.id === releaseId);
        if (title && release) {
            started.set(title, [ { ...scope, time: Date.now(), quality: release.quality }, ...(started.get(title) ?? []) ]);
        }
        return Promise.resolve();
    },
    getDownloads: () => Promise.resolve([ ...started ].flatMap(([ title, downloads ]) => downloads
        .filter(download => progressOf(download) < 100)
        .map((download): CatalogDownload => ({
            type: title.type,
            id: title.id,
            downloadId: download.time,
            title: title.title,
            season: download.season,
            episodes: download.episode === undefined ? undefined : [ download.episode ],
            quality: download.quality,
            progress: progressOf(download),
            details: []
        })))),
    getIndexers: () => Promise.resolve([
        { id: 1, name: 'Archivio di prova', isEnabled: true, usesFlareSolverr: false },
        {
            id: 2,
            name: 'Fonte di prova',
            isEnabled: true,
            suspendedUntil: new Date(Date.now() + SUSPENDED_MS).toISOString(),
            usesFlareSolverr: true,
            problem: { kind: 'auth', when: new Date().toISOString() }
        },
        { id: 3, name: 'Vecchia fonte di prova', isEnabled: false, usesFlareSolverr: false }
    ]),
    getIndexerCatalog: () => Promise.resolve([
        { id: 'cardigann:aurora', name: 'Archivio Aurora', language: 'it-IT', privacy: 'private', description: 'Catalogo di esempio' }
    ]),
    getIndexerTemplate: () => Promise.resolve({
        name: 'Archivio Aurora',
        isEnabled: true,
        useFlareSolverr: false,
        isComplete: true,
        fields: [
            { name: 'username', label: 'Nome utente', type: 'text', isAdvanced: false, hasSecret: false, isUnused: false },
            { name: 'password', label: 'Password', type: 'secret', isAdvanced: false, hasSecret: false, isUnused: false }
        ]
    }),
    addIndexer: () => Promise.resolve(4),
    saveIndexer: () => Promise.resolve(),
    saveFlareSolverr: () => Promise.resolve(),
    getSource: source => Promise.resolve(source === 'flaresolverr' ? null : {
        name: 'Fonte di prova',
        isEnabled: true,
        useFlareSolverr: false,
        isComplete: true,
        fields: [ { name: 'apiKey', label: 'Chiave API', type: 'secret', isAdvanced: false, hasSecret: true, isUnused: false } ]
    }),
    updateSource: () => Promise.resolve(),
    deleteSource: () => Promise.resolve(),
    testSource: () => Promise.resolve(null),
    resumeIndexer: () => Promise.resolve(),
    getDownloadClient: () => Promise.resolve(null),
    saveDownloadClient: () => Promise.resolve()
};
