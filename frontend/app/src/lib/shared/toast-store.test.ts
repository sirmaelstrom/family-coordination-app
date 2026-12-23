import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { dismissToast, showToast, shownToasts, toasts } from './toast-store.svelte';

const seen = () => shownToasts().map((t) => t.message);

describe('messages on screen', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => {
    for (const t of toasts()) dismissToast(t.id);
    vi.useRealTimers();
  });

  it('shows the latest only', () => {
    showToast({ message: 'Added milk', kind: 'success' });
    showToast({ message: 'Added eggs', kind: 'success' });
    expect(seen()).toEqual(['Added eggs']);
  });

  it('keeps a failure in sight for its whole time when better news follows', () => {
    showToast({ message: 'Could not save A', kind: 'error', durationMs: 3500 });
    vi.advanceTimersByTime(1000);
    showToast({ message: 'Saved B', kind: 'success', durationMs: 1000 });
    expect(seen()).toEqual(['Could not save A', 'Saved B']);
    vi.advanceTimersByTime(2400);
    expect(seen()).toEqual(['Could not save A']);
    vi.advanceTimersByTime(200);
    expect(seen()).toEqual([]);
  });

  it('gives a second failure its own time, after the first', () => {
    showToast({ message: 'Could not save A', kind: 'error', durationMs: 3500 });
    showToast({ message: 'Could not save B', kind: 'error', durationMs: 3500 });
    expect(seen()).toEqual(['Could not save A']);
    vi.advanceTimersByTime(3500);
    expect(seen()).toEqual(['Could not save B']);
    vi.advanceTimersByTime(3400);
    expect(seen()).toEqual(['Could not save B']);
    vi.advanceTimersByTime(200);
    expect(seen()).toEqual([]);
  });

  it('says the same failure once, however often it happens', () => {
    for (let i = 0; i < 5; i++) showToast({ message: 'No connection', kind: 'error', durationMs: 3500 });
    expect(toasts()).toHaveLength(1);
    vi.advanceTimersByTime(3000);
    showToast({ message: 'No connection', kind: 'error', durationMs: 3500 });
    vi.advanceTimersByTime(3000);
    expect(seen()).toEqual(['No connection']);
  });
});
