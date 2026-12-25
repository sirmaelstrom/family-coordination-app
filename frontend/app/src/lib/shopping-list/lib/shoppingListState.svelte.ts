// ─────────────────────────────────────────────────────────────────────────
// The active shopping list — the state behind shopping-list/App.svelte, moved out
// of the component (spec §5 row 11, A8) so its ordering is unit-testable (quest
// 41337b6f). One instance per App mount (not a singleton).
//
// TWO Resources own WHEN a response may land (spec §5 row 11):
//   • #detail    — the list on screen (getList);
//   • #summaries — the switcher's list summaries (listLists).
// They load independently, so neither answer waits on the other (slim-review on
// fca#160: a stalled summaries GET must not hold the selected list off screen,
// and slow summaries must still land). Every write runs inside BOTH windows
// (#mutate / #run nest the detail write in a summaries run): an item write moves
// the summaries' counts, a list write moves the switcher, and the old code retired
// both counters on every write. While ANY write is pending no load of either is
// dispatched (it is owed and runs once at settle), and a load already in flight
// when a write starts is retired — so no GET that overlaps a write can commit, in
// either response order (the fca#103 residual; the old per-callsite
// `listLoadSeq`/`listsLoadSeq` + retireInFlightLoads() closed only the
// in-flight-at-start and answered-after-the-response orderings).
//
// The 409 / other-4xx / 5xx-network branch is the Resource's, through the
// ApiError getters — no raw status compare. Item tokens: lib/itemSync.ts rules.
// ─────────────────────────────────────────────────────────────────────────

import { loadProblem } from '#lib/shared/load-problem.ts';
import type { ShoppingListDto, ShoppingListItemDto, ShoppingListSummaryDto } from './types';
import {
  ApiError,
  addItem,
  archiveList,
  clearChecked,
  createList,
  deleteItem,
  generateFromMealPlan,
  getList,
  listLists,
  patchItem,
  regenerateList,
  renameList,
  toggleFavorite,
  updateSortOrders,
  type SortOrderUpdate,
} from './api';
import type { ClearCheckedSnapshot } from './api';
import { clearedNotice } from './clearChecked.ts';
import { adoptItem, adoptReadBack, adoptReorderVersions } from './itemSync';
import { WAIT_CUE_MS } from './waitingCue.svelte.ts';
import {
  classifyFailure,
  Resource,
  type MutationOutcome,
  type MutationSpec,
  type ReloadPolicy,
  type RunSpec,
} from '#lib/data/resource.svelte.ts';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { AddAttempt, UnsettledAdd } from './addRequest';

/** What one detail load fetched: the list it was asked for (null when none selected / not found). */
interface LoadedList {
  listId: number | null;
  list: ShoppingListDto | null;
  notFound: boolean;
  /** Which detail fetch this was, counted from 1. */
  seq: number;
}

const ITEM_CHANGED = 'That item changed — the list was refreshed.';
const ITEM_GONE = "That item couldn't be updated — the list was refreshed.";
const LIST_FAILED = "Couldn't load the latest list. Try again.";
const LIST_CHANGED = 'That list changed — refreshed.';

/**
 * A check-off on weak signal: each try is bounded, and one that fails on the network is resent at most twice, always
 * with the token the tap read. The server's xmin check refuses that token once ANY write has landed (ours or another
 * shopper's), so a resend can never overwrite a newer change. A 5xx counts as a network failure (a restarting server
 * or proxy answers one). Worst case ≈ 3×6 s + 4 s.
 */
const CHECK_TRY_MS = 6_000;
const CHECK_RETRY_GAPS_MS = [1_000, 3_000];

/**
 * A check-off waiting on the network. `stop()` (the shopper took the tick back) aborts the request in flight and
 * ends a wait between tries at once. Aborting frees the connection; it does NOT prove the server never got the
 * request — so every stop is followed by a reload (reload: 'on-error').
 *
 * A stop only counts once the row says "Not saved yet" (WAIT_CUE_MS). Before that the first answer is probably on
 * its way: aborting it would race the reload against the server's own commit, and a quick double tap on good
 * signal could show an unticked row the server holds as ticked.
 */
