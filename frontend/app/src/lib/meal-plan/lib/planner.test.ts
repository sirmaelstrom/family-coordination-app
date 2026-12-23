import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('$app/navigation', () => ({ goto: vi.fn(), beforeNavigate: vi.fn() }));
vi.mock('$app/paths', () => ({ resolve: (p: string) => p }));
vi.mock('./api', async () => {
  const { ApiError } = await vi.importActual<typeof import('#lib/api/client.ts')>('#lib/api/client.ts');
  return { ApiError, getBoard: vi.fn(), addEntry: vi.fn(), moveEntry: vi.fn(), setEntryServings: vi.fn(), removeEntry: vi.fn() };
});
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

vi.mock('#lib/shopping-list/lib/api.ts', () => ({ generateFromMealPlan: vi.fn() }));

import { generateFromMealPlan } from '#lib/shopping-list/lib/api.ts';
import { ApiError, addEntry, getBoard, moveEntry, removeEntry, setEntryServings, type AddEntryBody } from './api';
import { makeList } from './make-list';
import { planner, type Slot } from './planner.svelte';
import { mealPlanStore as store } from './state.svelte';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { MealPlanEntryDto } from './types';

const MON = '2026-10-12';
const TUE = '2026-10-13';
const WED = '2026-10-14';
const SUN = '2026-10-18';
const LONG_AGO = '2026-01-01';

/** Each add waits until the test answers it. */
let calls: { body: AddEntryBody; save: () => void; fail: () => void }[] = [];
let nextId = 100;
const dinners = () =>
  (store.board?.entries ?? [])
    .filter((e) => e.mealType === 'dinner')
    .map((e) => `${e.date.slice(8)} ${e.customMealName}`)
    .sort();
const settle = () => new Promise((r) => setTimeout(r));

beforeEach(() => {
  vi.clearAllMocks();
  calls = [];
  vi.mocked(addEntry).mockImplementation(
    (body) =>
      new Promise<MealPlanEntryDto>((resolve, reject) => {
        calls.push({
          body,
          save: () =>
            resolve({
              mealPlanId: 1,
              entryId: nextId++,
              date: body.date,
              mealType: body.mealType,
              recipe: null,
              customMealName: body.customMealName ?? null,
              notes: body.notes ?? null,
              servings: null,
              version: 7,
            }),
          fail: () => reject(new TypeError('Failed to fetch')),
        });
      }),
  );
  store.weekStart = MON;
  store.board = { weekStartDate: MON, mealPlanId: 1, entries: [] };
  planner.fill({ date: MON, meal: 'dinner' });
});

