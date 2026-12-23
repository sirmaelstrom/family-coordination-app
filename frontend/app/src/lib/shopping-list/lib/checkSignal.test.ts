import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

// Weak signal at the shop: what the shopper sees, and what the server holds, when a check-off's PATCH stalls, fails, or
// reaches the server and its answer is lost. The fake server keeps versions the way ShoppingListEndpoints'
// PATCH does: a gone row is 404, a token that is not the row's current one is 409, and every applied PATCH
// moves the token (UpdateItemAsync touches UpdatedAt so the xmin always changes).
vi.mock('./api', async () => {
  const { ApiError } = await vi.importActual<typeof import('#lib/api/client.ts')>('#lib/api/client.ts');
  return { ApiError, getList: vi.fn(), listLists: vi.fn(), patchItem: vi.fn() };
});
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { ShoppingListState } from './shoppingListState.svelte';
import { ApiError, getList, listLists, patchItem } from './api';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { ShoppingListDto, ShoppingListItemDto } from './types';

/** What the network does to each PATCH, in order (then 'up'). */
type Net = 'up' | 'slow' | 'stall' | 'down' | 'lose-answer' | 'replayed' | 'late' | '401' | '502';

const row = (id: number, name: string, isChecked: boolean, version: number): ShoppingListItemDto => ({
  id, name, quantity: 1, unit: null, category: 'Other', isChecked, checkedAt: null, sortOrder: id,
  addedByName: null, addedByInitials: null, addedByPictureUrl: null, version,
});

let server: Record<number, ShoppingListItemDto[]>;
let net: Net[];
let getDown: boolean;
let navigations: number;
let aborted: number;
let getStallOnce: boolean;
let sl: ShoppingListState;

const dto = (id: number): ShoppingListDto =>
  ({ id, name: `List ${id}`, isFavorite: false, isArchived: false, hasMealPlan: false, items: server[id].map((r) => ({ ...r })) }) as ShoppingListDto;

/** The server's PATCH: 404 gone, 409 stale token, else apply and move the token. */
function applyPatch(listId: number, id: number, body: { isChecked?: boolean; version?: number }): ShoppingListItemDto {
  const r = server[listId].find((i) => i.id === id);
  if (!r) throw new ApiError(404, 'gone');
  if (r.version !== body.version) throw new ApiError(409, 'stale');
  if (body.isChecked !== undefined && body.isChecked !== r.isChecked) {
    r.isChecked = body.isChecked;
    r.checkedAt = body.isChecked ? new Date().toISOString() : null;
  }
  r.version++;
  return { ...r };
}

/** Another shopper's writes, straight to the server. */
const other = {
  rename: (name: string) => { const r = server[1][0]; r.name = name; r.version++; },
  setChecked: (v: boolean) => { const r = server[1][0]; r.isChecked = v; r.version++; },
  remove: () => { server[1] = server[1].filter((i) => i.id !== 1); },
};

const milk = () => sl.list!.items.find((i) => i.id === 1)!;
const seen = () => {
  if (sl.list?.id !== 1) return `list ${sl.list?.id} on screen`;
  const r = sl.list.items.find((i) => i.id === 1);
  return r ? { checked: r.isChecked, version: r.version, name: r.name, pending: sl.pendingIds.has(1) } : 'gone';
};
const held = () => {
  const r = server[1].find((i) => i.id === 1);
  return r ? { checked: r.isChecked, version: r.version, name: r.name } : 'gone';
};
const toasts = () => vi.mocked(showToast).mock.calls.map(([t]) => t.message);
const patches = () => vi.mocked(patchItem).mock.calls.map(([l, i, b]) => [l, i, b.isChecked, b.version]);
const gets = () => vi.mocked(getList).mock.calls.length;
/** A request that never answers; an abort rejects it (as fetch does) and is counted. */
const hang = <T>(signal?: AbortSignal) =>
  new Promise<T>((_, reject) =>
    signal?.addEventListener('abort', () => { aborted++; reject(new DOMException('aborted', 'AbortError')); }, { once: true }));
