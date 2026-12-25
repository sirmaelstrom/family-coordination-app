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

  // Changed on purpose: a board load that shows the lost chore no longer ends its id while the sheet still holds the
  // text that was sent. Closing with Back or Esc keeps that text, and tapping Add on it is the same submission.
  it('counterexample b: after the board shows the lost chore, a sheet reopened with its kept text keeps the requestId', async () => {
    const refresh = deferred<ChoreBoardDto>();
    vi.mocked(getBoard).mockReturnValueOnce(refresh.promise);
    vi.mocked(createChore).mockRejectedValueOnce(new TypeError('Failed to fetch'));

    const attempt = nextAttemptFor(openAddAttempt(() => 'req-kept-1'), sweep, () => 'req-kept-1');
    await expect(boardStore.create(sweep, attempt)).rejects.toThrow('Failed to fetch');
    refresh.resolve({ ...emptyBoard, chores: [savedChore] });
    await new Promise((r) => setTimeout(r, 0));
    expect(boardStore.unsettledCreate).toBeNull(); // the board load that started after the failure has landed

    const reopened = boardStore.openCreateAttempt(attempt, () => 'req-fresh-1');
    vi.mocked(createChore).mockResolvedValueOnce(savedChore);
    await boardStore.create(sweep, nextAttemptFor(reopened, { ...sweep }, () => 'req-fresh-2'));
    expect(vi.mocked(createChore).mock.calls[1][0].requestId).toBe('req-kept-1');
  });

  it('counterexample b2: a sheet reopened with its kept text but edited before Add sends a new requestId', async () => {
    vi.mocked(getBoard).mockResolvedValue({ ...emptyBoard, chores: [savedChore] });
    vi.mocked(createChore).mockRejectedValueOnce(new TypeError('Failed to fetch'));
    const attempt = nextAttemptFor(openAddAttempt(() => 'req-edit-1'), sweep, () => 'req-edit-1');
    await expect(boardStore.create(sweep, attempt)).rejects.toThrow('Failed to fetch');
    await new Promise((r) => setTimeout(r, 0));

    const reopened = boardStore.openCreateAttempt(attempt, () => 'unused');
    const edited = { ...sweep, name: 'Sweep porch and steps' };
    vi.mocked(createChore).mockResolvedValueOnce({ ...savedChore, id: 43, name: edited.name } as ChoreDto);
    await boardStore.create(edited, nextAttemptFor(reopened, edited, () => 'req-edit-2'));
    expect(vi.mocked(createChore).mock.calls[1][0]).toMatchObject({ name: 'Sweep porch and steps', requestId: 'req-edit-2' });
  });

  it('counterexample b3: a clean sheet after the board has shown the lost chore starts a new requestId', async () => {
    const refresh = deferred<ChoreBoardDto>();
    vi.mocked(getBoard).mockReturnValueOnce(refresh.promise);
    vi.mocked(createChore).mockRejectedValueOnce(new TypeError('Failed to fetch'));

    const attempt = nextAttemptFor(openAddAttempt(() => 'req-pending-1'), sweep, () => 'req-pending-1');
    await expect(boardStore.create(sweep, attempt)).rejects.toThrow('Failed to fetch');
    // Before that load lands the person cannot see whether it was saved: typing it again is a retry.
    expect(boardStore.openCreateAttempt(null, () => 'req-fresh-1').requestId).toBe('req-pending-1');

    refresh.resolve(emptyBoard);
    await new Promise((r) => setTimeout(r, 0));
    // A second identical chore typed from a clean sheet is a new chore.
    expect(boardStore.openCreateAttempt(null, () => 'req-fresh-2').requestId).toBe('req-fresh-2');
  });

  it('a clean sheet after a saved chore starts a new requestId', async () => {
    vi.mocked(getBoard).mockResolvedValue(emptyBoard);
    vi.mocked(createChore).mockResolvedValueOnce(savedChore);
    await boardStore.create(sweep, nextAttemptFor(openAddAttempt(() => 'req-ok-1'), sweep, () => 'req-ok-1'));
    expect(boardStore.openCreateAttempt(null, () => 'req-ok-2').requestId).toBe('req-ok-2');
  });

  it('counterexample c: 409 conflict on retry clears unsettledCreate and rethrows server message', async () => {
    const said = 'That chore was already added, and has since been deleted. It was not added again.';
    vi.mocked(getBoard).mockRejectedValue(new TypeError('Failed to fetch'));
    vi.mocked(createChore).mockRejectedValueOnce(new ApiError(409, said));
    const attempt = nextAttemptFor(openAddAttempt(() => 'req-del-1'), sweep, () => 'req-del-1');
    await expect(boardStore.create(sweep, attempt)).rejects.toMatchObject({ status: 409, message: said });
    expect(boardStore.unsettledCreate).toBeNull();
  });

  it('a refused edit after a lost answer keeps the lost chore unsettled, so retyping it is a retry', async () => {
    vi.mocked(getBoard).mockRejectedValue(new TypeError('Failed to fetch'));
    const lost = nextAttemptFor(openAddAttempt(() => 'req-lost-a'), sweep, () => 'req-lost-a');
    vi.mocked(createChore).mockRejectedValueOnce(new TypeError('Failed to fetch'));
    await expect(boardStore.create(sweep, lost)).rejects.toThrow('Failed to fetch');

    const edited = { ...sweep, name: 'Sweep porch and steps' };
    const refused = nextAttemptFor(lost, edited, () => 'req-edit-b');
    vi.mocked(createChore).mockRejectedValueOnce(new ApiError(400, 'Name is too long.'));
    await expect(boardStore.create(edited, refused)).rejects.toMatchObject({ status: 400 });

    expect(boardStore.unsettledCreate?.requestId).toBe('req-lost-a');
    const reopened = boardStore.openCreateAttempt(null, () => 'req-fresh');
    expect(nextAttemptFor(reopened, sweep, () => 'req-fresh').requestId).toBe('req-lost-a');
  });

  it('counterexample e: calling create without an attempt sends no requestId', async () => {
    vi.mocked(getBoard).mockResolvedValue(emptyBoard);
    vi.mocked(createChore).mockResolvedValueOnce(savedChore);
    await boardStore.create(sweep);
    expect(vi.mocked(createChore).mock.calls[0][0]).toEqual(sweep);
  });
});
