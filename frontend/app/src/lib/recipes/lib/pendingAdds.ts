import { newRequestId } from '#lib/data/addRequest.ts';

/**
 * A new recipe's saves still unanswered, kept in this browser so they outlive the page and the connection. Each is
 * written before its request leaves and removed once the server answers it: saved, or refused with a 409. Saving the
 * same recipe again, after a reload, a Cancel or in another tab, finds it and sends the same request id, and the
 * server answers with the recipe it already has. Kept per member, so another person signed in on this device never
 * sends one, and for 24 hours: by then the person has seen whether it landed, and the same recipe is a new one.
 * Storage that is full, blocked or holds something else never stops a save: this page keeps the id then.
 */
interface PendingAdd {
  requestId: string;
  sent: string;
  /** When it was first sent (ms since the epoch). */
  at: number;
}

const PREFIX = 'fca:recipe-adds:';
const KEEP = 10;
const KEEP_MS = 24 * 60 * 60 * 1000;

export class PendingAdds {
  /** What storage would not take, kept for this page only. */
  #page = new Map<number, PendingAdd[]>();
  #storage: () => Storage | undefined;
  #now: () => number;

  constructor(storage: () => Storage | undefined = () => globalThis.localStorage, now: () => number = Date.now) {
    this.#storage = storage;
    this.#now = now;
  }

  /** The request id for this body: the one an unanswered save of the same body went with, else a new one, kept. */
  idFor(userId: number, body: unknown, newId: () => string = newRequestId): string {
    const sent = JSON.stringify(body);
    const pending = this.#read(userId);
    const earlier = pending.find((p) => p.sent === sent);
    if (earlier) return earlier.requestId;
    const add = { requestId: newId(), sent, at: this.#now() };
    this.#write(userId, [...pending, add].slice(-KEEP));
    return add.requestId;
  }

  /** The server answered this request: the next save of the same body is a new one. */
  answered(userId: number, requestId: string): void {
    this.#remove(userId, (p) => p.requestId === requestId);
  }

  /** The person discarded the recipe with this body. */
  forget(userId: number, body: unknown): void {
    const sent = JSON.stringify(body);
    this.#remove(userId, (p) => p.sent === sent);
  }

  #remove(userId: number, gone: (p: PendingAdd) => boolean): void {
    const pending = this.#read(userId);
    if (pending.some(gone)) this.#write(userId, pending.filter((p) => !gone(p)), true);
  }

  /** What storage holds, and what this page kept when storage would not take it; neither older than 24 hours. */
  #read(userId: number): PendingAdd[] {
    let kept: PendingAdd[] = [];
    try {
      kept = parse(this.#storage()?.getItem(PREFIX + userId) ?? null);
    } catch {
      // Blocked: this page's own list stands alone.
    }
    const page = (this.#page.get(userId) ?? []).filter((p) => !kept.some((k) => k.requestId === p.requestId));
    const now = this.#now();
    return [...kept, ...page].filter((p) => now - p.at < KEEP_MS && p.at <= now);
  }

  #write(userId: number, pending: PendingAdd[], removing = false): void {
    try {
      const storage = this.#storage();
      if (!storage) throw new Error('No storage in this browser.');
      if (pending.length > 0) storage.setItem(PREFIX + userId, JSON.stringify(pending));
      else storage.removeItem(PREFIX + userId);
      this.#page.delete(userId);
    } catch {
      this.#page.set(userId, pending);
      // Full or blocked. A removal still goes through, by dropping the stored list: an answered or discarded save
      // must not come back after a reload. This page keeps the rest.
      if (removing) {
        try {
          this.#storage()?.removeItem(PREFIX + userId);
        } catch {
          // Blocked.
        }
      }
    }
  }
}

function parse(raw: string | null): PendingAdd[] {
  if (raw == null) return [];
  try {
    const value: unknown = JSON.parse(raw);
    if (!Array.isArray(value)) return [];
    return value.filter(
      (p): p is PendingAdd =>
        typeof p === 'object' &&
        p !== null &&
        typeof p.requestId === 'string' &&
        typeof p.sent === 'string' &&
        typeof p.at === 'number' &&
        Number.isFinite(p.at),
    );
  } catch {
    return [];
  }
}

/** The recipe form's pending saves, for this tab and every other. */
export const recipeAdds = new PendingAdds();
