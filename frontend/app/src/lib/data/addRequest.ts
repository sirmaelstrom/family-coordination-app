/**
 * Client-side request id for add-once forms. One id per submission, kept for every retry of that exact
 * submission so the server recognises a retry whose first answer was lost. Any changed field starts a new
 * submission with a new id so an edit is never refused or dropped.
 */
export interface AddAttempt {
  requestId: string;
  /** The serialized payload last sent under requestId, or null before the first send. */
  sent: string | null;
}

export function newRequestId(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID();
  const bytes = crypto.getRandomValues(new Uint8Array(16)); // randomUUID is missing outside secure contexts
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

export function openAddAttempt(newId: () => string = newRequestId): AddAttempt {
  return { requestId: newId(), sent: null };
}

export function nextAttemptFor(
  prev: AddAttempt,
  value: unknown,
  newId: () => string = newRequestId,
): AddAttempt {
  const key = JSON.stringify(value);
  if (prev.sent === null || prev.sent === key) return { requestId: prev.requestId, sent: key };
  return { requestId: newId(), sent: key };
}

/** Tracks one form's current submission attempt: same id on identical retry, new id on any edit or reset. */
export class AttemptTracker {
  #attempt: AddAttempt;
  #newId: () => string;

  constructor(newId: () => string = newRequestId) {
    this.#newId = newId;
    this.#attempt = openAddAttempt(newId);
  }

  idFor(value: unknown): string {
    this.#attempt = nextAttemptFor(this.#attempt, value, this.#newId);
    return this.#attempt.requestId;
  }

  reset(): void {
    this.#attempt = openAddAttempt(this.#newId);
  }

  /** The submission last sent, to keep with a draft; null before the first send. */
  get sent(): { requestId: string; sent: string } | null {
    const { requestId, sent } = this.#attempt;
    return sent === null ? null : { requestId, sent };
  }

  /** Carry on a submission kept elsewhere (a restored draft): the same body again is the same id. */
  restore(attempt: { requestId: string; sent: string }): void {
    this.#attempt = { requestId: attempt.requestId, sent: attempt.sent };
  }
}
