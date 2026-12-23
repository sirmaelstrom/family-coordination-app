// Pure board transforms, rune-free so vitest can run them as they are: the store (state.svelte.ts) stays a thin
// reactive shell over these.

import type { MealPlanEntryDto, MealType } from './types';

/**
 * The week grid's rows: the three main meals always, Snack only when an entry
 * carries it (an empty Snack row on every week would be noise; a hidden snack
 * entry is a bug).
 */
export function weekMealRows(entries: Pick<MealPlanEntryDto, 'mealType'>[]): MealType[] {
  const rows: MealType[] = ['breakfast', 'lunch', 'dinner'];
  return entries.some((e) => e.mealType === 'snack') ? [...rows, 'snack'] : rows;
}

/**
 * Re-slot one entry (optimistic move / failure revert — the revert is just the
 * same transform aimed back at the original slot). Immutable: a new array with
 * a new object for the moved entry; everything else is untouched. A missing
 * entry (already removed by someone else) is a no-op.
 */
export function applyEntryMove(
  entries: MealPlanEntryDto[],
  mealPlanId: number,
  entryId: number,
  date: string,
  mealType: MealType,
): MealPlanEntryDto[] {
  return entries.map((e) =>
    e.mealPlanId === mealPlanId && e.entryId === entryId ? { ...e, date, mealType } : e,
  );
}

/** Merge the server's authoritative echo over the optimistic entry (by identity). */
export function replaceEntry(
  entries: MealPlanEntryDto[],
  updated: MealPlanEntryDto,
): MealPlanEntryDto[] {
  return entries.map((e) =>
    e.mealPlanId === updated.mealPlanId && e.entryId === updated.entryId ? updated : e,
  );
}
