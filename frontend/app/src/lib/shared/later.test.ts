import { describe, expect, it, vi } from 'vitest';
import { Later } from './later.svelte.ts';

describe('a view that comes later', () => {
  it('is downloaded once, however often it is asked for', async () => {
    const get = vi.fn(async () => ({ default: 'the view' }));
    const later = new Later(get);
    await Promise.all([later.load(), later.load()]);
    await later.load();
    expect(get).toHaveBeenCalledTimes(1);
    expect(later.view).toBe('the view');
  });

  it('says when it did not come, and can be asked for again', async () => {
    const get = vi.fn(async () => ({ default: 'the view' })).mockRejectedValueOnce(new Error('offline'));
    const later = new Later(get);
    await later.load();
    expect([later.view, later.failed]).toEqual([null, true]);
    await later.load();
    expect([later.view, later.failed]).toEqual(['the view', false]);
  });
});
