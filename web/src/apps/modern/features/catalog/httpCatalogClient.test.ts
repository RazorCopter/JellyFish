import { beforeEach, describe, expect, it, vi } from 'vitest';

import { httpCatalogClient } from './httpCatalogClient';

const request = vi.fn();

vi.mock('lib/jellyfin-apiclient', () => ({
    ServerConnections: {
        currentApiClient: () => ({ serverId: () => 'server' }),
        getApi: () => ({
            axiosInstance: { request: (config: unknown) => request(config) },
            authorizationHeader: 'auth',
            getUri: (path: string, params?: object) => path + (params ? `?${new URLSearchParams(params as Record<string, string>)}` : '')
        })
    }
}));

vi.mock('lib/globalize', () => ({ default: { translate: (key: string) => key, getCurrentLocale: () => 'it' } }));

const fail = (status: number, data?: object) => request.mockRejectedValue({ response: { status, data } });
const off = { movies: false, series: false, tracker: false, requests: false, canRequest: false, canManage: false };

describe('httpCatalogClient', () => {
    // Con le graffe: una funzione restituita da beforeEach verrebbe eseguita come pulizia
    beforeEach(() => {
        request.mockReset();
    });

    it('behaves as switched off when capabilities fail', async () => {
        fail(404);
        await expect(httpCatalogClient.getCapabilities(true)).resolves.toEqual(off);
    });

    it('never grants management to a non administrator', async () => {
        request.mockResolvedValue({ data: { Movies: true, Series: true, Tracker: true, Requests: true, CanRequest: true, CanManage: true } });
        await expect(httpCatalogClient.getCapabilities(false))
            .resolves.toEqual({ movies: true, series: true, tracker: true, requests: true, canRequest: true, canManage: false });
    });

    it('reads PascalCase titles and treats a disabled module as empty', async () => {
        request.mockResolvedValue({ data: [ { Type: 'movie', TmdbId: 1, Title: 'A', Year: 2000, State: 'missing' } ] });
        const [ title ] = await httpCatalogClient.search('a b');
        expect(title).toMatchObject({ type: 'movie', id: 1, title: 'A', year: 2000, state: 'missing' });
        expect(request.mock.calls[0][0]).toMatchObject({
            url: '/Jellyfish/Catalog/Search?query=a+b&language=it',
            headers: { Authorization: 'auth' }
        });

        fail(503);
        await expect(httpCatalogClient.search('a')).resolves.toEqual([]);
        await expect(httpCatalogClient.getTitle({ type: 'movie', id: 1 })).resolves.toBeNull();
    });

    it('does not take an unreadable watchlist for an empty one', async () => {
        fail(503);
        await expect(httpCatalogClient.getWatchlist()).rejects.toThrow();
    });

    it('reads the indexers and reports a disabled module as an error', async () => {
        request.mockResolvedValue({ data: [
            {
                Id: 1,
                Name: 'a',
                Enabled: true,
                SuspendedUntil: '2026-12-30T12:00:00Z',
                UsesFlareSolverr: true,
                Problem: { Kind: 'auth', When: '2026-12-30T11:00:00Z' }
            },
            { Id: 2, Name: 'b', Enabled: false, UsesFlareSolverr: false }
        ] });
        await expect(httpCatalogClient.getIndexers()).resolves.toEqual([
            {
                id: 1,
                name: 'a',
                isEnabled: true,
                suspendedUntil: '2026-12-30T12:00:00Z',
                usesFlareSolverr: true,
                problem: { kind: 'auth', detail: undefined, when: '2026-12-30T11:00:00Z' }
            },
            { id: 2, name: 'b', isEnabled: false, suspendedUntil: undefined, usesFlareSolverr: false, problem: undefined }
        ]);
        expect(request.mock.calls[0][0]).toMatchObject({ method: 'GET', url: '/Jellyfish/Tracker/Indexers' });

        fail(503);
        await expect(httpCatalogClient.getIndexers()).rejects.toThrow('JellyfishErrorModuleOff');
    });

    it('reads, changes, tests and deletes a source', async () => {
        request.mockResolvedValueOnce({ data: {
            Name: 'a', Enabled: true, UseFlareSolverr: false, Complete: true,
            Fields: [ { Name: 'apiKey', Label: 'Key', Type: 'secret', Advanced: false, HasSecret: true, Unused: false } ]
        } });
        const source = await httpCatalogClient.getSource(4);
        expect(source?.fields[0]).toMatchObject({ name: 'apiKey', type: 'secret', hasSecret: true, value: undefined });
        request.mockResolvedValue({ data: '' });
        await expect(httpCatalogClient.getSource('flaresolverr')).resolves.toBeNull();
        await httpCatalogClient.updateSource(4, { isEnabled: false, values: { apiKey: 'k' } });
        await httpCatalogClient.deleteSource('flaresolverr');
        await httpCatalogClient.resumeIndexer(4);
        request.mockResolvedValueOnce({ data: { Ok: true } });
        await expect(httpCatalogClient.testSource(4)).resolves.toBeNull();
        request.mockResolvedValueOnce({ data: { Ok: false, Problem: { Kind: 'timeout', Detail: 'd', When: 'w' } } });
        await expect(httpCatalogClient.testSource('flaresolverr')).resolves.toEqual({ kind: 'timeout', detail: 'd', when: 'w' });

        expect(request.mock.calls.slice(2).map(([ c ]) => [ c.method, c.url, c.data ])).toEqual([
            [ 'PUT', '/Jellyfish/Tracker/Indexers/4?language=it', { Enabled: false, Values: { apiKey: 'k' } } ],
            [ 'DELETE', '/Jellyfish/Tracker/FlareSolverr', undefined ],
            [ 'DELETE', '/Jellyfish/Tracker/Indexers/4/Suspension', undefined ],
            [ 'POST', '/Jellyfish/Tracker/Indexers/4/Test', undefined ],
            [ 'POST', '/Jellyfish/Tracker/FlareSolverr/Test', undefined ]
        ]);
    });

    it('sends the bodies and routes of the server', async () => {
        request.mockResolvedValue({ data: '' });
        await httpCatalogClient.saveIndexer({ name: 'n', url: 'u', apiKey: 'k', useFlareSolverr: true });
        await httpCatalogClient.saveFlareSolverr('u', 0);
        await httpCatalogClient.download({ type: 'movie', id: 5 }, 'abc');

        expect(request.mock.calls.map(([ c ]) => [ c.method, c.url, c.data ])).toEqual([
            [ 'POST', '/Jellyfish/Tracker/Indexers?useFlareSolverr=true', { Name: 'n', Url: 'u', ApiKey: 'k' } ],
            [ 'POST', '/Jellyfish/Tracker/FlareSolverr', { Url: 'u', TimeoutSeconds: 60 } ],
            [ 'POST', '/Jellyfish/Catalog/Titles/5/Releases/abc', undefined ]
        ]);
    });

    it('uses the series routes with the wanted season and episode', async () => {
        const series = { type: 'series', id: 7 } as const;
        request.mockResolvedValue({ data: [] });
        await httpCatalogClient.request(series);
        await httpCatalogClient.request(series, { season: 0 });
        await httpCatalogClient.getReleases(series, { season: 1, episode: 2 });
        await httpCatalogClient.download(series, 'abc');

        expect(request.mock.calls.map(([ c ]) => [ c.method, c.url.replace(/\?$/, '') ])).toEqual([
            [ 'POST', '/Jellyfish/Catalog/Series/7/Request?language=it' ],
            [ 'POST', '/Jellyfish/Catalog/Series/7/Request?season=0&language=it' ],
            [ 'GET', '/Jellyfish/Catalog/Series/7/Releases?season=1&episode=2' ],
            [ 'POST', '/Jellyfish/Catalog/Series/7/Releases/abc' ]
        ]);
    });

    it('reads seasons and episodes', async () => {
        request.mockResolvedValue({ data: {
            Type: 'series', TvdbId: 7, Title: 'S', Year: 2000, State: 'partial', Seasons: [ {
                Number: 1, State: 'partial', Episodes: [
                    { Number: 1, Title: 'A', AirDateUtc: '2020-01-01T00:00:00Z', State: 'available', ItemId: 'x' },
                    { Number: 2, Title: 'B', State: 'downloading', Progress: 40 }
                ]
            } ]
        } });

        const title = await httpCatalogClient.getTitle({ type: 'series', id: 7 });
        expect(title).toMatchObject({ type: 'series', id: 7, state: 'partial' });
        expect(title?.seasons?.[0].episodes).toMatchObject([
            { number: 1, airDate: '2020-01-01T00:00:00Z', state: 'available', itemId: 'x' },
            { number: 2, state: 'downloading', progress: 40 }
        ]);
    });

    it('leaves out the fields of a disabled module when saving the client', async () => {
        request.mockResolvedValue({ data: '' });
        await httpCatalogClient.saveDownloadClient({
            host: 'h',
            port: 1,
            username: 'u',
            password: '',
            seriesCategory: 'serie',
            seriesRootFolder: '/s',
            pathMappings: [ { remotePath: '/r', localPath: '/l' } ]
        });

        const { method, data } = request.mock.calls[0][0];
        expect([ method, JSON.parse(JSON.stringify(data)) ]).toEqual([ 'PUT', {
            Host: 'h',
            Port: 1,
            Username: 'u',
            Password: '',
            SeriesCategory: 'serie',
            SeriesRootFolder: '/s',
            PathMappings: [ { RemotePath: '/r', LocalPath: '/l' } ]
        } ]);
    });

    it('reads the problems of a download and removes it or tries again', async () => {
        request.mockResolvedValue({ data: [
            { Type: 'movie', Id: 9, TmdbId: 1, Title: 'A', Quality: 'q', Progress: 100, Problem: 'import', Details: [ 'x' ] },
            { Type: 'movie', Id: 10, TmdbId: 2, Title: 'B', Quality: 'q', Progress: 1 }
        ] });
        await expect(httpCatalogClient.getDownloads()).resolves.toMatchObject([
            { downloadId: 9, id: 1, problem: 'import', details: [ 'x' ] },
            { downloadId: 10, id: 2, problem: undefined, details: [] }
        ]);

        request.mockReset();
        request.mockResolvedValue({ data: '' });
        await httpCatalogClient.removeDownload('movie', 9, false);
        await httpCatalogClient.removeDownload('series', 9, true);
        expect(request.mock.calls.map(([ c ]) => [ c.method, c.url ])).toEqual([
            [ 'DELETE', '/Jellyfish/Catalog/Downloads/movie/9' ],
            [ 'POST', '/Jellyfish/Catalog/Downloads/series/9/Retry' ]
        ]);
    });

    it('reads requests and their limits', async () => {
        request.mockResolvedValue({ data: {
            Items: [ { Id: 3, Type: 'series', TvdbId: 7, Title: 'S', Year: 2000, Season: 0, Status: 'approved', State: 'available', ItemId: 'x', CreatedUtc: '2020-01-01T00:00:00Z' } ],
            Movies: { Limit: 0, Days: 7, Used: 0 }
        } });

        const { items, movies, seasons } = await httpCatalogClient.getOwnRequests();
        expect(items).toMatchObject([ { requestId: 3, type: 'series', id: 7, season: 0, status: 'approved', state: 'available', itemId: 'x' } ]);
        expect([ movies, seasons ]).toEqual([ { limit: 0, days: 7, used: 0 }, undefined ]);

        fail(503);
        await expect(httpCatalogClient.getOwnRequests()).resolves.toEqual({ items: [] });
    });

    it('decides on requests and saves policies', async () => {
        request.mockResolvedValue({ data: '' });
        const policy = { canRequest: true, autoApprove: false, movieLimit: 0, movieDays: 7, seasonDays: 30 };
        await httpCatalogClient.approveRequest(3);
        await httpCatalogClient.declineRequest(3);
        await httpCatalogClient.deleteRequest(3);
        await httpCatalogClient.saveRequestPolicy(undefined, policy);
        await httpCatalogClient.saveRequestPolicy('u', undefined);

        expect(request.mock.calls.map(([ c ]) => [ c.method, c.url, c.data && JSON.parse(JSON.stringify(c.data)) ])).toEqual([
            [ 'POST', '/Jellyfish/Requests/3/Approve', undefined ],
            [ 'POST', '/Jellyfish/Requests/3/Decline', undefined ],
            [ 'DELETE', '/Jellyfish/Requests/3', undefined ],
            [ 'PUT', '/Jellyfish/Requests/Policies/Default', { CanRequest: true, AutoApprove: false, MovieLimit: 0, MovieDays: 7, SeasonDays: 30 } ],
            [ 'DELETE', '/Jellyfish/Requests/Policies/u', undefined ]
        ]);
    });

    it('tells a reached limit from a repeated request', async () => {
        fail(429);
        await expect(httpCatalogClient.request({ type: 'movie', id: 1 })).rejects.toThrow('JellyfishErrorLimit');
        fail(409);
        await expect(httpCatalogClient.request({ type: 'movie', id: 1 })).rejects.toThrow('JellyfishErrorConflict');
    });

    it('turns server errors into readable messages', async () => {
        fail(502, { Error: 'detail' });
        await expect(httpCatalogClient.getReleases({ type: 'movie', id: 1 })).rejects.toThrow('JellyfishErrorService (detail)');
    });

    it('puts the frequent engine explanations in the language of the interface', async () => {
        fail(400, { Error: 'Name: Must be unique.; RecycleBin: Path \'x\' does not exist; Other: something new' });
        await expect(httpCatalogClient.getOwnRequests()).rejects.toThrow(
            'JellyfishErrorInvalid (LabelName: JellyfishEngine.Unique; JellyfishRecycleBin: JellyfishEngine.PathMissing; Other: something new)'
        );
    });

    it('names the filters as the server does, and takes library pictures from Jellyfin', async () => {
        request.mockResolvedValue({ data: { Items: [ { Type: 'series', Title: 'A', Year: 2000, State: 'available', ItemId: 'x' } ] } });
        const page = await httpCatalogClient.getDiscoverList({ list: 'movies', filter: { minScore: '7', genres: '' } }, 1);
        expect(request.mock.calls[0][0].url).toBe('/Jellyfish/Discover/Lists/movies?page=1&MinScore=7&language=it');
        expect(page.items[0].posterUrl).toBe('/Items/x/Images/Primary?fillWidth=300&fillHeight=450&quality=90');
    });

    it('adds and removes a title of the list', async () => {
        request.mockResolvedValue({ data: '' });
        await httpCatalogClient.setWatched({ type: 'series', id: 5 }, true);
        await httpCatalogClient.setWatched({ type: 'movie', id: 6 }, false);
        expect(request.mock.calls.map(([ c ]) => [ c.method, c.url ])).toEqual([ [ 'PUT', '/Jellyfish/Watchlist/series/5' ], [ 'DELETE', '/Jellyfish/Watchlist/movie/6' ] ]);
    });
});
