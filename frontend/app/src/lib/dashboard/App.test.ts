import { render } from 'svelte/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import dashboard from '../../../../../tests/FamilyCoordinationApp.Tests/Fixtures/Dashboard/dashboard.json';
import type { ShoppingListDto, ShoppingListSummaryDto } from '#lib/shopping-list/lib/types.ts';
import App from './App.svelte';
import { dashboardStore } from './lib/dashboardStore.svelte';
import { kitchen } from './lib/kitchen.svelte';
import type { DashboardDto, ShellContext } from './lib/types';

vi.mock('$app/paths', () => ({ resolve: (path: string) => path }));
vi.mock('$app/navigation', () => ({ beforeNavigate: () => {}, goto: async () => {} }));
vi.mock('$app/state', () => ({ page: { state: {} } }));

const data = dashboard as unknown as DashboardDto;
const summary = (id: number, name: string, uncheckedCount: number) => ({ id, name, uncheckedCount }) as ShoppingListSummaryDto;
const list = (id: number, name: string, ...items: [name: string, isChecked: boolean][]) =>
  ({ id, name, items: items.map(([item, isChecked], i) => ({ id: i, name: item, isChecked, category: 'Pantry', sortOrder: i })) }) as unknown as ShoppingListDto;

/** The words on Home, one space between any two. */
const home = (): string =>
  render(App, { props: { ctx: {} as ShellContext } })
    .body.replace(/<!--.*?-->/g, '')
    .replace(/<[^>]+>/g, ' ')
    .replace(/\s+/g, ' ');

beforeEach(() => {
  dashboardStore.loading = false;
  dashboardStore.data = { ...data, oldChores: [] };
  kitchen.lists = null;
  kitchen.topList = null;
});

describe('still to buy, on Home', () => {
  it('counts the current list and links the others that have something left', () => {
    kitchen.lists = [summary(1, 'Groceries', 2), summary(2, 'Hardware', 4), summary(3, 'Last month', 0)];
    kitchen.topList = list(1, 'Groceries', ['Rice', false], ['Salt', true], ['Oats', false]);

    const words = home();
    expect(words).toContain('Still to buy 2 Pantry Rice, Oats Hardware 4 left');
    expect(words).not.toContain('Last month');
  });

  it('keeps the way to the other lists when the current one is done', () => {
    dashboardStore.data = { ...data, oldChores: [], shopping: { remaining: 0, checked: 1, total: 1 } };
    kitchen.lists = [summary(1, 'Groceries', 0), summary(2, 'Hardware', 4)];
    kitchen.topList = list(1, 'Groceries', ['Salt', true]);

    expect(home()).toContain('Still to buy Nothing left on Groceries. Hardware 4 left');
  });

  it('says so when there is nothing on any list', () => {
    dashboardStore.data = { ...data, oldChores: [], shopping: { remaining: 0, checked: 0, total: 0 } };
    expect(home()).toContain('Still to buy Nothing left to buy.');
  });

  it("falls back to the server's count when the list can't be read", () => {
    expect(home()).toContain('Still to buy 5 ');
    expect(home()).not.toContain('Nothing left');
  });
});

describe('old chores, on Home', () => {
  it('asks about each, with the day it was due or added', () => {
    dashboardStore.data = data;
    expect(home()).toContain(
      'Still need these? 🔧 Fix the gate Due March 17 Keep Delete 📦 Sort the garage shelves Added April 2 Keep Delete',
    );
  });

  it('gives the year when it was another one', () => {
    dashboardStore.data = { ...data, today: '2027-01-05' };
    expect(home()).toContain('Due March 17, 2026');
  });

  it('asks about three at a time and says how many are left', () => {
    dashboardStore.data = { ...data, oldChores: [1, 2, 3, 4, 5].map((id) => ({ ...data.oldChores[0], id, name: `Chore ${id}` })) };
    const words = home();
    expect(words).toContain('Chore 3');
    expect(words).not.toContain('Chore 4');
    expect(words).toContain('2 more after these.');
  });

  it('asks nothing when no chore is old', () => {
    expect(home()).not.toContain('Still need');
  });
});
