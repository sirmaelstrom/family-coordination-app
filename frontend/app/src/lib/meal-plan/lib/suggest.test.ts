import { describe, expect, it } from 'vitest';
import { nextGap, suggest, type Candidate } from './suggest.ts';
import type { RecipeType } from './types';

const r = (recipeId: number, name: string, recipeType: RecipeType = 'main'): Candidate => ({ recipeId, name, recipeType });
const ALL = [r(1, 'Curry'), r(2, 'Tacos'), r(3, 'Salad', 'side'), r(4, 'Oats', 'breakfast'), r(5, 'Stew')];

describe('suggest', () => {
  const base = { extra: false, favoriteIds: new Set([1, 2, 3]), lastEaten: new Map([[1, '2026-12-15']]) };
  it('leads with favourites of the right kind, longest ago first', () => {
    const s = suggest(ALL, { ...base, meal: 'dinner' });
    expect(s.favorites.map((x) => x.name)).toEqual(['Tacos', 'Curry']);
    expect(s.others.map((x) => x.name)).toEqual(['Stew', 'Oats', 'Salad']);
  });
  it('offers sides beside a dinner and breakfasts for breakfast', () => {
    expect(suggest(ALL, { ...base, meal: 'dinner', extra: true }).favorites.map((x) => x.name)).toEqual(['Salad']);
    expect(suggest(ALL, { ...base, meal: 'breakfast' }).others[0].name).toBe('Oats');
  });
});

describe('nextGap', () => {
  const days = ['2026-12-21', '2026-12-22', '2026-12-23', '2026-12-24'];
  const empty = (...open: string[]) => (d: string): boolean => open.includes(d);
  it('moves forward first, then back, and never to a day already gone', () => {
    expect(nextGap(days, empty('2026-12-22', '2026-12-24'), '2026-12-23', '2026-12-21')).toBe('2026-12-24');
    expect(nextGap(days, empty('2026-12-22'), '2026-12-23', '2026-12-22')).toBe('2026-12-22');
    expect(nextGap(days, empty('2026-12-21'), '2026-12-23', '2026-12-22')).toBeNull();
  });
});
