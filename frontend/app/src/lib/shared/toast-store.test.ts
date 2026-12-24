import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import toastsSource from './Toasts.svelte?raw';
import { dismissToast, isNews, sheetOpened, showToast, shownToasts, sorter, toasts, toastsIn } from './toast-store.svelte';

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

describe('where a message is shown, so a screen reader says it once', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => {
    for (const t of toasts()) dismissToast(t.id);
    vi.useRealTimers();
  });
  const PAGE = null;
  const said = (place: symbol | null) => toastsIn(place).map((t) => t.message);

  it('is in one place only: the page, or the sheet in front of it', () => {
    const [sheet, picker] = [Symbol(), Symbol()];
    showToast({ message: 'Added milk', kind: 'success' });
    expect([PAGE, sheet, picker].map(said)).toEqual([['Added milk'], [], []]);
    const closeSheet = sheetOpened(sheet);
    expect([PAGE, sheet, picker].map(said)).toEqual([[], ['Added milk'], []]);
    const closePicker = sheetOpened(picker);
    expect([PAGE, sheet, picker].map(said)).toEqual([[], [], ['Added milk']]);
    closePicker();
    expect([PAGE, sheet, picker].map(said)).toEqual([[], ['Added milk'], []]);
    closeSheet();
    expect([PAGE, sheet, picker].map(said)).toEqual([['Added milk'], [], []]);
  });

  it('is no news to the page when the sheet it was read in closes', () => {
    showToast({ message: 'Added milk', kind: 'success', durationMs: 3500 });
    vi.advanceTimersByTime(300);
    expect(shownToasts().some(isNews)).toBe(true);
    vi.advanceTimersByTime(1200);
    expect(shownToasts().some(isNews)).toBe(false);
    showToast({ message: 'Added eggs', kind: 'success' });
    expect(shownToasts().some(isNews)).toBe(true);
  });

  it('is news to the page when a sheet closes as it says it', () => {
    const close = sheetOpened(Symbol());
    showToast({ message: 'Saved', kind: 'success' });
    close();
    expect(said(PAGE)).toEqual(['Saved']);
    expect(toastsIn(PAGE).some(isNews)).toBe(true);
  });

  it('is read out when it arrives beside one already read in a sheet, which stays silent', () => {
    const page = sorter();
    const sorted = () => {
      const { spoken, silent } = page(toastsIn(PAGE));
      return [spoken, silent].map((part) => part.map((t) => t.message));
    };
    const close = sheetOpened(Symbol());
    showToast({ message: 'Could not save A', kind: 'error', durationMs: 9000 });
    expect(sorted()).toEqual([[], []]);
    vi.advanceTimersByTime(1500);
    close();
    expect(sorted()).toEqual([[], ['Could not save A']]);
    showToast({ message: 'Added eggs', kind: 'success', durationMs: 5000 });
    expect(sorted()).toEqual([['Added eggs'], ['Could not save A']]);
    vi.advanceTimersByTime(1500);
    expect(sorted()).toEqual([['Added eggs'], ['Could not save A']]);
  });

  it('arrives in a part of the page whose settings never change', () => {
    expect(toastsSource.match(/(role|aria-(live|atomic))=\S+?(?=[\s>])/g)).toEqual(['role="status"', 'aria-live="polite"', 'aria-atomic="false"']);
    expect(toastsSource).toMatch(/role="status" aria-live="polite" aria-atomic="false">\{#each shown\.spoken as t/);
  });

  it('is silent when it comes back from a sheet that opened over it', () => {
    const page = sorter();
    showToast({ message: 'Added milk', kind: 'success', durationMs: 5000 });
    expect(page(toastsIn(PAGE)).spoken).toHaveLength(1);
    const close = sheetOpened(Symbol());
    expect(page(toastsIn(PAGE))).toEqual({ spoken: [], silent: [] });
    vi.advanceTimersByTime(1500);
    close();
    expect(page(toastsIn(PAGE)).silent).toHaveLength(1);
  });

  it('is news from the moment a waiting failure gets its turn', () => {
    showToast({ message: 'Could not save A', kind: 'error', durationMs: 3500 });
    showToast({ message: 'Could not save B', kind: 'error', durationMs: 3500 });
    vi.advanceTimersByTime(3500);
    expect(toastsIn(PAGE).map((t) => [t.message, isNews(t)])).toEqual([['Could not save B', true]]);
  });
});
