import type { ProfileItem, QualityProfile } from './types';

const FIRST_GROUP = 1000;

export const itemId = (item: ProfileItem) => (item.quality ? item.quality.id : item.id ?? 0);
export const itemName = (item: ProfileItem) => item.quality?.name ?? item.name ?? '';

const contains = (item: ProfileItem, id: number) => itemId(item) === id || item.items.some(inner => itemId(inner) === id);

/** La soglia deve restare una voce ammessa: segue la sua qualita' dentro e fuori dai gruppi, altrimenti va alla migliore. */
const withItems = (profile: QualityProfile, items: ProfileItem[]): QualityProfile => {
    // Dalla migliore: la prima trovata e' quella giusta
    const allowed = items.filter(item => item.allowed).reverse();
    const before = profile.items.find(item => itemId(item) === profile.cutoff);
    const inner = before?.items.map(itemId) ?? [];
    const cutoff = allowed.find(item => itemId(item) === profile.cutoff)
        ?? allowed.find(item => contains(item, profile.cutoff))
        ?? allowed.find(item => inner.includes(itemId(item)))
        ?? allowed[0];
    return { ...profile, items, cutoff: cutoff ? itemId(cutoff) : profile.cutoff };
};

export const setAllowed = (profile: QualityProfile, index: number, allowed: boolean) => withItems(
    profile,
    profile.items.map((item, i) => (i === index ? { ...item, allowed, items: item.items.map(inner => ({ ...inner, allowed })) } : item))
);

const replaceItems = (items: ProfileItem[], start: number, count: number, replacement: ProfileItem[]) => [
    ...items.slice(0, start), ...replacement, ...items.slice(start + count)
];

/** Un posto verso la migliore (+1) o verso la peggiore (-1). */
export const moveItem = (profile: QualityProfile, index: number, step: 1 | -1) => {
    const items = [ ...profile.items ];
    const [ moved ] = items.splice(index, 1);
    items.splice(index + step, 0, moved);
    return withItems(profile, items);
};

/** Unisce una voce a quella subito peggiore. */
export const groupWithNext = (profile: QualityProfile, index: number) => {
    const upper = profile.items[index];
    const lower = profile.items[index - 1];
    const group = [ upper, lower ].find(item => !item.quality);
    const allowed = upper.allowed || lower.allowed;
    const qualities = [ lower, upper ].flatMap(item => (item.quality ? [ item ] : item.items));
    const joined: ProfileItem = {
        id: group?.id ?? Math.max(FIRST_GROUP, ...profile.items.map(item => (item.quality ? 0 : item.id ?? 0))) + 1,
        name: group?.name ?? `${itemName(upper)} | ${itemName(lower)}`,
        items: qualities.map(item => ({ ...item, allowed })),
        allowed
    };
    return withItems(profile, replaceItems(profile.items, index - 1, 2, [ joined ]));
};

export const ungroup = (profile: QualityProfile, index: number) => {
    const group = profile.items[index];
    return withItems(profile, replaceItems(profile.items, index, 1, group.items.map(item => ({ ...item, allowed: group.allowed }))));
};

export const renameGroup = (profile: QualityProfile, index: number, name: string) => ({
    ...profile,
    items: profile.items.map((item, i) => (i === index ? { ...item, name } : item))
});
