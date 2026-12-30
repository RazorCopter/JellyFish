import type { TitleType } from '../../../modern/features/catalog/types';

export type SettingsType = TitleType;

/** Le impostazioni viaggiano nella forma dei motori: cio' che la pagina non mostra va rimandato com'e'. */
interface Named {
    id: number;
    name: string;
}

export type SettingsKind = 'Profiles' | 'Formats' | 'Definitions' | 'Delays' | 'Naming' | 'Files';

export interface ProfileItem {
    /** Solo i gruppi hanno un numero. */
    id?: number;
    name?: string;
    quality?: Named;
    items: ProfileItem[];
    allowed: boolean;
}

export interface QualityProfile extends Named {
    upgradeAllowed: boolean;
    cutoff: number;
    /** Dalla peggiore alla migliore. */
    items: ProfileItem[];
    minFormatScore: number;
    cutoffFormatScore: number;
    minUpgradeFormatScore: number;
    formatItems: { format: number, name: string, score: number }[];
    /** Solo i film. */
    language?: Named;
}

export interface ProfileTemplate {
    profile: QualityProfile;
    languages: Named[];
}

export interface ConditionField {
    name: string;
    label?: string;
    type: string;
    value?: unknown;
    selectOptions?: { value: number, name: string }[];
}

export interface Condition {
    name: string;
    implementation: string;
    implementationName: string;
    negate: boolean;
    required: boolean;
    fields: ConditionField[];
}

export interface CustomFormat extends Named {
    includeCustomFormatWhenRenaming: boolean;
    specifications: Condition[];
}

export interface QualityDefinition {
    id: number;
    quality: Named;
    title: string;
    minSize?: number;
    preferredSize?: number;
    maxSize?: number;
    /** Nelle serie le dimensioni sono dei profili: qui manca un valore unico. */
    sizesDiffer: boolean;
}

export interface DelayProfile {
    id: number;
    labels: string[];
    torrentDelay: number;
    bypassIfHighestQuality: boolean;
    bypassIfAboveCustomFormatScore: boolean;
    minimumCustomFormatScore: number;
}

/** Nomi e file hanno campi diversi per film e serie. */
export type Values = Record<string, string | number | boolean | undefined>;

export interface TitleProfile {
    Id: number;
    Title: string;
    Year: number;
    ProfileId: number;
}
