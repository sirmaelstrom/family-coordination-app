import { beforeEach, describe, expect, it, vi } from 'vitest';

// Quest 41337b6f WP-4: the dashboard's load ordering now comes from the Resource. A slow earlier load
// that resolves after a newer one must not overwrite it, and `loading` clears once the current load settles.

vi.mock('./api', () => ({ getDashboard: vi.fn() }));
vi.mock('#lib/chores/lib/api.ts', () => ({ keepChore: vi.fn(), deleteChore: vi.fn() }));
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { DashboardStore } from './dashboardStore.svelte';
import { getDashboard } from './api';
import { ApiError } from '#lib/api/client.ts';
import { deleteChore, keepChore } from '#lib/chores/lib/api.ts';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { DashboardDto, OldChoreDto } from './types';

function dto(tag: string): DashboardDto {
  return { tag } as unknown as DashboardDto;
}

describe('dashboardStore load ordering', () => {
  beforeEach(() => vi.clearAllMocks());

  it('a superseded load neither overwrites the newer data nor surfaces its error', async () => {
    const store = new DashboardStore();
    let resolveOld!: (d: DashboardDto) => void;
    let rejectOld!: (e: unknown) => void;
    vi.mocked(getDashboard)
      .mockReturnValueOnce(
        new Promise<DashboardDto>((res, rej) => {
          resolveOld = res;
          rejectOld = rej;
        }),
      )
      .mockResolvedValueOnce(dto('new'));

    expect(store.loading).toBe(true);
    const older = store.load();
    await store.load();
    expect(store.data).toEqual(dto('new'));
    expect(store.loading).toBe(false);

    rejectOld(new Error('old failure'));
    void resolveOld;
    await older;
    expect(store.data).toEqual(dto('new'));
    expect(store.error).toBeNull();
    expect(getDashboard).toHaveBeenCalledTimes(2);
  });

  it('a current failure keeps the last good data and surfaces the error', async () => {
    const store = new DashboardStore();
    vi.mocked(getDashboard).mockResolvedValueOnce(dto('good')).mockRejectedValueOnce(new Error('down'));
    await store.load();
    await store.load();
    expect(store.data).toEqual(dto('good'));
    expect(store.error).toBe('down');
    expect(store.loading).toBe(false);
  });
});

describe('the answer about an old chore', () => {
  beforeEach(() => vi.clearAllMocks());

  const gate: OldChoreDto = { id: 41, name: 'Fix the gate', icon: '', dueOn: '2026-03-17', addedOn: '2026-03-01', version: 9 };
  const shelf: OldChoreDto = { ...gate, id: 58, name: 'Paint the shelf' };
  const asking = (...oldChores: OldChoreDto[]) => ({ oldChores }) as unknown as DashboardDto;

  it.each([
    ['keep', keepChore, (s: DashboardStore) => s.keepOldChore(gate)],
    ['delete', deleteChore, (s: DashboardStore) => s.deleteOldChore(gate)],
  ] as const)('%s sends that chore with the version it was shown at, then reads Home again', async (_, call, answer) => {
    const store = new DashboardStore();
    vi.mocked(getDashboard).mockResolvedValueOnce(asking(gate, shelf)).mockResolvedValue(asking(shelf));
    await store.load();

    const saved = answer(store);
    expect(store.data?.oldChores).toEqual([shelf]);
    expect(await saved).toBe(true);

    expect(call).toHaveBeenCalledExactlyOnceWith(41, 9);
    expect(getDashboard).toHaveBeenCalledTimes(2);
  });

  it.each([
    [new ApiError(409, 'changed'), 'info'],
    [new ApiError(404, 'gone'), 'info'],
    [new TypeError('offline'), 'error'],
  ])('asks again when the answer was not saved (%s)', async (failure, kind) => {
    const store = new DashboardStore();
    vi.mocked(getDashboard).mockResolvedValueOnce(asking(gate, shelf)).mockRejectedValue(new Error('down'));
    vi.mocked(deleteChore).mockRejectedValueOnce(failure);
    await store.load();

    expect(await store.deleteOldChore(gate)).toBe(false);

    expect(store.data?.oldChores).toEqual([gate, shelf]);
    expect(showToast).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ kind }));
  });

  it('a second tap while the first is on its way sends nothing', async () => {
    const store = new DashboardStore();
    vi.mocked(getDashboard).mockResolvedValue(asking(gate));
    await store.load();
    let finish!: () => void;
    vi.mocked(deleteChore).mockReturnValueOnce(new Promise<void>((done) => (finish = done)));

    const first = store.deleteOldChore(gate);
    expect(await store.keepOldChore(gate)).toBe(false);
    finish();
    await first;

    expect(keepChore).not.toHaveBeenCalled();
  });
});
