/**
 * What a page says when it could not load or refresh. `fetch` rejects with a TypeError when nothing answered, so with
 * something already on screen that is worth saying; otherwise the page's own sentence.
 */
export function loadProblem(e: unknown, shown: boolean, words: string): string {
  return shown && e instanceof TypeError ? 'No connection. Showing what was last loaded.' : words;
}
