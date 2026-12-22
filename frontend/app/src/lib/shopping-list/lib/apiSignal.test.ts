import { afterEach, describe, expect, it, vi } from 'vitest';
import { getList, patchItem } from './api';

// checkSignal.test.ts fakes ./api, so this pins the other half: the signal reaches fetch, and aborting it ends the
// request instead of abandoning it.
afterEach(() => vi.unstubAllGlobals());

describe('a cancelled shopping-list request', () => {
  it.each([
    ['patchItem', (s: AbortSignal) => patchItem(1, 2, { isChecked: true, version: 3 }, s)],
    ['getList', (s: AbortSignal) => getList(1, s)],
  ])('%s hands its signal to fetch', async (_name, send) => {
    let seen: AbortSignal | null | undefined;
    vi.stubGlobal('fetch', (_url: string, init?: RequestInit) => {
      seen = init?.signal;
      return new Promise((_, reject) => init?.signal?.addEventListener('abort', () => reject(init.signal!.reason)));
    });
    const ctl = new AbortController();
    const answer = send(ctl.signal);
    ctl.abort(new Error('timed out'));
    await expect(answer).rejects.toThrow('timed out');
    expect(seen).toBe(ctl.signal);
  });
});
