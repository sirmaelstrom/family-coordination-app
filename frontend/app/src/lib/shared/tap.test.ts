import { describe, expect, it } from 'vitest';
import { dropSecondTap } from './tap';

let clock = 0;
/** Whether a click at this spot, `after` ms since the last one, reaches the button. */
function counts(after: number, x: number, y: number, detail = 1): boolean {
  clock += after;
  const e = Object.assign(new Event('click', { bubbles: true }), { clientX: x, clientY: y, detail });
  Object.defineProperty(e, 'timeStamp', { value: clock });
  dropSecondTap(e as unknown as MouseEvent);
  return !e.cancelBubble;
}
const LONG = 10_000;

describe('dropSecondTap', () => {
  it.each([120, 300, 600])('drops the second tap of a double tap %i ms apart', (gap) => {
    expect([counts(LONG, 60, 400), counts(gap, 64, 396)]).toEqual([true, false]);
  });

  it('lets a quick tap on another card through', () => {
    expect([counts(LONG, 60, 400), counts(120, 60, 560)]).toEqual([true, true]);
  });

  it('lets the next chore be taken from the same spot after a moment', () => {
    expect([counts(LONG, 60, 400), counts(750, 60, 400)]).toEqual([true, true]);
  });

  it('measures from the tap that counted, so steady tapping is never locked out', () => {
    expect([counts(LONG, 60, 400), counts(400, 60, 400), counts(400, 60, 400)]).toEqual([true, false, true]);
  });

  it('never drops a keyboard click', () => {
    expect([counts(LONG, 0, 0, 0), counts(50, 0, 0, 0)]).toEqual([true, true]);
  });
});
