import { describe, it, expect } from 'vitest';
import { applyEntryMove, replaceEntry, weekMealRows } from './board-ops';
import type { MealPlanEntryDto, MealType } from './types';

function entry(overrides: Partial<MealPlanEntryDto> = {}): MealPlanEntryDto {
  return {
    mealPlanId: 1,
    entryId: 1,
    date: '2026-07-06',
    mealType: 'dinner',
    recipe: { recipeId: 10, name: 'Tacos', imagePath: null, recipeType: 'main', servings: 4 },
    customMealName: null,
    notes: null,
    servings: null,
    version: 1,
    ...overrides,
  };
}

describe('applyEntryMove — optimistic move + failure revert', () => {
  const others = [entry({ entryId: 2 }), entry({ entryId: 3, mealType: 'breakfast' })];
  const moving = entry({ entryId: 1 });

  it('re-slots exactly the identified entry, immutably', () => {
    const before = [...others, moving];
    const after = applyEntryMove(before, 1, 1, '2026-07-09', 'lunch');

    const movedEntry = after.find((e) => e.entryId === 1)!;
    expect(movedEntry.date).toBe('2026-07-09');
    expect(movedEntry.mealType).toBe('lunch');
    // Untouched entries keep identity; the source array and object are not mutated.
    expect(after.find((e) => e.entryId === 2)).toBe(others[0]);
    expect(moving.date).toBe('2026-07-06');
    expect(before).toHaveLength(3);
  });

  it('REVERT: aiming the transform back at the original slot restores the pre-move board', () => {
    const before = [...others, moving];
    const optimistic = applyEntryMove(before, 1, 1, '2026-07-09', 'lunch');
    // Network/5xx failure path — the store replays the move toward the captured original slot.
    const reverted = applyEntryMove(optimistic, 1, 1, moving.date, moving.mealType);
    expect(reverted).toEqual(before);
  });

  it('is a no-op for an entry that vanished (removed by someone else mid-flight)', () => {
    const after = applyEntryMove(others, 1, 99, '2026-07-09', 'lunch');
    expect(after).toEqual(others);
  });

  it('matches on BOTH mealPlanId and entryId (entryId alone is not identity)', () => {
    const foreign = entry({ mealPlanId: 2, entryId: 1 });
    const after = applyEntryMove([foreign], 1, 1, '2026-07-09', 'lunch');
    expect(after[0]).toBe(foreign);
  });
});

describe('replaceEntry — merging the server echo after a successful move', () => {
  it('swaps in the authoritative entry by identity, leaving the rest alone', () => {
    const stale = entry({ entryId: 1, date: '2026-07-09', mealType: 'lunch' });
    const other = entry({ entryId: 2 });
    const echo = entry({ entryId: 1, date: '2026-07-09', mealType: 'lunch', notes: 'server-stamped' });

    const after = replaceEntry([stale, other], echo);
    expect(after.find((e) => e.entryId === 1)).toBe(echo);
    expect(after.find((e) => e.entryId === 2)).toBe(other);
  });

  it('drops the echo when the entry is gone (a liveness refresh already removed it)', () => {
    const other = entry({ entryId: 2 });
    const echo = entry({ entryId: 1 });
    expect(replaceEntry([other], echo)).toEqual([other]);
  });
});

describe('weekMealRows', () => {
  it('shows the three main meals on a week with no snack', () => {
    expect(weekMealRows([entry({ mealType: 'dinner' })])).toEqual(['breakfast', 'lunch', 'dinner']);
  });

  it('adds a Snack row when an entry is a snack, so it is never zoned but unrendered', () => {
    expect(weekMealRows([entry({ mealType: 'snack' })])).toEqual(['breakfast', 'lunch', 'dinner', 'snack']);
  });
});
