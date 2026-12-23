// Reading a planned meal as people do: one main dish and what goes beside it. Rune-free for vitest.

import { addDays, monthDay } from './dates';
import type { MealPlanEntryDto, MealType } from './types';

/** "Dec 21 – 27", or "Dec 28 – Jan 3" across a month end. */
export function shortRange(monday: string): string {
  const [from, to] = [monthDay(monday), monthDay(addDays(monday, 6))];
  return `${from} – ${from.split(' ')[0] === to.split(' ')[0] ? to.split(' ')[1] : to}`;
}

export const dishName = (e: MealPlanEntryDto): string => e.recipe?.name ?? e.customMealName ?? '';

/** The dish a meal is named after: its main, else the first thing on it. */
export function mainDish<T extends MealPlanEntryDto>(entries: T[]): T | null {
  return entries.find((e) => e.recipe?.recipeType === 'main') ?? entries[0] ?? null;
}

/** The main dish first, then the rest in the order they were added. */
export function dishesOf<T extends MealPlanEntryDto>(entries: T[]): T[] {
  const main = mainDish(entries);
  return main ? [main, ...entries.filter((e) => e !== main)] : [];
}

/** How many a dish is cooked for: the plan's number, else the recipe's own. */
export const cookingFor = (e: MealPlanEntryDto): number | null => e.servings ?? e.recipe?.servings ?? null;

/**
 * Dishes that say how many they are for. A recipe with no yield has nothing to scale from, so it says so only when the
 * plan already has a number for it: that one has to be seen to be taken off.
 */
export const scalable = <T extends MealPlanEntryDto>(entries: T[]): T[] =>
  entries.filter((e) => e.recipe != null && (e.servings != null || (e.recipe.servings ?? 0) > 0));

export const MEAL_NAME: Record<MealType, string> = {
  breakfast: 'breakfast',
  lunch: 'lunch',
  dinner: 'dinner',
  snack: 'snack',
};
export const capital = (s: string): string => s.charAt(0).toUpperCase() + s.slice(1);
