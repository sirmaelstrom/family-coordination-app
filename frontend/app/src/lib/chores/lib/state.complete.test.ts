import { beforeEach, describe, expect, it, vi } from 'vitest';

// A finished one-off is off the server's board. Its card must not wait for the next poll with a live
// Done button: a second tap logged the chore, and its points, again.

vi.mock('./api', async (importOriginal) => ({
  ...(await importOriginal<object>()),
  getBoard: vi.fn(),
  completeChore: vi.fn(),
  updateChore: vi.fn(),
}));
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { boardStore } from './state.svelte';
import { ApiError, completeChore, updateChore, type UpdateChoreRequest } from './api';
import type { ChoreDto, RecurrenceMode } from './types';

const chore = (recurrenceMode: RecurrenceMode, version = 7): ChoreDto =>
  ({
    id: 1,
    name: 'Return library books',
    recurrenceMode,
    version,
    requiredCount: 1,
    roster: [],
    subtasks: [],
    lastCompletedAt: null,
  }) as unknown as ChoreDto;

function board(c: ChoreDto): void {
  boardStore.setBoard({
    chores: [c],
    rooms: [],
    members: [],
    needsAttentionChoreIds: [],
    userDefaultView: null,
    callerCapacityTier: null,
    assignableUserIds: [],
  });
}

describe('editing a one-off', () => {
  const body = { name: 'Return library books', recurrenceMode: 'OneOff', effortTier: 'Standard', requiredCount: 1 } as unknown as UpdateChoreRequest;

  it('takes it off the board when the edit finished it', async () => {
    board({ ...chore('OneOff'), requiredCount: 2 });
    vi.mocked(updateChore).mockResolvedValue({ ...chore('OneOff', 8), lastCompletedAt: '2026-06-02T17:00:00Z' });

    await boardStore.edit(1, body);

    expect(boardStore.board?.chores).toEqual([]);
  });

  it('keeps one that was last done when it still repeated', async () => {
    board({ ...chore('Flexible'), lastCompletedAt: '2026-06-02T17:00:00Z' });
    vi.mocked(updateChore).mockResolvedValue({ ...chore('OneOff', 8), lastCompletedAt: '2026-06-02T17:00:00Z' });

    await boardStore.edit(1, body);

    expect(boardStore.board?.chores).toHaveLength(1);
  });
});

describe('completing a chore', () => {
  beforeEach(async () => {
    await boardStore.settled();
    vi.resetAllMocks();
  });

  it('takes a finished one-off off the board, so a second tap sends nothing', async () => {
    board(chore('OneOff'));
    vi.mocked(completeChore).mockResolvedValue(chore('OneOff', 8));

    await boardStore.complete(1);
    await boardStore.complete(1);

    expect(boardStore.board?.chores).toEqual([]);
    expect(completeChore).toHaveBeenCalledTimes(1);
  });

  it('keeps a recurring chore on the board', async () => {
    board(chore('Flexible'));
    vi.mocked(completeChore).mockResolvedValue(chore('Flexible', 8));

    await boardStore.complete(1);

    expect(boardStore.board?.chores.map((c) => c.version)).toEqual([8]);
  });

  it('keeps a one-off whose Done did not go through', async () => {
    board(chore('OneOff'));
    vi.mocked(completeChore).mockRejectedValue(new ApiError(503, 'unavailable'));

    await boardStore.complete(1);

    expect(boardStore.board?.chores).toHaveLength(1);
  });
});
