import globalize from 'lib/globalize';

/** Campi che i motori nominano nelle spiegazioni, con il nome che hanno nelle pagine. */
const FIELDS: Record<string, string> = {
    Name: 'LabelName',
    Cutoff: 'JellyfishCutoff',
    MinUpgradeFormatScore: 'JellyfishMinUpgradeFormatScore',
    RecycleBin: 'JellyfishRecycleBin',
    RecycleBinCleanupDays: 'JellyfishRecycleBinDays',
    ChmodFolder: 'JellyfishFolderMode',
    MinimumFreeSpaceWhenImporting: 'JellyfishMinimumFreeSpace',
    StandardMovieFormat: 'JellyfishMovieFormat',
    MovieFolderFormat: 'JellyfishMovieFolderFormat',
    StandardEpisodeFormat: 'JellyfishEpisodeFormat',
    DailyEpisodeFormat: 'JellyfishDailyFormat',
    AnimeEpisodeFormat: 'JellyfishAnimeFormat',
    SeriesFolderFormat: 'JellyfishSeriesFolderFormat',
    SeasonFolderFormat: 'JellyfishSeasonFolderFormat',
    SpecialsFolderFormat: 'JellyfishSpecialsFolderFormat',
    TorrentDelay: 'JellyfishDelayMinutes',
    Token: 'JellyfishTelegramToken',
    BotName: 'JellyfishTelegramBot',
    ChatId: 'JellyfishTelegramChat',
    ThreadId: 'JellyfishTelegramThread',
    LinkUrl: 'JellyfishTelegramLink',
    Rows: 'JellyfishDiscoverRows'
};

/** Le spiegazioni piu' frequenti: le altre restano nella lingua del motore. */
const MESSAGES: [ string, string ][] = [
    [ 'must be unique', 'JellyfishEngine.Unique' ],
    [ 'cutoff must be an allowed', 'JellyfishEngine.CutoffAllowed' ],
    [ 'at least one allowed quality', 'JellyfishEngine.OneAllowed' ],
    [ 'can never be satisfied', 'JellyfishEngine.ScoreImpossible' ],
    [ 'all custom formats and no extra', 'JellyfishEngine.FormatsChanged' ],
    [ 'at least one condition', 'JellyfishEngine.OneCondition' ],
    [ 'condition name(s) cannot be empty', 'JellyfishEngine.ConditionName' ],
    [ 'the profile is in use', 'JellyfishEngine.InUse' ],
    [ 'last profile cannot be deleted', 'JellyfishEngine.LastProfile' ],
    [ 'must not be empty', 'JellyfishEngine.NotEmpty' ],
    [ 'is not one of the choices', 'JellyfishEngine.NotChoice' ],
    [ 'is not valid', 'JellyfishEngine.NotValid' ],
    [ 'must be valid url', 'JellyfishEngine.NotAddress' ],
    [ 'does not exist', 'JellyfishEngine.PathMissing' ],
    [ 'not a bot token', 'JellyfishEngine.NotToken' ],
    [ 'chat not found', 'JellyfishEngine.ChatNotFound' ],
    [ 'unauthorized', 'JellyfishEngine.TokenRefused' ],
    [ 'telegram does not answer', 'JellyfishEngine.TelegramSilent' ],
    [ 'not a chat', 'JellyfishEngine.NotChat' ],
    [ 'is not complete', 'JellyfishEngine.RowIncomplete' ]
];

const explain = (part: string) => {
    const [ , name, rest ] = /^([^:]+): ([\s\S]*)$/.exec(part) ?? [ '', '', part ];
    const known = MESSAGES.find(([ text ]) => rest.toLowerCase().includes(text));
    const message = known ? globalize.translate(known[1]) : rest;
    if (!name) return message;
    return `${FIELDS[name] ? globalize.translate(FIELDS[name]) : name}: ${message}`;
};

/** «Campo: spiegazione; Campo: spiegazione», come la scrive il plugin. */
export const explainEngineMessage = (text: string) => text.split('; ').map(explain).join('; ');
