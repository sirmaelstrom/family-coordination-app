// Adding from the one-line box: several items at a time, each saved once however often it is sent.

import type { MutationOutcome } from '#lib/data/resource.svelte.ts';
import { nextAddAttempt, reopenAddAttempt, type AddAttempt, type UnsettledAdd } from './addRequest';
import { splitItems } from './aisles';
import type { ShoppingListItemDto } from './types';

export type AddValue = Pick<ShoppingListItemDto, 'name' | 'quantity' | 'unit' | 'category'>;

interface Lost {
  listId: number;
  words: string;
  value: AddValue;
  attempt: AddAttempt;
}

interface Deps {
  /** What the typed words mean: name, amount, aisle. */
  read: (words: string) => Promise<AddValue>;
  send: (value: AddValue, attempt: AddAttempt) => Promise<MutationOutcome>;
  /** The list on screen, or null while one is making way for another. */
  shown: () => number | null;
  /** The store's add whose answer was lost, until a later list load has shown whether it landed. */
  unsettled: () => UnsettledAdd | null;
  newId?: () => string;
}

export class QuickAdd {
  #deps: Deps;
  /** The add that failed and whose words are back in the box. Sending those words again is a retry, not a new item. */
  #lost: Lost | null = null;

  constructor(deps: Deps) {
    this.#deps = deps;
  }

  /**
   * Adds the items to this list one after another. Stops at the first that does not get through and returns the words
   * still to add, that one first, for the caller to put back in the box.
   */
  async add(listId: number, items: string[]): Promise<string[]> {
    const { read, send, shown, unsettled, newId } = this.#deps;
    for (const [i, words] of items.entries()) {
      if (shown() !== listId) return items.slice(i);
      const again = this.#lost?.listId === listId && this.#lost.words === words ? this.#lost : null;
      // The same value as before: read again it could come out differently, and the server would refuse the id.
      const value = again?.value ?? (await read(words));
      if (shown() !== listId) return items.slice(i); // another list was opened while the words were being read
      const attempt = nextAddAttempt(again?.attempt ?? reopenAddAttempt(unsettled(), listId, newId), listId, value, newId);
      const outcome = await send(value, attempt);
      if (outcome === 'failed') this.#lost = { listId, words, value, attempt };
      if (outcome === 'failed' || outcome === 'rejected' || outcome === 'skipped') return items.slice(i);
      if (again) this.#lost = null;
    }
    return [];
  }

  /** The box changed. A failed item that is no longer in it, and that the list has since answered for, is let go. */
  edited(text: string): void {
    if (!this.#lost || this.#deps.unsettled()?.requestId === this.#lost.attempt.requestId) return;
    if (!splitItems(text).includes(this.#lost.words)) this.#lost = null;
  }
}
