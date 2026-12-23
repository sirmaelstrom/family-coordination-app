const SAME_SPOT_PX = 24;
const SAME_TAP_MS = 700;
let counted: { x: number; y: number; at: number } | null = null;

/**
 * Put on the action row of cards that leave or change when tapped: `onclickcapture={dropSecondTap}`.
 * After the first tap of a double tap, another card or button is under the finger, so the second one acts on
 * something the person never aimed at. A second click in the same spot, within the time a double tap takes, is
 * dropped. A tap anywhere else counts at once, so taking two chores in a row never waits. Keyboard clicks
 * (`detail` 0) have no spot and always count.
 */
export function dropSecondTap(e: MouseEvent): void {
  if (e.detail === 0) return;
  const { clientX: x, clientY: y, timeStamp: at } = e;
  if (counted && at - counted.at < SAME_TAP_MS && Math.hypot(x - counted.x, y - counted.y) < SAME_SPOT_PX) {
    e.stopPropagation();
    return;
  }
  counted = { x, y, at };
}