describe('filling the week', () => {
  it('takes picks faster than they save, each on its own night, sent one after another', async () => {
    void planner.add({ customMealName: 'Soup' }, LONG_AGO);
    void planner.add({ customMealName: 'Tacos' }, LONG_AGO);
    void planner.add({ customMealName: 'Pie' }, LONG_AGO);

    expect(dinners()).toEqual(['12 Soup', '13 Tacos', '14 Pie']); // there before any of them is saved
    expect(planner.picking?.date).toBe('2026-10-15');

    for (let i = 0; i < 3; i++) {
      await settle();
      expect(calls).toHaveLength(i + 1);
      calls[i].save();
    }
    await settle();
    expect(calls.map((c) => c.body.date)).toEqual([MON, TUE, WED]);
    expect(dinners()).toEqual(['12 Soup', '13 Tacos', '14 Pie']);
    expect(store.board!.entries.every((e) => e.entryId > 0)).toBe(true);
  });

  it('goes back to the night whose pick did not save, and says so', async () => {
    const added = planner.add({ customMealName: 'Soup' }, LONG_AGO);
    expect(planner.picking?.date).toBe(TUE);
    await settle();
    calls[0].fail();

    expect(await added).toBe(false);
    expect(dinners()).toEqual([]);
    expect(planner.picking?.date).toBe(MON);
    expect(planner.added).toBeNull();
    expect(showToast).toHaveBeenCalledWith({ message: "Couldn't add that meal right now.", kind: 'error' });
  });

  it('stays where the person is when an earlier pick fails', async () => {
    const first = planner.add({ customMealName: 'Soup' }, LONG_AGO);
    void planner.add({ customMealName: 'Tacos' }, LONG_AGO);
    await settle();
    calls[0].fail();
    await first;
    expect(planner.picking?.date).toBe(WED);
    await settle();
    calls[1].save();
    await settle();
    expect(dinners()).toEqual(['13 Tacos']);
  });

  it('closes after the last empty night only once that one is saved, and counts one pick for it', async () => {
    store.board!.entries = [MON, TUE, WED, '2026-10-15', '2026-10-16', '2026-10-17'].map((date, i) => ({
      mealPlanId: 1, entryId: i + 1, date, mealType: 'dinner' as const, recipe: null, customMealName: 'x', notes: null, servings: null, version: 1,
    }));
    planner.fill({ date: SUN, meal: 'dinner' });
    void planner.add({ customMealName: 'Roast' }, LONG_AGO);
    void planner.add({ customMealName: 'Stew' }, LONG_AGO);
    await settle();
    expect(planner.picking?.date).toBe(SUN);
    expect(calls).toHaveLength(1);
    calls[0].save();
    await settle();
    expect(planner.picking).toBeNull();
  });
});

describe('a dish that is still being saved', () => {
  it('is taken back with its real id once it has one', async () => {
    vi.mocked(removeEntry).mockResolvedValue(undefined as never);
    void planner.add({ customMealName: 'Soup' }, LONG_AGO);
    void planner.undoAdded();
    expect(planner.picking?.date).toBe(MON);
    await settle();
    expect(removeEntry).not.toHaveBeenCalled();
    calls[0].save();
    await settle();
    expect(removeEntry).toHaveBeenCalledWith(1, expect.any(Number), 7);
    expect(vi.mocked(removeEntry).mock.calls[0][1]).toBeGreaterThan(0);
    expect(dinners()).toEqual([]);
  });

  it('moves with its real id once it has one', async () => {
    vi.mocked(moveEntry).mockImplementation(async (_, entryId, to) => ({ ...store.board!.entries.find((e) => e.entryId === entryId)!, ...to, version: 8 }));
    void planner.add({ customMealName: 'Soup' }, LONG_AGO);
    void planner.move({ date: MON, meal: 'dinner' }, { date: SUN, meal: 'dinner' });
    await settle();
    expect(moveEntry).not.toHaveBeenCalled();
    calls[0].save();
    await settle();
    expect(vi.mocked(moveEntry).mock.calls[0][1]).toBeGreaterThan(0);
    expect(dinners()).toEqual(['18 Soup']);
  });
});

