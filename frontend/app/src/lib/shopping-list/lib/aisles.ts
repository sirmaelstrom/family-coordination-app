// The order the shop is walked in, and which of the household's aisles an item belongs to.

import { STANDARD_CATEGORIES } from './api';
import type { ShoppingListItemDto } from './types';

/** The order every new household is given (Data/SeedData.cs). Nobody chose it, so it says nothing about a shop. */
const SEEDED = ['Meat', 'Produce', 'Dairy', 'Pantry', 'Spices', 'Frozen', 'Bakery', 'Beverages', 'Other'];

/** What POST /recipes/parse-ingredient suggests, where a household's list has no aisle of that name. */
const NEAREST: Record<string, string> = {
  Eggs: 'Dairy',
  Seafood: 'Meat',
  'Bread & Bakery': 'Bakery',
  'Grains & Pasta': 'Pantry',
  'Canned & Jarred': 'Pantry',
  Condiments: 'Pantry',
  'Oils & Fats': 'Pantry',
  Baking: 'Pantry',
  'Nuts & Seeds': 'Pantry',
};

/**
 * The household's own order once somebody has moved an aisle in Settings; the usual shop layout until then. Adding an
 * aisle puts it last, deleting one leaves a gap and renaming one leaves it where it was: none of that says anything
 * about a shop. So the added ones follow the layout, and a new name among the seeded ones takes the missing one's place.
 */
export function walkOrder(household: string[]): string[] {
  if (household.length === 0) return [...STANDARD_CATEGORIES];
  const added = household.findLastIndex((name) => SEEDED.includes(name)) + 1;
  const places = new Map<string, string>();
  let at = 0;
  for (const seeded of SEEDED) {
    const here = household[at];
    if (here !== seeded && household.includes(seeded)) return household;
    if (at === added || (here !== seeded && SEEDED.includes(here))) continue;
    places.set(seeded, here);
    at++;
  }
  return [...STANDARD_CATEGORIES.flatMap((name) => places.get(name) ?? []), ...household.slice(added)];
}

/** The aisle for a new item: where the same thing already sits on this list, else the nearest one the shop has. */
export function aisleFor(name: string, suggested: string, aisles: string[], items: ShoppingListItemDto[]): string {
  const known = items.find((i) => i.name.trim().toLowerCase() === name.trim().toLowerCase())?.category;
  if (known) return known;
  if (aisles.includes(suggested)) return suggested;
  const nearest = NEAREST[suggested];
  if (nearest && aisles.includes(nearest)) return nearest;
  return aisles.includes('Other') ? 'Other' : (aisles.at(-1) ?? 'Other');
}

export interface Aisle {
  name: string;
  items: ShoppingListItemDto[];
  left: number;
}

/**
 * Items by aisle in walking order. Within an aisle what is still to get comes first, except that `held` items (just
 * ticked) keep their place, so a second tap on the same spot takes the tick back. Aisles nobody listed go last.
 */
export function byAisle(items: ShoppingListItemDto[], order: string[], held: ReadonlySet<number> = new Set()): Aisle[] {
  const groups = new Map<string, ShoppingListItemDto[]>();
  for (const item of items) {
    const key = item.category || 'Other';
    groups.set(key, [...(groups.get(key) ?? []), item]);
  }
  const sunk = (i: ShoppingListItemDto): number => Number(i.isChecked && !held.has(i.id));
  const rank = (name: string): number => (order.includes(name) ? order.indexOf(name) : order.length);
  return [...groups.entries()]
    .sort(([a], [b]) => rank(a) - rank(b) || a.localeCompare(b))
    .map(([name, list]) => ({
      name,
      items: list.toSorted((a, b) => sunk(a) - sunk(b) || a.sortOrder - b.sortOrder),
      left: list.filter((i) => !i.isChecked).length,
    }));
}

/** The aisle to go to once `from` is done: the next one with something left, wrapping round; null when all is got. */
export function nextAisle(aisles: Aisle[], from: string): string | null {
  const at = aisles.findIndex((a) => a.name === from);
  const ahead = [...aisles.slice(at + 1), ...aisles.slice(0, Math.max(at, 0))];
  return ahead.find((a) => a.left > 0)?.name ?? null;
}

/** "2 lb apples, milk" is two items. A comma inside a number ("1,000") is not a break. */
export function splitItems(text: string): string[] {
  return text
    .split(/\n|,(?!\d{3}\b)/)
    .map((s) => s.trim())
    .filter(Boolean);
}
