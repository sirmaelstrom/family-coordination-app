import { beforeEach, expect, it, vi } from 'vitest';
import { render } from 'svelte/server';

vi.mock('$app/navigation', () => ({ goto: vi.fn(), beforeNavigate: vi.fn() }));
vi.mock('$app/state', () => ({ page: { state: {} } }));
vi.mock('$app/paths', () => ({ resolve: (path: string) => path }));

import WeekDeck from './WeekDeck.svelte';
import { mealPlanStore as store } from '../state.svelte';
import type { MealPlanEntryDto } from '../types';

const WEEK = '2026-11-16'; // Mon Nov 16 – Sun Nov 22
const THU = '2026-11-19';

beforeEach(() => {
  const dinner = (day: number): MealPlanEntryDto => ({
    entryId: day,
    date: `2026-11-${day}`,
    mealType: 'dinner',
    recipe: { recipeId: day, name: `Dish ${day}`, imagePath: `/uploads/1/${day}.jpg`, recipeType: 'main', servings: null },
  }) as unknown as MealPlanEntryDto;
  store.weekStart = WEEK;
  store.board = { weekStartDate: WEEK, mealPlanId: 1, entries: [16, 17, 18, 19, 20, 21, 22].map(dinner) };
});

it("the phone's week loads one full-size photo: the day in view", () => {
  const html = render(WeekDeck, {
    props: { weekStart: WEEK, date: THU, today: THU, meals: [], onNear: () => {}, onSettle: () => {} },
  }).body;
  const photos = [...html.matchAll(/<img[^>]*src="([^"]*)"/g)].map((m) => m[1]);
  expect(photos).toHaveLength(7);
  expect(photos.filter((src) => !src.endsWith('?size=small'))).toEqual(['/uploads/1/19.jpg']);
});
