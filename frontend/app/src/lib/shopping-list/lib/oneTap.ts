/**
 * One touch on a draggable row reaches a button as two clicks: svelte-dnd-action dispatches its own on touchend, and
 * with `delayTouchStart` the browser's follows a moment later. Harmless while the second lands on a busy row, but on a
 * row marked "Not saved yet" the first takes the tick back and the second would put it on again. So the browser's
 * click is dropped when the library's came just before it. Each real tap brings its own pair, so none is lost; a mouse,
 * a key press or a screen reader sends only the browser's.
 */
export const SAME_TAP_MS = 500;

export function oneTap(act: () => void): (e: Pick<Event, 'isTrusted' | 'timeStamp'>) => void {
  let madeAt = -Infinity;
  return (e) => {
    if (!e.isTrusted) {
      madeAt = e.timeStamp;
    } else if (e.timeStamp - madeAt < SAME_TAP_MS) {
      madeAt = -Infinity;
      return;
    }
    act();
  };
}
