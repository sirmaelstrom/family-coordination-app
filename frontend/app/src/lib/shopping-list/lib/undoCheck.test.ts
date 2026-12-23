import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('./api', async () => {
  const { ApiError } = await vi.importActual<typeof import('#lib/api/client.ts')>('#lib/api/client.ts');
  return { ApiError, getList: vi.fn(), listLists: vi.fn(), patchItem: vi.fn() };
});
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { ShoppingListState } from './shoppingListState.svelte';
import { ApiError, getList, listLists, patchItem } from './api';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { ShoppingListDto, ShoppingListItemDto } from './types';

// Two lists whose items share id 1: Milk (unchecked) on list 1, Nails (checked) on list 2. An in-memory server
// answers by (list, item, version), so a write that reaches the wrong list shows up as a PATCH to list 2.
const row = (name: string, isChecked: boolean, version: number): ShoppingListItemDto => ({
  id: 1,
  name,
  quantity: 1,
  unit: null,
  category: 'Other',
  isChecked,
  checkedAt: null,
  sortOrder: 1,
  addedByName: null,
  addedByInitials: null,
  addedByPictureUrl: null,
  version,
});

let server: Record<number, ShoppingListItemDto[]>;
let nextGet: ((id: number) => Promise<ShoppingListDto>) | null;
let sl: ShoppingListState;

const dto = (id: number): ShoppingListDto =>
  ({ id, name: `List ${id}`, isFavorite: false, isArchived: false, hasMealPlan: false, items: server[id].map((r) => ({ ...r })) }) as ShoppingListDto;
const milk = () => sl.list!.items.find((i) => i.name === 'Milk')!;
const toasts = () => vi.mocked(showToast).mock.calls.map(([t]) => t.message);
const patches = () => vi.mocked(patchItem).mock.calls.filter(([, , body]) => body.isChecked !== undefined).map(([listId, id, body]) => [listId, id, body.isChecked, body.version]);

/** Check Milk on the shown list; returns the ref App.svelte captures for the Undo toast. */
async function checkMilk() {
  const item = milk();
  const listId = sl.list?.id ?? null;
  expect(await sl.setChecked(item, true)).toBe('ok');
  return { listId, id: item.id, name: item.name };
}

async function failSwitchTo2() {
  nextGet = () => Promise.reject(new Error('Synthetic load failed'));
  await sl.selectList(2);
  expect(sl.error).toBe("Couldn't load the latest list. Try again.");
  expect(sl.list?.id).toBe(1); // the old rows stay on screen
}

beforeEach(async () => {
  vi.resetAllMocks();
  server = { 1: [row('Milk', false, 11)], 2: [row('Nails', true, 22)] };
  nextGet = null;
  vi.mocked(listLists).mockImplementation(async () => [
    { id: 1, name: 'List 1', isFavorite: false, itemCount: 1, uncheckedCount: 1 },
    { id: 2, name: 'List 2', isFavorite: false, itemCount: 1, uncheckedCount: 0 },
  ]);
  vi.mocked(getList).mockImplementation((id: number) => {
    const once = nextGet;
    nextGet = null;
    return once ? once(id) : Promise.resolve(dto(id));
  });
  vi.mocked(patchItem).mockImplementation(async (listId, id, body) => {
    const r = server[listId].find((i) => i.id === id);
    if (!r) throw new ApiError(404, 'gone');
    if (r.version !== body.version) throw new ApiError(409, 'stale');
    Object.assign(r, { isChecked: body.isChecked, version: r.version + 1 });
    return { ...r };
  });
  sl = new ShoppingListState(1);
  await sl.load();
});