class CheckIntent {
  cancelled = false;
  #stoppable = false;
  #current: AbortController | null = null;
  #wake: (() => void) | null = null;
  readonly #ripen: ReturnType<typeof setTimeout>;

  constructor(readonly target: boolean) {
    this.#ripen = setTimeout(() => (this.#stoppable = true), WAIT_CUE_MS);
  }

  stop(): void {
    if (!this.#stoppable) return;
    this.cancelled = true;
    this.#current?.abort(new Error('The shopper took the tick back.'));
    this.#wake?.();
  }

  /** The check-off settled. */
  end(): void {
    clearTimeout(this.#ripen);
  }

  /**
   * One request, really cancelled (not abandoned) when it outlives `ms` or the intent is stopped: the signal reaches
   * fetch, which rejects. An expired sign-in stays unsettled on purpose (apiFetch is leaving for the login page), so
   * it is never resent and never reported as a failure.
   */
  async within<T>(send: (signal: AbortSignal) => Promise<T>, ms: number): Promise<T> {
    const ctl = new AbortController();
    this.#current = ctl;
    const timer = setTimeout(() => ctl.abort(new Error('The request timed out.')), ms);
    try {
      return await send(ctl.signal);
    } finally {
      clearTimeout(timer);
      if (this.#current === ctl) this.#current = null;
    }
  }

  /** The gap before a resend; a stop ends it at once. */
  pause(ms: number): Promise<void> {
    return new Promise((resolve) => {
      const timer = setTimeout(done, ms);
      const self = this;
      function done() {
        clearTimeout(timer);
        self.#wake = null;
        resolve();
      }
      this.#wake = done;
      if (this.cancelled) done();
    });
  }
}

/** What an Undo of a check did: a write's outcome, or why it wrote nothing. */
export type UndoOutcome = MutationOutcome | 'switching' | 'other-list' | 'gone' | 'unchecked';

/** The notice for an Undo that wrote nothing — each states only what this tab shows, never the server's state. */
const UNDO_NOTICES = {
  switching: (name: string) => `Didn't undo ${name} while lists are switching — uncheck it yourself if needed.`,
  'other-list': (name: string) => `Didn't undo ${name} — it was checked on another list.`,
  gone: (name: string) => `Didn't undo ${name} — it isn't on this list anymore.`,
  unchecked: (name: string) => `${name} is already unchecked.`,
  skipped: (name: string) => `Didn't undo ${name} — it's still saving. Uncheck it in a moment.`,
} satisfies Partial<Record<UndoOutcome, (name: string) => string>>;

export class ShoppingListState {
  currentListId = $state<number | null>(null);
  lists = $state<ShoppingListSummaryDto[]>([]);
  list = $state<ShoppingListDto | null>(null);
  loading = $state(true);
  error = $state<string | null>(null);

  /** Item ids moved by a reorder that is still on the wire (the Resource keys only one write each). */
  #reordering = $state<ReadonlySet<number>>(new Set());
  /** Items of a failed reorder: pending until the next detail load lands (commit or error) and resyncs them. */
  #awaitingRefresh = $state<ReadonlySet<number>>(new Set());
  /** List ids that answered 404 since the last list loaded — the fallback never picks one twice. */
  #fallbackTried = new Set<number>();
  /** Check-offs waiting on the network, by item id: a tap the other way on a row marked "Not saved yet" stops one. */
  #checkIntents = new Map<number, CheckIntent>();
  /** True once the current detail load reached an end (commit or error) — a load a write RETIRED did not. */
  #loadEnded = false;
  /** A detail load answered 404 for this list and waits on fresh summaries to pick a fallback. */
  #fallbackFrom: number | null = null;
  readonly #onListChange: (listId: number) => void;

  #detail = new Resource<LoadedList>({
    fetch: async () => {
      const listId = this.currentListId;
      const seq = ++this.#fetchSeq;
      if (listId == null) return { listId, list: null, notFound: false, seq };
      try {
        return { listId, list: await getList(listId), notFound: false, seq };
      } catch (e) {
        if (!(e instanceof ApiError && e.status === 404)) throw e;
        return { listId, list: null, notFound: true, seq };
      }
    },
    commit: ({ listId, list, notFound, seq }) => {
      this.#loadEnded = true;
      // A load that STARTED after a failed add has landed: the shopper can now see whether it was saved, so
      // typing it again is a real second item.
      if (this.unsettledAdd && seq > this.unsettledAdd.mark) this.unsettledAdd = null;
      this.#awaitingRefresh = new Set(); // the refresh landed: a failed reorder's items are resynced
      if (listId == null) {
        this.list = null;
        return;
      }
      if (notFound) {
        // The list is gone (archived / deleted elsewhere): fall back to another one, chosen from FRESH
        // summaries (as the old 404 path reloaded them first). A newer selection made meanwhile wins: the
        // fallback only applies while this list is still the selected one.
        this.#fallbackTried.add(listId);
        this.#fallbackFrom = listId;
        queueMicrotask(() => void this.#summaries.load());
        return;
      }
      this.#fallbackTried.clear();
      this.list = list;
    },
    onLoadStart: () => {
      this.#loadEnded = false;
      this.loading = true;
      this.error = null;
    },
    onLoadError: (e) => {
      this.#loadEnded = true;
      this.#awaitingRefresh = new Set(); // a failed refresh releases them too (holding on would lock them for good)
      this.error = loadProblem(e, this.list != null, LIST_FAILED);
    },
    onLoadIdle: () => {
      // A load a write retired leaves the spinner up (the owed load follows) — on a first visit that keeps
      // "Loading…" instead of flashing "No active shopping lists".
      if (this.#loadEnded) this.loading = false;
    },
  });

  #summaries = new Resource<ShoppingListSummaryDto[]>({
    fetch: () => listLists(),
    commit: (lists) => {
      this.lists = lists;
      // No list selected (a first visit, an initially empty household, or after archiving the last list): pick
      // the top one whenever summaries land — not only on the first load (slim-review delta on fca#160: a list
      // another member creates later must be picked up by the next liveness tick).
      if (this.currentListId == null) {
        const top = lists[0]?.id ?? null;
        if (top != null) this.#switchTo(top);
        else this.loading = false; // no lists at all: "No active shopping lists"
      }
      this.#maybeFallBack();
    },
    onLoadError: (e) => {
      // With no list selected there is no detail load to report: the summaries failure IS the page's load
      // error — stand the spinner down and show it with Retry (slim-review delta on fca#160). With a list on
      // screen a summaries failure stays silent (the switcher keeps its last value).
      if (this.currentListId == null) {
        this.loading = false;
        this.error = loadProblem(e, false, LIST_FAILED);
      }
      this.#maybeFallBack(); // stale summaries still allow a fallback (each id tried once)
    },
  });

  constructor(initialListId: number | null, onListChange: (listId: number) => void = () => {}) {
    this.currentListId = initialListId;
    this.#onListChange = onListChange;
  }

  /** After a 404, once summaries have answered (or failed): switch to an untried list, or report "not found". */
  #maybeFallBack(): void {
    const from = this.#fallbackFrom;
    if (from == null) return;
    this.#fallbackFrom = null;
    if (this.currentListId !== from) return; // the user picked another list meanwhile
    const fallback = this.lists.find((l) => !this.#fallbackTried.has(l.id))?.id ?? null;
    if (fallback != null) {
      this.#switchTo(fallback);
      return;
    }
    this.list = null;
    this.error = 'Shopping list not found.';
  }

  /** Items with a write in flight — a second tap would carry the same token and 409 against the first. */
  get pendingIds(): ReadonlySet<number> {
    // Item ids only — the list-level 'favorite' key is not an item.
    const merged = new Set<number>();
    for (const k of this.#detail.pendingKeys) if (typeof k === 'number') merged.add(k);
    for (const id of this.#reordering) merged.add(id);
    for (const id of this.#awaitingRefresh) merged.add(id);
    return merged;
  }

  /** Load the list on screen and the summaries, independently (initial load, list switch, liveness, Retry). */
  async load(): Promise<void> {
    const summaries = this.#summaries.load();
    // With no list selected there is no detail to load yet: the summaries pick the top list and load it (or,
    // with no lists at all, stand the spinner down) — no "No active shopping lists" flash in between.
    if (this.currentListId == null) {
      await summaries;
      return;
    }
    await Promise.all([this.#detail.load(), summaries]);
  }

  /** Resolves once the refreshes the writes started have finished. */
  async settled(): Promise<void> {
    await Promise.all([this.#detail.settled(), this.#summaries.settled()]);
  }

  async selectList(id: number): Promise<void> {
    this.currentListId = id;
    this.#onListChange(id);
    await this.#detail.load();
  }

  /** Point at another list and load it (queued: called from inside a commit). */
  #switchTo(id: number): void {
    this.currentListId = id;
    this.#onListChange(id);
    queueMicrotask(() => void this.#detail.load());
  }

  /**
   * A write inside BOTH windows: the detail write (mutate) nested in a summaries run. `summariesReload` says
   * whether the switcher reloads after it ('never' for item writes, as before — a summaries load already in
   * flight is still retired and owed; 'always' for list-level writes).
   */
  #mutate<R>(spec: MutationSpec<R>, summariesReload: ReloadPolicy = 'never'): Promise<MutationOutcome> {
    return this.#summaries.run({ call: () => this.#detail.mutate(spec), reload: summariesReload });
  }

  #run<R>(spec: RunSpec<R>): Promise<R> {
    return this.#summaries.run({ call: () => this.#detail.run(spec), reload: 'always' });
  }

  /**
   * The list whose items are ON SCREEN — the one every item and list write targets (council r7). Item ids are
   * per list, so a write must never go to `currentListId` while the previous list's rows are still shown
   * (a list switch, create or archive has pointed at a new list whose load hasn't landed yet): deleting shown
   * item 3 would delete the OTHER list's item 3. Null when no list is shown.
   */
  #shownListId(): number | null {
    return this.list?.id ?? null;
  }

  /** The rows of `listId` if it is still the list on screen — a write's answer never lands on another list's rows. */
  #rowsOf(listId: number): ShoppingListItemDto[] | undefined {
    return this.list?.id === listId ? this.list.items : undefined;
  }

  #isPending(id: number): boolean {
    return this.#detail.isPending(id) || this.#reordering.has(id) || this.#awaitingRefresh.has(id);
  }

  // ── Item writes ─────────────────────────────────────────────────────────────

  /**
   * Check / uncheck an item. Resolves to the write's outcome ('ok' → the caller may offer Undo). While it waits the
   * row shows the tap and stays pending (never shown as saved). A tap the other way once the row says "Not saved yet"
   * takes it back; whatever the outcome, a failure reloads the list so the row converges on what the server holds.
   */
  async setChecked(item: ShoppingListItemDto, target: boolean): Promise<MutationOutcome> {
    const listId = this.#shownListId();
    const waiting = this.#checkIntents.get(item.id);
    if (waiting && waiting.target !== target && this.list?.id === listId) waiting.stop();
    if (!this.list || listId == null || this.#isPending(item.id)) return 'skipped';
    const prev = { isChecked: item.isChecked, checkedAt: item.checkedAt };
    const sentVersion = item.version;
    const intent = new CheckIntent(target);
    const messages: { conflict?: string; rejected: string; failed?: string } = {
      conflict: ITEM_CHANGED,
      rejected: ITEM_GONE,
      failed: "Couldn't update that item right now.",
    };
    this.#checkIntents.set(item.id, intent);
    try {
      return await this.#mutate({
        key: item.id,
        optimistic: () => {
          item.isChecked = target;
          item.checkedAt = target ? new Date().toISOString() : null;
          return () => Object.assign(item, prev);
        },
        call: async () => {
          try {
            return await this.#sendCheck(listId, item.id, target, sentVersion, intent);
          } catch (e) {
            if (intent.cancelled) messages.failed = messages.conflict = undefined; // taken back: nothing to report
            throw e;
          }
        },
        commit: ({ row, readBack }) =>
          (readBack ? adoptReadBack : adoptItem)(this.#rowsOf(listId), item, row, sentVersion),
        // Any failure may have reached the server (a lost answer, a late request): reload to show what it holds.
        reload: 'on-error',
        messages,
      });
    } finally {
      intent.end();
      if (this.#checkIntents.get(item.id) === intent) this.#checkIntents.delete(item.id);
    }
  }

  /**
   * Send one check-off: bounded tries, resent only after a network failure, only with the token the tap read, and
   * only while the shopper still wants it on the list it was made on. A 409 after a try that may have landed is
   * not a resend's cue: read the row, and if the server already holds what the shopper asked for, that is the answer.
   */
  async #sendCheck(
    listId: number,
    id: number,
    target: boolean,
    version: number,
    intent: CheckIntent,
  ): Promise<{ row: ShoppingListItemDto; readBack: boolean }> {
    for (let attempt = 0; ; attempt++) {
      try {
        const row = await intent.within(
          (signal) => patchItem(listId, id, { isChecked: target, version }, signal),
          CHECK_TRY_MS,
        );
        return { row, readBack: false };
      } catch (e) {
        if (intent.cancelled) throw e;
        const kind = classifyFailure(e);
        if (kind === 'conflict') {
          // A 409 on ANY try may be our own write: a resend of ours, or the browser's own replay of a PATCH whose
          // connection dropped. Read the row (a read, never a resend): if it holds what the shopper asked for,
          // that is the answer; otherwise someone else's change stands and this is a conflict. A read that fails
          // throws its own error ('failed'): the row's state is unknown, so nothing may say someone changed it.
          const fresh = await intent.within((signal) => getList(listId, signal), CHECK_TRY_MS);
          const row = fresh.items.find((i) => i.id === id);
          if (row && row.isChecked === target) return { row, readBack: true };
          throw e;
        }
        if (kind !== 'failed') throw e;
        const gap = CHECK_RETRY_GAPS_MS[attempt];
        if (gap === undefined) throw e;
        await intent.pause(gap);
        if (intent.cancelled || this.currentListId !== listId || this.list?.id !== listId) throw e;
      }
    }
  }

  /**
   * The Undo of a check made while `listId` was on screen. Item ids are per list, so it writes only while that
   * list is both shown and selected (a switch in flight, or a failed one, shows one list and selects another),
   * and it resolves the row at undo time (a poll or a reorder may have replaced the object and its token). When
   * it writes nothing it says why, from what this tab shows: the shopper pressed Undo and must not be left
   * believing it worked.
   */
  async undoCheck(ref: { listId: number | null; id: number; name: string }): Promise<UndoOutcome> {
    const { listId, id, name } = ref;
    let outcome: UndoOutcome;
    if (this.list?.id !== this.currentListId) outcome = 'switching';
    else if (listId == null || this.list?.id !== listId) outcome = 'other-list';
    else {
      const current = this.list.items.find((i) => i.id === id);
      if (!current) outcome = 'gone';
      else if (!current.isChecked) outcome = 'unchecked';
      else outcome = await this.setChecked(current, false);
    }
    // conflict / rejected / failed already raised their own notice (setChecked's messages).
    const notice = UNDO_NOTICES[outcome as keyof typeof UNDO_NOTICES];
    if (notice) showToast({ message: notice(name), kind: 'info' });
    return outcome;
  }

  async setQuantity(item: ShoppingListItemDto, delta: number): Promise<void> {
    const listId = this.#shownListId();
    if (!this.list || listId == null || item.quantity == null || this.#isPending(item.id)) return;
    const next = item.quantity + delta;
    if (next < 1) return;
    const prev = item.quantity;
    const sentVersion = item.version;
    await this.#mutate({
      key: item.id,
      optimistic: () => {
        item.quantity = next;
        return () => {
          item.quantity = prev;
        };
      },
      call: () => patchItem(listId, item.id, { quantity: next, version: sentVersion }),
      commit: (updated) => adoptItem(this.#rowsOf(listId), item, updated, sentVersion),
      messages: { conflict: ITEM_CHANGED, rejected: ITEM_GONE, failed: "Couldn't update that item right now." },
    });
  }

  /**
   * An add with no answer yet, or whose answer was lost: it may or may not have been saved. Its id is reused by a
   * reopened add dialog until a list load that started after the failure has landed.
   */
  unsettledAdd: UnsettledAdd | null = null;
  #fetchSeq = 0;

  /** Add an item (not optimistic: the server assigns the id). */
  async addItem(value: Parameters<typeof addItem>[1], attempt?: AddAttempt): Promise<MutationOutcome> {
    const listId = this.#shownListId();
    if (listId == null || !this.list) return 'skipped';
    const requestId = attempt?.requestId;
    let serverConflict: string | null = null;
    const outcome = await this.#mutate({
      call: async () => {
        // The add unsettled before this send, this one's earlier send or another: a refusal saved nothing, so it stays.
        const earlier = this.unsettledAdd;
        if (attempt) this.unsettledAdd = { ...attempt, listId, mark: Infinity };
        try {
          return await addItem(listId, requestId ? { ...value, requestId } : value);
        } catch (e) {
          const failure = classifyFailure(e);
          if (attempt && failure === 'failed') {
            // Marked before the background refresh this failure starts, so that refresh counts as "after".
            this.unsettledAdd = { ...attempt, listId, mark: this.#fetchSeq };
          } else if (failure === 'rejected' && this.unsettledAdd?.requestId === requestId) {
            this.unsettledAdd = earlier; // this send saved nothing (e.g. 429), but the earlier one still may have
          } else if (requestId && e instanceof ApiError && e.isConflict) {
            serverConflict = e.message; // e.g. "already added, and has since been removed": say what is true
          }
          throw e;
        }
      },
      reload: 'on-error', // a failed add may have landed: refresh so the shopper can see it
      commit: (created) => {
        // A retry the server recognised answers with the row it already has: replace it, never show it twice.
        if (this.list?.id === listId)
          this.list.items = [...this.list.items.filter((i) => i.id !== created.id), created];
      },
      messages: {
        get conflict() {
          return serverConflict ?? LIST_CHANGED;
        },
        rejected: "That item couldn't be added — the list was refreshed.",
        failed: "Couldn't add that item right now.",
      },
    });
    if ((outcome === 'ok' || outcome === 'conflict') && this.unsettledAdd?.requestId === requestId)
      this.unsettledAdd = null;
    // Offline, the refresh after a failed add fails too. The add got through now, so clear that error with a new load.
    if (outcome === 'ok' && this.error) void this.#detail.load();
    return outcome;
  }

  /**
   * Edit an item from the dialog. It carries the token the dialog opened with: a 409 means someone else changed the
   * item since — the list refreshes and the user redoes the edit on their version.
   */
  async editItem(
    initial: ShoppingListItemDto,
    value: { name: string; quantity: number | null; unit: string | null; category: string },
  ): Promise<MutationOutcome> {
    const listId = this.#shownListId();
    if (listId == null || !this.list || this.#isPending(initial.id)) return 'skipped'; // incl. a reorder in flight
    return this.#mutate({
      key: initial.id,
      call: () =>
        patchItem(listId, initial.id, {
          version: initial.version,
          name: value.name,
          quantity: value.quantity,
          unit: value.unit,
          category: value.category,
        }),
      commit: (updated) => {
        const items = this.#rowsOf(listId);
        const idx = items?.findIndex((i) => i.id === updated.id) ?? -1;
        if (items && idx >= 0) items[idx] = updated;
      },
      messages: {
        conflict: ITEM_CHANGED,
        rejected: "That item couldn't be saved — the list was refreshed.",
        failed: "Couldn't save that item right now.",
      },
    });
  }

  async deleteItem(item: ShoppingListItemDto): Promise<void> {
    const listId = this.#shownListId();
    if (listId == null || !this.list || this.#isPending(item.id)) return;
    await this.#mutate({
      key: item.id,
      call: () => deleteItem(listId, item.id, item.version),
      commit: () => {
        if (this.list?.id === listId) this.list.items = this.list.items.filter((i) => i.id !== item.id);
      },
      messages: { conflict: ITEM_CHANGED, rejected: ITEM_GONE, failed: "Couldn't delete that item right now." },
    });
  }

