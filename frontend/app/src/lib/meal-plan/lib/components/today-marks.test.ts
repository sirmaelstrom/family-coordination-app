import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render } from 'svelte/server';

// Every "today" mark in the meal plan takes the day from its owner's TodayClock. None reads the clock itself: a
// clock read inside a component has no reactive dependency, so it kept yesterday's marks after midnight
// (from fca#170's review).
//
// Server renders of the real components, under a fake clock that DISAGREES with the owner: a mark that follows the
// wall clock here is a mark that would go stale. (The clock itself is in ../today.test.ts.)

vi.mock('$app/navigation', () => ({ goto: vi.fn(), beforeNavigate: vi.fn() }));
vi.mock('$app/state', () => ({ page: { state: {} } }));
vi.mock('$app/paths', () => ({ resolve: (path: string) => path }));

import DayStrip from './DayStrip.svelte';
import WeekRows from './WeekRows.svelte';
import WeekWall from './WeekWall.svelte';
import { weekDays } from '../dates';
import { mealPlanStore as store } from '../state.svelte';

const THU = '2026-11-19';
const FRI = '2026-11-20';
const NEXT_MONDAY = '2026-11-23';
const WEEK = '2026-11-16'; // Mon Nov 16 – Sun Nov 22
const noop = (): void => {};

/** The date beside each "Today" in a view that names today's column or row so. */
function markedDates(html: string): string[] {
  const text = html.replace(/<!--.*?-->/gs, '');
  return [...text.matchAll(/<b[^>]*>Today<\/b>\s*<span[^>]*>([^<]*)<\/span>/g)].map((m) => m[1]);
}

describe('today marks follow the owner, not a clock read of their own', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date(2026, 10, 19, 23, 59, 30)); // the wall clock says Thursday
    store.weekStart = WEEK;
    store.board = { weekStartDate: WEEK, mealPlanId: 1, entries: [] };
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it('the desktop week', () => {
    const wall = (today: string): string[] =>
      markedDates(render(WeekWall, { props: { weekStart: WEEK, date: THU, today, meals: ['lunch'], onSelect: noop } }).body);
    expect(wall(THU)).toEqual(['Nov 19']);
    expect(wall(FRI)).toEqual(['Nov 20']);
    expect(wall(NEXT_MONDAY)).toEqual([]);
  });

  it('the phone week', () => {
    const rows = (today: string): string[] =>
      markedDates(render(WeekRows, { props: { weekStart: WEEK, today, onOpenDay: noop } }).body);
    expect(rows(THU)).toEqual(['Nov 19']);
    expect(rows(FRI)).toEqual(['Nov 20']);
    expect(rows(NEXT_MONDAY)).toEqual([]);
  });

  it('the strip of days', () => {
    const strip = (today: string): string[] =>
      [...render(DayStrip, { props: { days: weekDays(WEEK), selected: THU, today, onPick: noop } }).body
        .replace(/<!--.*?-->/gs, '')
        .matchAll(/<span class="day[^"]*">([^<]*)<\/span>/g)].map((m) => m[1]);
    expect(strip(THU)[3]).toBe('Today');
    expect(strip(FRI).slice(3, 5)).toEqual(['Thu', 'Today']);
    expect(strip(NEXT_MONDAY)).not.toContain('Today');
  });
});