describe('Undo of a check (undoCheck)', () => {
  it('after a failed switch and Retry: never unchecks the other list’s item with the same id, and says so', async () => {
    await failSwitchTo2();
    const ref = await checkMilk(); // written to list 1, the list on screen
    await sl.load(); // Retry: list 2 lands, its item 1 is checked Nails
    expect(sl.list?.id).toBe(2);

    expect(await sl.undoCheck(ref)).toBe('other-list');
    await sl.settled();
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(server[2][0]).toMatchObject({ isChecked: true, version: 22 });
    expect(toasts()).toEqual(["Didn't undo Milk — it was checked on another list."]);
  });

  it('after a failed switch without Retry: the rows shown and the list selected disagree, so it writes nothing', async () => {
    await failSwitchTo2();
    const ref = await checkMilk();
    expect(await sl.undoCheck(ref)).toBe('switching');
    await sl.settled();
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(server[2][0]).toMatchObject({ isChecked: true, version: 22 });
    expect(toasts()).toEqual(["Didn't undo Milk while lists are switching — uncheck it yourself if needed."]);
  });

  it('during a slow switch: writes nothing to either list, and says the lists are switching', async () => {
    const ref = await checkMilk();
    let land!: () => void;
    nextGet = (id) => new Promise((r) => (land = () => r(dto(id))));
    const switching = sl.selectList(2);
    expect(await sl.undoCheck(ref)).toBe('switching');
    land();
    await switching;
    await sl.settled();
    expect(sl.list?.id).toBe(2);
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(server[2][0]).toMatchObject({ isChecked: true, version: 22 });
    expect(toasts()).toEqual(["Didn't undo Milk while lists are switching — uncheck it yourself if needed."]);
  });

  it('after a normal switch: writes nothing and says why', async () => {
    const ref = await checkMilk();
    await sl.selectList(2);
    expect(await sl.undoCheck(ref)).toBe('other-list');
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(toasts()).toEqual(["Didn't undo Milk — it was checked on another list."]);
  });

  it('on the same list: unchecks Milk with the token it holds now, silently', async () => {
    const ref = await checkMilk();
    expect(await sl.undoCheck(ref)).toBe('ok');
    expect(patches()).toEqual([[1, 1, true, 11], [1, 1, false, 12]]);
    expect(milk().isChecked).toBe(false);
    expect(toasts()).toEqual([]);
  });

  it('a row a poll replaced: resolves the fresh row and sends its version', async () => {
    const ref = await checkMilk();
    server[1][0].version = 40; // another tab touched it, still checked
    await sl.load();
    expect(await sl.undoCheck(ref)).toBe('ok');
    expect(patches()).toEqual([[1, 1, true, 11], [1, 1, false, 40]]);
  });

  it('a stale token: the version guard answers 409 and the conflict notice is the only one', async () => {
    const ref = await checkMilk();
    server[1][0].version = 50; // changed elsewhere, not yet polled
    expect(await sl.undoCheck(ref)).toBe('conflict');
    expect(patches()).toEqual([[1, 1, true, 11], [1, 1, false, 12]]);
    expect(toasts()).toEqual(['That item changed — the list was refreshed.']);
  });

  it('an item deleted since the check: writes nothing and says so', async () => {
    const ref = await checkMilk();
    server[1] = [];
    await sl.load();
    expect(await sl.undoCheck(ref)).toBe('gone');
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(toasts()).toEqual(["Didn't undo Milk — it isn't on this list anymore."]);
  });

  it('an item unchecked elsewhere since the check: writes nothing and says so', async () => {
    const ref = await checkMilk();
    Object.assign(server[1][0], { isChecked: false, version: 13 });
    await sl.load();
    expect(await sl.undoCheck(ref)).toBe('unchecked');
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(toasts()).toEqual(['Milk is already unchecked.']);
  });

  it('an item with another write in flight: writes nothing and says so', async () => {
    const ref = await checkMilk();
    let finish!: () => void;
    vi.mocked(patchItem).mockImplementationOnce(() => new Promise((r) => (finish = () => r({ ...server[1][0], quantity: 2, version: 13 }))));
    const bumping = sl.setQuantity(milk(), 1); // a quantity change on the wire
    expect(await sl.undoCheck(ref)).toBe('skipped');
    finish();
    await bumping;
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(vi.mocked(patchItem).mock.calls[1]).toEqual([1, 1, { quantity: 2, version: 12 }]);
    expect(toasts()).toEqual(["Didn't undo Milk — it's still saving. Uncheck it in a moment."]);
  });
});
