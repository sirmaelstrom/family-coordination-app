/**
 * The add dialog's request id. One id per submission, kept for every retry of that same
 * submission, so the server can recognise a retry whose first answer was lost. A changed name, amount, unit or
 * category, or another list on screen, is a new submission with a new id: the server would refuse the old id with
 * other values, and the shopper's edit must never be dropped.
 */
import {
  newRequestId,
  nextAttemptFor,
  openAddAttempt,
  type AddAttempt,
} from '#lib/data/addRequest.ts';

export { newRequestId, openAddAttempt, type AddAttempt };

export function nextAddAttempt(
  prev: AddAttempt,
  listId: number,
  value: object,
  newId: () => string = newRequestId,
): AddAttempt {
  return nextAttemptFor(prev, [listId, value], newId);
}

/** An add whose outcome is unknown: still on the wire, or failed with no list load since that would show it. */
export interface UnsettledAdd extends AddAttempt {
  listId: number;
  /** Detail loads started before the failure; a load numbered above this started after it. Infinity until it fails. */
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
