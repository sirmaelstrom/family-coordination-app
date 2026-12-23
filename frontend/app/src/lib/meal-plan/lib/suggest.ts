// What to offer for an empty meal, best first. Rune-free so vitest reaches it.

import type { MealType, RecipeType } from './types';

export interface Candidate {
  recipeId: number;
  name: string;
  recipeType: RecipeType;
}

export interface Suggestions<T> {
  /** Favourites of the right kind, the ones nobody has had lately first. */
  favorites: T[];
  /** Everything else, the right kind first and what was eaten lately last. */
  others: T[];
}

/** The kinds of recipe each meal is usually made from; `extra` is a second dish beside one already there. */
function kindsFor(meal: MealType, extra: boolean): RecipeType[] {
  if (extra) return ['side', 'sauce', 'dessert'];
  if (meal === 'breakfast') return ['breakfast'];
  if (meal === 'snack') return ['snack', 'dessert'];
  return ['main'];
}

/** `lastEaten` holds "YYYY-MM-DD" for recipes on the plan recently or later this week. */
export function suggest<T extends Candidate>(
  recipes: T[],
  opts: { meal: MealType; extra: boolean; favoriteIds: ReadonlySet<number>; lastEaten: ReadonlyMap<number, string> },
): Suggestions<T> {
  const kinds = kindsFor(opts.meal, opts.extra);
  const kindRank = (r: T): number => {
    const at = kinds.indexOf(r.recipeType);
    return at === -1 ? kinds.length : at;
  };
  const eaten = (r: T): string => opts.lastEaten.get(r.recipeId) ?? '';
  const order = (a: T, b: T): number =>
    kindRank(a) - kindRank(b) || eaten(a).localeCompare(eaten(b)) || a.name.localeCompare(b.name);
  const favorites = recipes
    .filter((r) => opts.favoriteIds.has(r.recipeId) && kinds.includes(r.recipeType))
    .toSorted(order);
  const shown = new Set(favorites.map((r) => r.recipeId));
  return { favorites, others: recipes.filter((r) => !shown.has(r.recipeId)).toSorted(order) };
}

/** The next day after `from` with an empty slot, wrapping to an earlier one that is not before `notBefore`. */
export function nextGap(days: string[], isEmpty: (date: string) => boolean, from: string, notBefore: string): string | null {
  const open = days.filter((d) => d >= notBefore && d !== from && isEmpty(d));
  return open.find((d) => d > from) ?? open[0] ?? null;
}