const flush = (ms = 0) => vi.advanceTimersByTimeAsync(ms);

beforeEach(async () => {
  vi.resetAllMocks();
  vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
  server = { 1: [row(1, 'Milk', false, 11), row(2, 'Eggs', false, 20)], 2: [row(1, 'Nails', true, 22)] };
  net = [];
  getDown = false;
  navigations = 0;
  aborted = 0;
  getStallOnce = false;
  vi.mocked(listLists).mockImplementation(async () => [
    { id: 1, name: 'List 1', isFavorite: false, itemCount: 2, uncheckedCount: 2 },
    { id: 2, name: 'List 2', isFavorite: false, itemCount: 1, uncheckedCount: 0 },
  ]);
  vi.mocked(getList).mockImplementation(async (id: number, signal?: AbortSignal) => {
    if (getStallOnce) {
      getStallOnce = false;
      return hang(signal);
    }
    if (getDown) throw new TypeError('Failed to fetch');
    return dto(id);
  });
  vi.mocked(patchItem).mockImplementation((listId, id, body, signal) => {
    const mode = net.shift() ?? 'up';
    if (mode === 'stall') return hang(signal); // never reaches the server; an abort frees it
    if (mode === 'replayed') {
      // The connection dropped after the server applied it; the browser replayed the PATCH, which got the 409.
      try { applyPatch(listId, id, body); applyPatch(listId, id, body); } catch (e) { return Promise.reject(e); }
    }
    if (mode === '401') { navigations++; return new Promise(() => {}); } // apiFetch: redirect, never settle
    if (mode === '502') return Promise.reject(new ApiError(502, 'Bad Gateway'));
    if (mode === 'slow') {
      // Applied at once, answered after 800 ms: an ordinary slow answer.
      const answer = applyPatch(listId, id, body);
      return new Promise((resolve, reject) => {
        const t = setTimeout(() => resolve(answer), 800);
        signal?.addEventListener('abort', () => { aborted++; clearTimeout(t); reject(new DOMException('aborted', 'AbortError')); });
      });
    }
    if (mode === 'down') return Promise.reject(new TypeError('Failed to fetch'));
    if (mode === 'late') {
      // The server already has it and applies it 30 s later, whether or not the page aborts: a cancel frees the
      // page's connection but cannot take back a request the server received. Its answer never comes back.
      setTimeout(() => { try { applyPatch(listId, id, body); } catch { /* the server refused it */ } }, 30_000);
      return hang(signal);
    }
    try {
      const answer = applyPatch(listId, id, body);
      return mode === 'lose-answer' ? Promise.reject(new TypeError('Failed to fetch')) : Promise.resolve(answer);
    } catch (e) {
      return Promise.reject(e);
    }
  });
  sl = new ShoppingListState(1);
  await sl.load();
  vi.mocked(getList).mockClear();
});

afterEach(() => {
  vi.useRealTimers();
});

const CHANGED = 'That item changed — the list was refreshed.';
const GONE = "That item couldn't be updated — the list was refreshed.";
const FAILED = "Couldn't update that item right now.";
const MILK11 = { checked: false, version: 11, name: 'Milk' };

/** Start a check of Milk; read its outcome later. */
function startCheck(target = true) {
  const box: { outcome?: string } = {};
  void sl.setChecked(milk(), target).then((o) => (box.outcome = o));
  return box;
}

