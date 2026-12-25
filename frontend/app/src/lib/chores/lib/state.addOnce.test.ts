import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('./api', async (importOriginal) => ({
  ...(await importOriginal<object>()),
  getBoard: vi.fn(),
  createChore: vi.fn(),
}));
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { boardStore } from './state.svelte';
import { ApiError, createChore, getBoard, type CreateChoreRequest } from './api';
import { nextAttemptFor, openAddAttempt } from '#lib/data/addRequest.ts';
import type { ChoreBoardDto, ChoreDto } from './types';

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (err: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

const sweep: CreateChoreRequest = {
  name: 'Sweep porch',
  description: null,
  roomIds: [],
  recurrenceMode: 'OneOff',
  intervalDays: null,
  anchorDate: null,
  daysOfWeek: null,
  dayOfMonth: null,
  effortTier: 'Quick',
  ownerUserId: null,
  assigneeUserId: null,
  photoPath: null,
};

const savedChore = { id: 42, name: 'Sweep porch' } as ChoreDto;
const emptyBoard = {
  chores: [],
  rooms: [],
  members: [],
  assignableUserIds: [],
  userDefaultView: null,
} as unknown as ChoreBoardDto;

describe('chores boardStore.create add-once', () => {
  beforeEach(() => {
    vi.resetAllMocks();
    boardStore.unsettledCreate = null;
  });

  it('lost-answer retry sends the same requestId and clears unsettledCreate on success', async () => {
    let n = 0;
    const ids = () => `req-chore-${++n}`;
    let attempt = nextAttemptFor(openAddAttempt(ids), sweep, ids);
    vi.mocked(getBoard).mockRejectedValue(new TypeError('Failed to fetch'));
    vi.mocked(createChore).mockRejectedValueOnce(new TypeError('Failed to fetch'));

    await expect(boardStore.create(sweep, attempt)).rejects.toThrow('Failed to fetch');
    expect(boardStore.unsettledCreate?.requestId).toBe('req-chore-1');

    attempt = nextAttemptFor(attempt, { ...sweep }, ids);
    vi.mocked(createChore).mockResolvedValueOnce(savedChore);
    const created = await boardStore.create(sweep, attempt);
    expect(created.id).toBe(42);
    expect(boardStore.unsettledCreate).toBeNull();
    const calls = vi.mocked(createChore).mock.calls;
    expect(calls[0][0].requestId).toBe('req-chore-1');
    expect(calls[1][0].requestId).toBe('req-chore-1');
  });

  it('counterexample a: editing any field after failure sends a new requestId', async () => {
    let n = 0;
    const ids = () => `req-chore-edit-${++n}`;
    let attempt = nextAttemptFor(openAddAttempt(ids), sweep, ids);
    vi.mocked(getBoard).mockRejectedValue(new TypeError('Failed to fetch'));
    vi.mocked(createChore).mockRejectedValueOnce(new TypeError('Failed to fetch'));

    await expect(boardStore.create(sweep, attempt)).rejects.toThrow('Failed to fetch');

    const edited = { ...sweep, effortTier: 'BigJob' as const };
    attempt = nextAttemptFor(attempt, edited, ids);
    vi.mocked(createChore).mockResolvedValueOnce({ ...savedChore, effortTier: 'BigJob' } as ChoreDto);
    await boardStore.create(edited, attempt);

    const calls = vi.mocked(createChore).mock.calls;
    expect(calls[0][0].requestId).toBe('req-chore-edit-1');
    expect(calls[1][0].requestId).toBe('req-chore-edit-2');
    expect(calls[1][0].effortTier).toBe('BigJob');
  });

  it('counterexample b: after a board refresh lands or save succeeds, reopening gets a fresh requestId', async () => {
    const refresh = deferred<ChoreBoardDto>();
    vi.mocked(getBoard).mockReturnValueOnce(refresh.promise);
    vi.mocked(createChore).mockRejectedValueOnce(new TypeError('Failed to fetch'));

    const attempt = nextAttemptFor(openAddAttempt(() => 'req-pending-1'), sweep, () => 'req-pending-1');
    await expect(boardStore.create(sweep, attempt)).rejects.toThrow('Failed to fetch');
    expect(boardStore.reopenCreateAttempt(() => 'req-fresh-1').requestId).toBe('req-pending-1');

    refresh.resolve(emptyBoard);
    await new Promise((r) => setTimeout(r, 0));
    expect(boardStore.reopenCreateAttempt(() => 'req-fresh-2').requestId).toBe('req-fresh-2');
  });

  it('counterexample c: 409 conflict on retry clears unsettledCreate and rethrows server message', async () => {
    const said = 'That chore was already added, and has since been deleted. It was not added again.';
    vi.mocked(getBoard).mockRejectedValue(new TypeError('Failed to fetch'));
    vi.mocked(createChore).mockRejectedValueOnce(new ApiError(409, said));
    const attempt = nextAttemptFor(openAddAttempt(() => 'req-del-1'), sweep, () => 'req-del-1');
    await expect(boardStore.create(sweep, attempt)).rejects.toMatchObject({ status: 409, message: said });
    expect(boardStore.unsettledCreate).toBeNull();
  });

  it('counterexample e: calling create without an attempt sends no requestId', async () => {
    vi.mocked(getBoard).mockResolvedValue(emptyBoard);
    vi.mocked(createChore).mockResolvedValueOnce(savedChore);
    await boardStore.create(sweep);
    expect(vi.mocked(createChore).mock.calls[0][0]).toEqual(sweep);
  });
});
