/** `text` as an address a recipe may send somebody to, or null: a web page, and nothing that runs or stays in the app. */
export function webAddress(text: string | null | undefined): string | null {
  try {
    const url = new URL(text ?? '');
    return /^https?:$/.test(url.protocol) ? url.href : null;
  } catch {
    return null;
  }
}
