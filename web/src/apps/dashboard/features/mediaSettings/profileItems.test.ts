import { describe, expect, it } from 'vitest';

import { groupWithNext, itemId, moveItem, setAllowed, ungroup } from './profileItems';
import type { ProfileItem, QualityProfile } from './types';

const quality = (id: number, allowed = true): ProfileItem => ({ quality: { id, name: `q${id}` }, items: [], allowed });
const profile = (cutoff: number, ...items: ProfileItem[]) => ({ id: 1, name: 'p', cutoff, items }) as unknown as QualityProfile;
const order = ({ items }: QualityProfile) => items.map(itemId);

describe('profileItems', () => {
    it('moves an item and keeps the cutoff', () => {
        const moved = moveItem(profile(1, quality(1), quality(2), quality(3)), 0, 1);
        expect(order(moved)).toEqual([ 2, 1, 3 ]);
        expect(moved.cutoff).toBe(1);
    });

    it('moves the cutoff to the best allowed quality when it is no longer allowed', () => {
        expect(setAllowed(profile(3, quality(1), quality(2), quality(3)), 2, false).cutoff).toBe(2);
    });

    it('groups two qualities, and the cutoff follows its quality', () => {
        const grouped = groupWithNext(profile(2, quality(1, false), quality(2), quality(3)), 1);
        expect(order(grouped)).toEqual([ 1001, 3 ]);
        expect(grouped.items[0]).toMatchObject({ name: 'q2 | q1', allowed: true });
        expect(grouped.items[0].items.map(item => [ itemId(item), item.allowed ])).toEqual([ [ 1, true ], [ 2, true ] ]);
        expect(grouped.cutoff).toBe(1001);
    });

    it('adds to an existing group, and gives a new group a free number', () => {
        const start = profile(4, quality(1), quality(2), quality(3), quality(4));
        const one = groupWithNext(start, 1);
        const larger = groupWithNext(one, 1);
        expect(order(larger)).toEqual([ 1001, 4 ]);
        expect(larger.items[0].items.map(itemId)).toEqual([ 1, 2, 3 ]);
        expect(order(groupWithNext(one, 2))).toEqual([ 1001, 1002 ]);
    });

    it('ungroups, and the cutoff goes to the best quality of the group', () => {
        const apart = ungroup(groupWithNext(profile(2, quality(1), quality(2), quality(3)), 1), 0);
        expect(order(apart)).toEqual([ 1, 2, 3 ]);
        expect(apart.cutoff).toBe(2);
    });
});
