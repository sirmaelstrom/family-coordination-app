import { describe, expect, it } from 'vitest';
import { nextAnnouncement } from './waitingCue.svelte.ts';

const MILK = [1, 'Milk'] as const;
const EGGS = [2, 'Eggs'] as const;
const RICE = [3, 'Rice'] as const;
const say = (said: number[], ...rows: (readonly [number, string])[]) => nextAnnouncement(new Set(said), new Map(rows));

describe('nextAnnouncement', () => {
  it('names a single waiting row without saying why', () => {
    expect(say([], MILK)).toEqual({ text: 'Milk is not saved yet', said: new Set([1]) });
  });
  it('counts rows that wait together', () => {
    expect(say([], MILK, EGGS, RICE)).toEqual({ text: '3 items are not saved yet', said: new Set([1, 2, 3]) });
  });
  it('stays quiet when a waiting row saves', () => {
    expect(say([1, 2, 3], MILK, EGGS)).toEqual({ text: null, said: new Set([1, 2]) });
  });
  it('stays quiet when the same rows are seen again', () => {
    expect(say([1, 2], MILK, EGGS).text).toBeNull();
  });
  it('speaks again when another row starts waiting', () => {
    expect(say([1], MILK, EGGS).text).toBe('2 items are not saved yet');
  });
  it('speaks again when one row saves as another starts waiting', () => {
    expect(say([1], EGGS)).toEqual({ text: 'Eggs is not saved yet', said: new Set([2]) });
  });
  it('clears silently when nothing waits', () => {
    expect(say([1, 2])).toEqual({ text: '', said: new Set() });
  });
});