describe('a check-off on weak signal', () => {
  it('1 stall: the tick shows as pending, three bounded tries, then undone and reloaded (~22 s)', async () => {
    net = ['stall', 'stall', 'stall'];
    const run = startCheck();
    await flush(5_000);
    expect(seen()).toEqual({ ...MILK11, checked: true, pending: true });
    await flush(30_000);
    expect(run.outcome).toBe('failed');
    await sl.settled();
    expect(seen()).toEqual({ ...MILK11, pending: false });
    expect(held()).toEqual(MILK11);
    expect(patches()).toEqual([[1, 1, true, 11], [1, 1, true, 11], [1, 1, true, 11]]);
    expect(aborted).toBe(3); // each timed-out try was cancelled, not abandoned
    expect(gets()).toBe(1);
    expect(toasts()).toEqual([FAILED]);
  });

  it('1b stall then signal: the resend saves it at 7 s', async () => {
    net = ['stall', 'up'];
    const run = startCheck();
    await flush(7_000);
    expect(run.outcome).toBe('ok');
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
    expect(held()).toEqual({ checked: true, version: 12, name: 'Milk' });
    expect(toasts()).toEqual([]);
  });

  it('1c a stalled original that lands late never overwrites a newer change', async () => {
    net = ['late', 'up'];
    const run = startCheck();
    await flush(7_000);
    expect(run.outcome).toBe('ok'); // the resend saved v11 → v12
    other.setChecked(false); // another shopper unchecks it: v13
    await flush(30_000); // the original (token 11) reaches the server now
    expect(held()).toEqual({ checked: false, version: 13, name: 'Milk' });
  });

  it('2 fail then signal: the tick stays pending through the outage and saves on the resend', async () => {
    net = ['down', 'up'];
    const run = startCheck();
    await flush(500);
    expect(seen()).toEqual({ ...MILK11, checked: true, pending: true });
    await flush(1_000);
    expect(run.outcome).toBe('ok');
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
    expect(held()).toEqual({ checked: true, version: 12, name: 'Milk' });
    expect(toasts()).toEqual([]);
    expect(gets()).toBe(0);
  });

  it('2b fail throughout: undone, the reload fails too and says so', async () => {
    net = ['down', 'down', 'down'];
    getDown = true;
    const run = startCheck();
    await flush(10_000);
    expect(run.outcome).toBe('failed');
    await sl.settled();
    expect(seen()).toEqual({ ...MILK11, pending: false });
    expect(sl.error).toBe('No connection. Showing what was last loaded.');
    expect(toasts()).toEqual([FAILED]);
  });

  it('3 lost answer: the resend 409s, a read finds it checked, and the tick is kept as saved', async () => {
    net = ['lose-answer'];
    const run = startCheck();
    await flush(1_000);
    expect(run.outcome).toBe('ok');
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
    expect(held()).toEqual({ checked: true, version: 12, name: 'Milk' });
    expect(patches()).toEqual([[1, 1, true, 11], [1, 1, true, 11]]);
    expect(gets()).toBe(1);
    expect(toasts()).toEqual([]);
  });
});