describe('dishes already on the plan', () => {
  /** The database never gives the same one twice. */
  let lastVersion = 1000;
  const on = (date: string, meal: Slot['meal'] = 'dinner'): Slot => ({ date, meal });
  const dish = (entryId: number, name: string, date: string, over: Partial<MealPlanEntryDto> = {}): MealPlanEntryDto => ({
    mealPlanId: 1,
    entryId,
    date,
    mealType: 'dinner',
    recipe: { recipeId: entryId, name, imagePath: null, recipeType: 'main', servings: 4 },
    customMealName: null,
    notes: null,
    servings: null,
    version: ++lastVersion,
    ...over,
  });
  const side = (entryId: number, name: string, date: string): MealPlanEntryDto =>
    dish(entryId, name, date, { recipe: { recipeId: entryId, name, imagePath: null, recipeType: 'side', servings: 4 } });

  /** The server: a write needs the version the row has now, and gives it the next one. */
  let rows: Map<number, MealPlanEntryDto>;
  let refuse: Set<number>;
  const write = (entryId: number, version: number, change: Partial<MealPlanEntryDto>): MealPlanEntryDto => {
    const row = rows.get(entryId);
    if (!row || refuse.has(entryId) || row.version !== version) throw new ApiError(409, 'stale');
    const next = { ...row, ...change, version: ++lastVersion };
    rows.set(entryId, next);
    return next;
  };
  const plan = (...entries: MealPlanEntryDto[]): void => {
    rows = new Map(entries.map((e) => [e.entryId, e]));
    store.board = { weekStartDate: MON, mealPlanId: 1, entries: [...entries] };
  };
  const names = (date: string): string[] => planner.at(on(date)).map((e) => e.recipe!.name);
  const undo = () => vi.mocked(showToast).mock.lastCall![0].action!.onClick();

  beforeEach(() => {
    refuse = new Set();
    planner.picking = null;
    vi.mocked(getBoard).mockImplementation(async () => ({ weekStartDate: MON, mealPlanId: 1, entries: [...rows.values()] }));
    vi.mocked(moveEntry).mockImplementation(async (_, id, to) => write(id, to.version!, { date: to.date, mealType: to.mealType }));
    vi.mocked(setEntryServings).mockImplementation(async (_, id, servings, version) => write(id, version!, { servings }));
    vi.mocked(removeEntry).mockImplementation(async (_, id, version) => {
      write(id, version!, {});
      rows.delete(id);
    });
  });

  it('sets the number on the dish it was set for, though the dish moves before it is written', async () => {
    plan(dish(1, 'Stew', MON), dish(2, 'Tacos', TUE));
    void planner.setPeople(on(MON), 8);
    await planner.move(on(MON), on(TUE));
    await planner.settled();
    expect(names(MON)).toEqual(['Tacos']);
    expect(names(TUE)).toEqual(['Stew']);
    expect(rows.get(1)!.servings).toBe(8);
    expect(rows.get(2)!.servings).toBeNull();
    expect(showToast).toHaveBeenCalledTimes(1); // the move; nothing was refused
  });

  it('writes only the last of several numbers', async () => {
    plan(dish(1, 'Stew', MON));
    for (const n of [5, 6, 7]) void planner.setPeople(on(MON), n);
    expect(planner.people(on(MON))).toBe(7);
    await planner.settled();
    expect(vi.mocked(setEntryServings).mock.calls.map((c) => c[2])).toEqual([7]);
    expect(planner.people(on(MON))).toBe(7);
  });

  it("takes the plan's number off when the recipe's own is picked", async () => {
    plan(dish(1, 'Stew', MON, { servings: 8 }));
    void planner.setPeople(on(MON), 4);
    await planner.settled();
    expect(vi.mocked(setEntryServings).mock.calls[0][2]).toBeNull();
    expect(planner.people(on(MON))).toBe(4);
  });

  it('shows the number saved for a recipe that has lost its yield, and takes it off', async () => {
    const noYield = dish(1, 'Stew', MON, { servings: 20 });
    plan({ ...noYield, recipe: { ...noYield.recipe!, servings: null } }, { ...dish(2, 'Tacos', TUE), recipe: { ...noYield.recipe!, servings: null } });
    expect(planner.people(on(MON))).toBe(20);
    expect(planner.people(on(TUE))).toBeNull(); // nothing to scale and nothing saved
    void planner.setPeople(on(MON), null);
    expect(planner.people(on(MON))).toBeNull();
    await planner.settled();
    expect(vi.mocked(setEntryServings).mock.calls.map((c) => c[2])).toEqual([null]);
    expect(rows.get(1)!.servings).toBeNull();
  });

  it('refuses a number for a dish somebody else has changed since', async () => {
    plan(dish(1, 'Stew', MON));
    rows.set(1, { ...rows.get(1)!, servings: 2, version: ++lastVersion });
    void planner.setPeople(on(MON), 8);
    await planner.settled();
    await settle();
    expect(rows.get(1)!.servings).toBe(2);
    expect(planner.people(on(MON))).toBe(2);
  });

  it('takes no number for a dish being put back until it is saved again', async () => {
    plan(dish(1, 'Stew', MON, { servings: 8 }));
    await planner.remove(planner.at(on(MON))[0]);
    undo();
    expect(names(MON)).toEqual(['Stew']);
    expect(planner.people(on(MON))).toBeNull();
    void planner.setPeople(on(MON), 6);
    await settle();
    expect(setEntryServings).not.toHaveBeenCalled();
    calls[0].save();
    await settle();
    expect(vi.mocked(setEntryServings).mock.calls.map((c) => [c[1] > 0, c[2]])).toEqual([[true, 8]]);
  });

  it('puts back the same dishes when a move is undone, and leaves what was added beside them', async () => {
    plan(dish(1, 'Stew', MON), side(2, 'Rice', MON), dish(3, 'Tacos', TUE));
    await planner.move(on(MON), on(TUE));
    expect([names(MON), names(TUE)]).toEqual([['Tacos'], ['Stew', 'Rice']]);
    const later = side(4, 'Salad', TUE);
    rows.set(4, later);
    store.board!.entries.push(later);
    undo();
    await planner.settled();
    expect([names(MON), names(TUE)]).toEqual([['Stew', 'Rice'], ['Tacos', 'Salad']]);
  });

  it('puts everything back when one dish of a swap is refused, and does not say it moved', async () => {
    plan(dish(1, 'Stew', MON), dish(2, 'Tacos', TUE));
    refuse.add(2);
    await planner.move(on(MON), on(TUE));
    await planner.settled();
    await settle();
    expect([rows.get(1)!.date, rows.get(2)!.date]).toEqual([MON, TUE]);
    expect([names(MON), names(TUE)]).toEqual([['Stew'], ['Tacos']]);
    expect(vi.mocked(showToast).mock.calls.map((c) => c[0].message)).toEqual([expect.stringContaining('just changed')]);
  });

  it('says a dish is removed only when it is', async () => {
    plan(dish(1, 'Stew', MON));
    refuse.add(1);
    await planner.remove(planner.at(on(MON))[0]);
    expect(names(MON)).toEqual(['Stew']);
    expect(vi.mocked(showToast).mock.calls.some((c) => c[0].message?.startsWith('Removed'))).toBe(false);
  });

  it('waits for what is still being saved before it makes the list, and makes one', async () => {
    plan(dish(1, 'Stew', MON));
    let had: string[] = [];
    vi.mocked(generateFromMealPlan).mockImplementation(async () => {
      had = [...rows.values()].map((e) => `${e.recipe?.name ?? e.customMealName} for ${e.servings}`);
      return { id: 5, itemCount: 3 } as never;
    });
    void planner.setPeople(on(MON), 8);
    void planner.put(on(TUE), { customMealName: 'Soup' });
    const [first] = [makeList(MON, LONG_AGO), makeList(MON, LONG_AGO)];
    await settle();
    expect(generateFromMealPlan).not.toHaveBeenCalled(); // the soup is not saved yet
    rows.set(9, dish(9, '', TUE, { recipe: null, customMealName: 'Soup' }));
    calls[0].save();
    await first;
    expect(generateFromMealPlan).toHaveBeenCalledTimes(1);
    expect(had).toEqual(['Stew for 8', 'Soup for null']);
    expect(planner.listing).toBe(false);
  });
});

it('knows a dish by its first id after it has its own', async () => {
  void planner.add({ customMealName: 'Soup' }, LONG_AGO);
  const first = store.board!.entries[0].entryId;
  expect(planner.idOf(first)).toBe(first);
  await settle();
  calls[0].save();
  await settle();
  expect(planner.idOf(first)).toBe(store.board!.entries[0].entryId);
  expect(planner.idOf(first)).toBeGreaterThan(0);
});
