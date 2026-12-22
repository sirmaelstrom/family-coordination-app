/**
 * The add dialog's request id. One id per submission, kept for every retry of that same
 * submission, so the server can recognise a retry whose first answer was lost. A changed name, amount, unit or
 * category is a new submission with a new id: the server would refuse the old id with other values, and the
 * shopper's edit must never be dropped.
 */
export interface AddAttempt {
  requestId: string;
  /** The values last sent under requestId, or null before the first send. */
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

export function nextAddAttempt(prev: AddAttempt, value: object, newId: () => string = newRequestId): AddAttempt {
  const key = JSON.stringify(value);
  if (prev.sent === null || prev.sent === key) return { requestId: prev.requestId, sent: key };
  return { requestId: newId(), sent: key };
}

/** A failed add whose outcome is unknown, until a list load that started after the failure has landed. */
export interface UnsettledAdd extends AddAttempt {
  listId: number;
  /** Detail loads started before the failure; a load numbered above this started after it. */
  mark: number;
}

/**
 * The attempt a newly opened add dialog starts from. While an earlier add on this list is unsettled, keep its id:
 * the shopper cannot yet see whether it landed, so retyping it is a retry. Otherwise a fresh id.
 */
export function reopenAddAttempt(
  unsettled: UnsettledAdd | null,
  listId: number | null,
  newId: () => string = newRequestId,
): AddAttempt {
  if (unsettled && unsettled.listId === listId) return { requestId: unsettled.requestId, sent: unsettled.sent };
  return openAddAttempt(newId);
}
