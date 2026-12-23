import { describe, expect, it, vi } from 'vitest';
import { oneTap, SAME_TAP_MS } from './oneTap.ts';

const made = (timeStamp: number) => ({ isTrusted: false, timeStamp }); // svelte-dnd-action's click on touchend
const real = (timeStamp: number) => ({ isTrusted: true, timeStamp }); // the browser's own

describe('oneTap', () => {
  it('a touch that arrives as two clicks acts once', () => {
    const act = vi.fn();
    const tap = oneTap(act);
    tap(made(1000));
    tap(real(1026));
    expect(act).toHaveBeenCalledTimes(1);
  });

  it('two quick touches act twice', () => {
    const act = vi.fn();
    const tap = oneTap(act);
    for (const e of [made(1000), real(1026), made(1150), real(1176)]) tap(e);
    expect(act).toHaveBeenCalledTimes(2);
  });

  it('mouse and keyboard clicks all act, however quick', () => {
    const act = vi.fn();
    const tap = oneTap(act);
    for (const e of [real(1000), real(1080), real(1160)]) tap(e);
    expect(act).toHaveBeenCalledTimes(3);
  });

  it('a touch whose browser click never comes still acts, and does not swallow a later mouse click', () => {
    const act = vi.fn();
    const tap = oneTap(act);
    tap(made(1000));
    tap(real(1000 + SAME_TAP_MS));
    expect(act).toHaveBeenCalledTimes(2);
  });
});
