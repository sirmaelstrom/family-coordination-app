// What Clear Checked says, by how many checked rows it covers.

const items = (n: number) => (n === 1 ? 'item' : 'items');

/** The confirmation's question. `count` is the checked rows on screen when it opened. */
export function clearCheckedPrompt(count: number): string {
  if (count === 0) return 'Nothing is checked right now, so nothing will be removed.';
  return `Remove the ${count} ${items(count)} checked now? Items checked or changed after this opened are kept.`;
}

/** The notice after the server answered with how many rows it removed. */
export function clearedNotice(removed: number): string {
  return `Cleared ${removed} checked ${items(removed)}`;
}
