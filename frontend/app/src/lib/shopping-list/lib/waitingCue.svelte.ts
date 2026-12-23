import { SvelteMap } from 'svelte/reactivity';

/** A write still unanswered after this long shows "Not saved yet". Fast answers (well under 1 s) never do. */
export const WAIT_CUE_MS = 1500;
/** Rows that cross the line close together are announced once, after this quiet spell. */
export const ANNOUNCE_SETTLE_MS = 1000;

/** Rows showing the cue, by item id, with the name to announce. */
export const waitingRows = new SvelteMap<number, string>();

/**
 * What the one polite status region says. It speaks only when a row it has not mentioned starts waiting, so rows
 * that save, or a second look at the same rows, never repeat it. Empty when none wait. `said`: the rows it covered.
 */
export function nextAnnouncement(
  said: ReadonlySet<number>,
  rows: ReadonlyMap<number, string>,
): { text: string | null; said: ReadonlySet<number> } {
  const now = new Set(rows.keys());
  if (now.size === 0) return { text: '', said: now };
  if ([...now].every((id) => said.has(id))) return { text: null, said: now };
  const [first] = rows.values();
  return { text: now.size === 1 ? `${first} is not saved yet` : `${now.size} items are not saved yet`, said: now };
}