describe('a check-off on weak signal, with someone or something else in the way', () => {
  it('another shopper renames before the tick lands: 409, no overwrite, their name shown', async () => {
    net = ['down'];
    const run = startCheck();
    other.rename('Oat milk');
    await flush(1_000);
    expect(run.outcome).toBe('conflict');
    await sl.settled();
    expect(seen()).toEqual({ checked: false, version: 12, name: 'Oat milk', pending: false });
    expect(held()).toEqual({ checked: false, version: 12, name: 'Oat milk' });
    expect(toasts()).toEqual([CHANGED]);
  });

  it('another shopper renames after the tick landed: kept as saved, with their name', async () => {
    net = ['lose-answer'];
    const run = startCheck();
    other.rename('Oat milk');
    await flush(1_000);
    expect(run.outcome).toBe('ok');
    expect(seen()).toEqual({ checked: true, version: 13, name: 'Oat milk', pending: false });
  });

  it('another shopper unchecks after the tick landed: their uncheck stands, nothing resent', async () => {
    net = ['lose-answer'];
    const run = startCheck();
    other.setChecked(false);
    await flush(10_000);
    expect(run.outcome).toBe('conflict');
    await sl.settled();
    expect(held()).toEqual({ checked: false, version: 13, name: 'Milk' });
    expect(seen()).toEqual({ checked: false, version: 13, name: 'Milk', pending: false });
    expect(patches()).toHaveLength(2);
  });

  it('another shopper deletes the row: 404, the row leaves the screen', async () => {
    net = ['down'];
    const run = startCheck();
    other.remove();
    await flush(1_000);
    expect(run.outcome).toBe('rejected');
    await sl.settled();
    expect(seen()).toBe('gone');
    expect(held()).toBe('gone');
    expect(toasts()).toEqual([GONE]);
  });

  it('another shopper checks it too: the read finds it checked and keeps it', async () => {
    net = ['down'];
    const run = startCheck();
    other.setChecked(true);
    await flush(1_000);
    expect(run.outcome).toBe('ok');
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
  });

  it('the shopper changes their mind before a resend: nothing more is sent, no failure toast', async () => {
    net = ['down', 'down', 'up'];
    const run = startCheck();
    await flush(2_000); // the second try failed at 1 s; the third would go at 4 s
    expect(await sl.setChecked(milk(), false)).toBe('skipped');
    await flush(0);
    expect(run.outcome).toBe('failed');
    await sl.settled();
    await flush(10_000);
    expect(seen()).toEqual({ ...MILK11, pending: false });
    expect(held()).toEqual(MILK11);
    expect(patches()).toHaveLength(2);
    expect(toasts()).toEqual([]);
  });

  it('a quick second tap, before the row says "Not saved yet", never aborts a tick on its way', async () => {
    net = ['slow'];
    const run = startCheck();
    await flush(200);
    expect(await sl.setChecked(milk(), false)).toBe('skipped');
    await flush(800);
    expect(aborted).toBe(0);
    expect(run.outcome).toBe('ok');
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
    expect(held()).toEqual({ checked: true, version: 12, name: 'Milk' });
  });

  it('the shopper changes their mind after the first try landed: the reload shows it checked', async () => {
    net = ['lose-answer', 'stall'];
    const run = startCheck();
    await flush(2_000);
    await sl.setChecked(milk(), false);
    await flush(0);
    expect(run.outcome).toBe('failed');
    await sl.settled();
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false }); // honest, not what they wanted
    expect(await sl.setChecked(milk(), false)).toBe('ok'); // a tap now uses the fresh token
    expect(held()).toEqual({ checked: false, version: 13, name: 'Milk' });
  });

  it('the shopper switches lists while a tick waits: no resend, list 2 loads within ~7 s', async () => {
    net = ['stall'];
    const run = startCheck();
    void sl.selectList(2);
    await flush(7_000);
    expect(run.outcome).toBe('failed');
    await sl.settled();
    expect(seen()).toBe('list 2 on screen');
    expect(patches()).toEqual([[1, 1, true, 11]]);
    expect(server[2][0]).toMatchObject({ name: 'Nails', isChecked: true, version: 22 });
  });

  it('the page closes while a tick waits: a reopened page shows what the server holds', async () => {
    net = ['down', 'up'];
    startCheck();
    await flush(0);
    vi.clearAllTimers(); // the page is gone: its resend never fires
    const reopened = new ShoppingListState(1);
    await reopened.load();
    expect(reopened.list!.items[0]).toMatchObject({ isChecked: false, version: 11 });
    expect(held()).toEqual(MILK11);
  });

  it('a real 409 on the first try: a read-back finds it unchecked, conflict, no resend', async () => {
    other.rename('Oat milk'); // the screen still holds token 11
    expect(await sl.setChecked(milk(), true)).toBe('conflict');
    await sl.settled();
    expect(patches()).toEqual([[1, 1, true, 11]]); // read, then reload: never a resend
    expect(gets()).toBe(2);
    expect(seen()).toEqual({ checked: false, version: 12, name: 'Oat milk', pending: false });
  });

  it('401: the page leaves for sign-in once, with no resend and no failure notice', async () => {
    net = ['401', '401', '401'];
    const run = startCheck();
    await flush(30_000);
    expect(navigations).toBe(1);
    expect(patches()).toHaveLength(1);
    expect(run.outcome).toBeUndefined();
    expect(toasts()).toEqual([]);
    expect(held()).toEqual(MILK11);
  });

  it('a 5xx (the server restarting) is resent like a dropped connection', async () => {
    net = ['502'];
    const run = startCheck();
    await flush(1_000);
    expect(run.outcome).toBe('ok');
    expect(held()).toEqual({ checked: true, version: 12, name: 'Milk' });
  });

  it('the browser replays a dropped PATCH: the 409 on the first try is our own, read back, kept as saved', async () => {
    net = ['replayed'];
    expect(await sl.setChecked(milk(), true)).toBe('ok');
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
    expect(held()).toEqual({ checked: true, version: 12, name: 'Milk' });
    expect(patches()).toHaveLength(1);
    expect(toasts()).toEqual([]);
  });

  it('the shopper takes the tick back during a stalled try: aborted at once, reload shows the server', async () => {
    net = ['stall'];
    const run = startCheck();
    await flush(1_600);
    expect(await sl.setChecked(milk(), false)).toBe('skipped');
    await flush(0);
    expect(run.outcome).toBe('failed'); // at 1.6 s, not after the 6 s limit
    expect(aborted).toBe(1);
    await sl.settled();
    expect(seen()).toEqual({ ...MILK11, pending: false });
    expect(gets()).toBe(1);
    expect(toasts()).toEqual([]);
  });

  it('the shopper takes the tick back after a stalled try the server did get: the reload shows it checked', async () => {
    net = ['late'];
    const run = startCheck();
    await flush(1_600);
    await sl.setChecked(milk(), false);
    await flush(0);
    expect(run.outcome).toBe('failed');
    expect(aborted).toBe(1);
    await flush(30_000); // the server applies what it already received
    expect(held()).toEqual({ checked: true, version: 12, name: 'Milk' });
    await sl.load(); // the next liveness poll
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
  });

  it('a stalled read-back is cancelled at its limit, frees the row, and blames nobody', async () => {
    net = ['lose-answer'];
    getStallOnce = true;
    const run = startCheck();
    await flush(1_000 + 6_000);
    expect(run.outcome).toBe('failed');
    expect(aborted).toBe(1);
    expect(patches()).toHaveLength(2);
    expect(toasts()).toEqual([FAILED]);
    await sl.settled();
    expect(seen()).toEqual({ checked: true, version: 12, name: 'Milk', pending: false });
  });

  it('taking the tick back during the read-back reports nothing', async () => {
    net = ['lose-answer'];
    getStallOnce = true;
    const run = startCheck();
    await flush(2_000);
    await sl.setChecked(milk(), false);
    await flush(0);
    expect(run.outcome).toBe('failed');
    expect(toasts()).toEqual([]);
  });

  it('an edit dialog opened while the tick waited cannot overwrite a change it never showed', async () => {
    net = ['lose-answer'];
    const run = startCheck();
    const dialogRow = milk(); // the dialog opens on this object and shows "Milk"
    other.rename('Oat milk');
    await flush(1_000);
    expect(run.outcome).toBe('ok');
    const save = { name: dialogRow.name, quantity: 3, unit: null, category: 'Other' };
    expect(await sl.editItem(dialogRow, save)).toBe('conflict');
    await sl.settled();
    expect(held()).toEqual({ checked: true, version: 13, name: 'Oat milk' });
    expect(seen()).toEqual({ checked: true, version: 13, name: 'Oat milk', pending: false });
  });

  it('that dialog still saves when the only change was the shopper\'s own tick', async () => {
    net = ['lose-answer'];
    const run = startCheck();
    const dialogRow = milk();
    await flush(1_000);
    expect(run.outcome).toBe('ok');
    expect(await sl.editItem(dialogRow, { name: 'Milk', quantity: 3, unit: null, category: 'Other' })).toBe('ok');
  });
});
