import { newRequestId } from '#lib/data/addRequest.ts';

/**
 * A new recipe's saves still unanswered, kept in this browser so they outlive the page and the connection. Each is
 * written before its request leaves and removed once the server answers it: saved, or refused with a 409. Saving the
 * same recipe again, after a reload, a Cancel or in another tab, finds it and sends the same request id, and the
 * server answers with the recipe it already has. Kept per member, so another person signed in on this device never
 * sends one. Storage that is full, blocked or holds something else never stops a save: this page keeps the id then.
 */
interface PendingAdd {
  requestId: string;
  sent: string;
}

const PREFIX = 'fca:recipe-adds:';
const KEEP = 10;

export class PendingAdds {
  #page = new Map<number, PendingAdd[]>();
  #broken = false;
  #storage: () => Storage | undefined;

  constructor(storage: () => Storage | undefined = () => globalThis.localStorage) {
    this.#storage = storage;
  }

  /** The request id for this body: the one an unanswered save of the same body went with, else a new one, kept. */
  idFor(userId: number, body: unknown, newId: () => string = newRequestId): string {
    const sent = JSON.stringify(body);
    const pending = this.#read(userId);
    const earlier = pending.find((p) => p.sent === sent);
    if (earlier) return earlier.requestId;
    const add = { requestId: newId(), sent };
    this.#write(userId, [...pending, add].slice(-KEEP));
    return add.requestId;
  }

  /** The server answered this request: the next save of the same body is a new one. */
  answered(userId: number, requestId: string): void {
    this.#write(userId, this.#read(userId).filter((p) => p.requestId !== requestId));
  }

  /** The person discarded what they were adding. */
  clear(userId: number): void {
    this.#write(userId, []);
  }

  #read(userId: number): PendingAdd[] {
    if (this.#broken) return this.#page.get(userId) ?? [];
    try {
      return parse(this.#storage()?.getItem(PREFIX + userId) ?? null);
    } catch {
      this.#broken = true;
      return this.#page.get(userId) ?? [];
    }
  }

  #write(userId: number, pending: PendingAdd[]): void {
    this.#page.set(userId, pending);
    if (this.#broken) return;
    try {
      const storage = this.#storage();
      if (!storage) throw new Error('No storage in this browser.');
      if (pending.length > 0) storage.setItem(PREFIX + userId, JSON.stringify(pending));
      else storage.removeItem(PREFIX + userId);
    } catch {
      this.#broken = true; // full or blocked: from now on this page keeps them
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
        typeof p === 'object' && p !== null && typeof p.requestId === 'string' && typeof p.sent === 'string',
    );
  } catch {
    return [];
  }
}

/** The recipe form's pending saves, for this tab and every other. */
export const recipeAdds = new PendingAdds();