  /**
   * Commit a drag-reorder of one category zone (the drag itself already re-sorted `list.items`). The moved items
   * stay pending until the answer brings their new tokens: a tap now would carry the pre-reorder token and 409
   * once the reorder commits (quest 8cf3c806). Any failure refreshes the list (the order on screen is unsaved).
   */
  async reorder(category: string, reordered: ShoppingListItemDto[]): Promise<void> {
    const listId = this.#shownListId();
    if (listId == null) return;
    const updates: SortOrderUpdate[] = reordered.map((item, index) => ({ itemId: item.id, sortOrder: index, category }));
    const sent = new Map(
      reordered.map((item, index) => [item.id, { heldVersion: item.version, sortOrder: index, category }]),
    );
    const movedIds = reordered.map((item) => item.id);
    // A drop that moves an item another write still holds (an earlier reorder still on the wire, a tap) is
    // not sent: the two writes would release each other's guards and leave stale tokens (council r7
    // challenge). Put the server's order back instead — the load is owed until those writes settle.
    if (movedIds.some((id) => this.#isPending(id))) {
      showToast({ message: 'Still saving the last change — the list was refreshed.', kind: 'info' });
      void this.load();
      return;
    }
    this.#reordering = new Set([...this.#reordering, ...movedIds]);
    let released = false;
    try {
      const outcome = await this.#mutate({
        call: () => updateSortOrders(listId, updates),
        // Adopt the answered tokens only where the reorder read the row at the token this tab held.
        commit: (result) => adoptReorderVersions(this.#rowsOf(listId), sent, result.items),
        reload: 'on-error',
        messages: { conflict: LIST_CHANGED, rejected: LIST_CHANGED, failed: "Couldn't save the new order — refreshed." },
      });
      released = outcome === 'ok';
    } finally {
      // A failed reorder (or a throwing adopt) leaves rows whose order/tokens are unsaved: they stay pending
      // until a load lands — the refresh it asked for, which runs when the LAST pending write settles, maybe
      // not this one (council r7 + challenge NC1). A success releases them now (the answer brought the tokens).
      if (!released) this.#awaitingRefresh = new Set([...this.#awaitingRefresh, ...movedIds]);
      const next = new Set(this.#reordering);
      for (const id of movedIds) next.delete(id);
      this.#reordering = next;
    }
  }

  // ── List writes ─────────────────────────────────────────────────────────────

  async toggleFavorite(): Promise<void> {
    const listId = this.#shownListId();
    const list = this.list;
    if (listId == null || !list) return;
    const prev = list.isFavorite;
    await this.#mutate({
      key: 'favorite',
      optimistic: () => {
        list.isFavorite = !prev;
        return () => {
          list.isFavorite = prev;
        };
      },
      call: () => toggleFavorite(listId),
      commit: (r) => {
        list.isFavorite = r.isFavorite;
      },
      messages: { conflict: LIST_CHANGED, rejected: LIST_CHANGED, failed: "Couldn't update the favorite right now." },
    }, 'always'); // the switcher's favorites-first order changes: the summaries reload after it
  }

  /** A list-level write that reloads afterwards; rejects with the write's own error (the caller surfaces it). */
  async #listWrite<R>(call: () => Promise<R>, commit?: (result: R) => void): Promise<R> {
    return this.#run({ call, commit });
  }

  async regenerate(): Promise<boolean> {
    const listId = this.#shownListId();
    if (listId == null) return false;
    return this.#surface(async () => {
      await this.#listWrite(
        () => regenerateList(listId),
        (updated) => {
          if (this.list?.id === listId) this.list = updated;
        },
      );
      showToast({ message: 'List regenerated from the meal plan', kind: 'success' });
    });
  }

  async rename(newName: string): Promise<boolean> {
    const listId = this.#shownListId();
    if (listId == null || !this.list) return false;
    return this.#surface(() =>
      this.#listWrite(
        () => renameList(listId, newName),
        (r) => {
          if (this.list?.id === listId) this.list.name = r.name;
        },
      ),
    );
  }

  /** Create a list and switch to it (the reload at settle loads the new list). */
  async createList(name: string): Promise<boolean> {
    return this.#surface(() =>
      this.#listWrite(
        () => createList(name),
        (created) => this.#point(created.id),
      ),
    );
  }

  async generate(body: { startDate: string; endDate: string }): Promise<boolean> {
    return this.#surface(async () => {
      const created = await this.#listWrite(
        () => generateFromMealPlan(body),
        (c) => this.#point(c.id),
      );
      showToast({ message: `Generated with ${created.itemCount} items`, kind: 'success', durationMs: 3000 });
    });
  }

  /** Clears the rows the confirmation showed, and only on the list it was opened for. */
  async clearChecked(snapshot: ClearCheckedSnapshot): Promise<void> {
    const listId = this.#shownListId();
    if (listId == null) return;
    if (listId !== snapshot.listId) {
      showToast({ message: 'The list changed, so nothing was cleared', kind: 'info' });
      return;
    }
    await this.#surface(async () => {
      const { removed } = await this.#listWrite(() => clearChecked(listId, snapshot.items));
      showToast({ message: clearedNotice(removed), kind: 'success' });
    });
  }

  /** Archive the current list and move to the next one (the reload at settle loads it). */
  async archive(): Promise<void> {
    const listId = this.#shownListId();
    if (listId == null) return;
    await this.#surface(async () => {
      await this.#listWrite(
        () => archiveList(listId),
        () => {
          const next = this.lists.find((l) => l.id !== listId)?.id ?? null;
          if (next != null) this.#point(next);
          else {
            this.currentListId = null;
            this.list = null;
          }
        },
      );
      showToast({ message: 'List archived', kind: 'info' });
    });
  }

  /** Point at a list without loading (inside a write window: the settle load fetches it). */
  #point(id: number): void {
    this.currentListId = id;
    this.#onListChange(id);
  }

  /** Run a list action; a failure lands in the inline error banner (as before). Returns success. */
  async #surface(action: () => Promise<unknown>): Promise<boolean> {
    try {
      await action();
      return true;
    } catch (e) {
      // A refusal explains itself; anything else is a failure on the way.
      this.error = classifyFailure(e) !== 'failed' && e instanceof Error ? e.message : "Couldn't update the list right now. Try again.";
      return false;
    }
  }
}
