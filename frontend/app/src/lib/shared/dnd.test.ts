import { describe, expect, it } from 'vitest';
import { dropReplayedClick } from './dnd';

const sources = import.meta.glob<string>('../**/*.svelte', { query: '?raw', import: 'default', eager: true });

describe('dropReplayedClick', () => {
  it("stops the drag library's replayed click and lets the browser's through", () => {
    const replayed = new Event('click', { bubbles: true });
    const real = Object.assign(new Event('click', { bubbles: true }), { button: 0 });

    dropReplayedClick(replayed);
    dropReplayedClick(real);

    expect([replayed.cancelBubble, real.cancelBubble]).toEqual([true, false]);
  });

  it('is on every list that delays touch dragging', () => {
    const missing = Object.entries(sources)
      .filter(([, src]) => /delayTouchStart: \d/.test(src) && !src.includes('onclickcapture={dropReplayedClick}'))
      .map(([path]) => path.replace('../', ''));

    expect(missing).toEqual([]);
  });
});
