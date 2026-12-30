import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Typography from '@mui/material/Typography';
import React, { type FC, useCallback } from 'react';

import globalize from 'lib/globalize';

import SettingsForm from '../catalog/SettingsForm';
import { CheckSetting, type Option, SelectSetting, TextSetting } from './Fields';
import { useDraft, useNamingPreview, useSaveSettings } from './hooks';
import type { SettingsType, Values } from './types';

const COLONS = [ 'ColonDelete', 'ColonDash', 'ColonSpaceDash', 'ColonSpaceDashSpace', 'ColonSmart' ];
const CUSTOM_COLON = 5;

const FORMATS: Record<SettingsType, [ string, string ][]> = {
    movie: [ [ 'standardMovieFormat', 'JellyfishMovieFormat' ], [ 'movieFolderFormat', 'JellyfishMovieFolderFormat' ] ],
    series: [
        [ 'standardEpisodeFormat', 'JellyfishEpisodeFormat' ],
        [ 'dailyEpisodeFormat', 'JellyfishDailyFormat' ],
        [ 'animeEpisodeFormat', 'JellyfishAnimeFormat' ],
        [ 'seriesFolderFormat', 'JellyfishSeriesFolderFormat' ],
        [ 'seasonFolderFormat', 'JellyfishSeasonFolderFormat' ],
        [ 'specialsFolderFormat', 'JellyfishSpecialsFolderFormat' ]
    ]
};

const TOKENS: Record<SettingsType, string> = {
    movie: '{Movie Title}, {Release Year}, {Quality Full}, {Edition Tags}, {Custom Formats}, {MediaInfo VideoCodec}, {Release Group}, {TmdbId}',
    series: '{Series Title}, {season:00}, {episode:00}, {absolute:000}, {Air-Date}, {Episode Title}, {Quality Full}, {Custom Formats}, {Release Group}, {TvdbId}'
};

const MULTI_EPISODE: Option[] = [ 'S01E01-02-03', 'S01E01.S01E02.S01E03', 'S01E01E02E03', 'S01E01-E02-E03', 'S01E01-03', 'S01E01-E03' ]
    .map((label, value) => ({ value, label }));

/** I film usano i nomi (colonDelete → delete), le serie i numeri. */
const colonOptions = (type: SettingsType): Option[] => {
    const options = COLONS.map((key, i) => {
        const name = key.slice('Colon'.length);
        return { value: type === 'movie' ? name[0].toLowerCase() + name.slice(1) : i, label: globalize.translate(`Jellyfish${key}`) };
    });
    return type === 'movie' ? options : [ ...options, { value: CUSTOM_COLON, label: globalize.translate('JellyfishColonCustom') } ];
};

const NamingSettings: FC<{ type: SettingsType, saved: Values }> = ({ type, saved }) => {
    const { draft, setField } = useDraft(saved);
    const { mutateAsync: save } = useSaveSettings<Values>(type, 'Naming');
    const { mutate: preview, data: example, error } = useNamingPreview(type);
    const onSave = useCallback(async () => {
        await save(draft);
    }, [ draft, save ]);
    const onPreview = useCallback(() => preview(draft), [ draft, preview ]);
    const rename = type === 'movie' ? 'renameMovies' : 'renameEpisodes';

    return (
        <SettingsForm title={globalize.translate('JellyfishNaming')} onSave={onSave}>
            <CheckSetting name={rename} label={globalize.translate('JellyfishRename')} value={draft[rename]} onChange={setField} />
            <CheckSetting name='replaceIllegalCharacters' label={globalize.translate('JellyfishReplaceIllegal')} value={draft.replaceIllegalCharacters} onChange={setField} />
            {draft.replaceIllegalCharacters && (
                <SelectSetting name='colonReplacementFormat' label={globalize.translate('JellyfishColon')} value={draft.colonReplacementFormat} options={colonOptions(type)} onChange={setField} />
            )}
            {draft.replaceIllegalCharacters && draft.colonReplacementFormat === CUSTOM_COLON && (
                <TextSetting name='customColonReplacementFormat' label={globalize.translate('JellyfishColonCustomText')} value={draft.customColonReplacementFormat} onChange={setField} required />
            )}
            <Typography variant='body2' color='text.secondary'>{globalize.translate('JellyfishNamingTokens', TOKENS[type])}</Typography>
            {FORMATS[type].map(([ name, label ]) => (
                <TextSetting key={name} name={name} label={globalize.translate(label)} value={draft[name]} onChange={setField} required />
            ))}
            {type === 'series' && (
                <SelectSetting name='multiEpisodeStyle' label={globalize.translate('JellyfishMultiEpisode')} value={draft.multiEpisodeStyle} options={MULTI_EPISODE} onChange={setField} />
            )}
            <Button variant='outlined' onClick={onPreview} sx={{ alignSelf: 'flex-start' }}>{globalize.translate('JellyfishShowExample')}</Button>
            {error && <Alert role='status' severity='error'>{error.message}</Alert>}
            {example && !error && (
                <Alert role='status' severity='info' icon={false} sx={{ overflowWrap: 'anywhere' }}>
                    {Object.entries(example).map(([ name, text ]) => <div key={name}>{text}</div>)}
                </Alert>
            )}
        </SettingsForm>
    );
};

export default NamingSettings;
