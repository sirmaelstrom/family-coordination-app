/**
 * Put on every svelte-dnd-action list that sets `delayTouchStart`: `onclickcapture={dropReplayedClick}`.
 * With that option the library replays a tap as its own bare `Event('click')`, and the browser's real
 * click still follows, so one tap ran each button in the list twice. The real one is a MouseEvent.
 */
export function dropReplayedClick(e: Event): void {
  if (!('button' in e)) e.stopPropagation();
}
