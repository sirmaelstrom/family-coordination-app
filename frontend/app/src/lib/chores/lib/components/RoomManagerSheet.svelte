<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Manage-rooms sheet (v1.2 room manager) — the reorder / delete / add surface
  // that builds directly on the shipped RoomEditSheet (rename / icon / photo).
  // Opened from the Rooms-lens dashboard header. Real rooms only; the virtual
  // General group (roomId === null) is shown as a non-editable reference.
  //
  //  • Reorder: drag rows (svelte-dnd-action — the shopping-list island's house
  //    pattern). On drop we POST the new order (reorderRooms) through
  //    boardStore.runBoardWrite(), whose board refetch re-sorts the dashboard authoritatively.
  //  • Delete: two-tap confirm. The server (RoomService.DeleteRoomAsync) moves
  //    the room's chores to General and deletes its photo in one write — the
  //    confirm copy says so, using the room's server-computed choreCount.
  //  • Add: a thin inline create (reuses createRoom + the shared IconPicker), so
  //    room management is consolidated here as well as in the chore sheets.
  //  • Edit (rename / icon / photo): delegated to the existing RoomEditSheet via
  //    onEditRoom — we do NOT duplicate that surface.
  //
  // A room change is not a chore mutation (no xmin / optimistic path); every
  // mutation goes through boardStore.runBoardWrite() — inside the board's write window,
  // then one board refetch (quest 41337b6f) — matching RoomEditSheet.
  // ───────────────────────────────────────────────────────────────────────
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { RoomGroup } from '../state.svelte';
  import type { RoomRollupDto } from '../types';
  import { createRoom, deleteRoom, reorderRooms } from '../api';
  import { boardStore } from '../state.svelte';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import IconPicker from './IconPicker.svelte';
  import Icon from '#lib/shell/Icon.svelte';
  import { dndzone, type DndEvent } from 'svelte-dnd-action';
  import { dropReplayedClick } from '#lib/shared/dnd.ts';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    /** All room groups from the board (incl. the virtual General group). */
    groups: RoomGroup[];
    /** Open the shipped per-room edit sheet (rename / icon / photo). */
    onEditRoom: (room: RoomRollupDto) => void;
    onClose: () => void;
  }

  let { open, groups, onEditRoom, onClose }: Props = $props();

  /** A draggable row — svelte-dnd-action needs a stable `id` per item. */
  interface RoomRow {
    id: number;
    rollup: RoomRollupDto;
  }

  let dialogEl: HTMLDialogElement | null = $state(null);

  // Local working list for the drag zone. Re-synced from `groups` except while a
  // drag is in flight, so a mid-flight board reload can't clobber the ordering.
  let rows = $state<RoomRow[]>([]);
  let dragging = $state(false);

  // The virtual General group (roomless chores) — shown as a non-editable note.
  let general = $derived<RoomRollupDto | null>(
    groups.find((g) => g.rollup.roomId === null)?.rollup ?? null,
  );

  function syncRows(): void {
    rows = groups
      .filter((g) => g.rollup.roomId !== null)
      .map((g) => g.rollup)
      .sort((a, b) => a.sortOrder - b.sortOrder)
      .map((rollup) => ({ id: rollup.roomId as number, rollup }));
  }

  // Re-derive the working list whenever the board changes and we're not dragging
  // (covers the board refetch after add / delete / reorder / a delegated edit).
  $effect(() => {
    if (!dragging) syncRows();
  });

  backCloses('manage-rooms', () => open, () => onClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      resetAdd();
      cancelDelete();
      dialogEl.showModal();
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  // ── Reorder ────────────────────────────────────────────────────────────────
  function handleConsider(e: CustomEvent<DndEvent<RoomRow>>): void {
    dragging = true;
    rows = e.detail.items;
  }
  async function handleFinalize(e: CustomEvent<DndEvent<RoomRow>>): Promise<void> {
    rows = e.detail.items;
    const ordered = rows.map((r) => r.id);
    try {
      // In the board's write window; the board refetches afterwards, success or failure.
      await boardStore.runBoardWrite(() => reorderRooms(ordered));
    } catch {
      showToast({ message: "Couldn't save the new order — refreshed.", kind: 'info' });
    } finally {
      // Release the drag guard last so the resync lands on the server order.
      await boardStore.settled();
      dragging = false;
    }
  }

  // ── Delete (two-tap confirm — irreversible at the room level) ────────────────
  let confirmDeleteId = $state<number | null>(null);
  let deletingId = $state<number | null>(null);

  function askDelete(id: number): void {
    confirmDeleteId = id;
  }
  function cancelDelete(): void {
    confirmDeleteId = null;
  }
  async function doDelete(row: RoomRow): Promise<void> {
    if (deletingId !== null) return;
    deletingId = row.id;
    try {
      // A refresh problem after a successful delete no longer reads as "couldn't delete" (council r6).
      await boardStore.runBoardWrite(() => deleteRoom(row.id));
      showToast({ message: `“${row.rollup.name}” deleted.`, kind: 'success' });
    } catch {
      showToast({ message: "Couldn't delete the room. Please try again.", kind: 'error' });
    } finally {
      deletingId = null;
      confirmDeleteId = null;
    }
  }

  /**
   * Confirm copy for the server delete behavior. Under multi-room (M:N, Phase 13) a chore can belong to
   * several rooms, so `choreCount` (which fans out per membership) overstates what actually moves to
   * General: only chores whose SOLE room is this one fall to General; chores also in other rooms keep those.
   * Don't cite the fanned-out count as the move count.
   */
  function deleteConfirmText(rollup: RoomRollupDto): string {
    if (rollup.choreCount === 0) return `Delete “${rollup.name}”? It has no chores.`;
    return `Delete “${rollup.name}”? Chores only in this room move to General; chores also in other rooms keep those.`;
  }

  // ── Add (thin inline create — reuses the createRoom path) ────────────────────
  let showAdd = $state(false);
  let newName = $state('');
  let newIcon = $state<string>('🧹');
  let addError = $state<string | null>(null);
  let adding = $state(false);

  function resetAdd(): void {
    showAdd = false;
    newName = '';
    newIcon = '🧹';
    addError = null;
  }
  async function addRoom(): Promise<void> {
    const trimmed = newName.trim();
    if (!trimmed) {
      addError = 'Give the room a name.';
      return;
    }
    if (adding) return;
    addError = null;
    adding = true;
    try {
      await boardStore.runBoardWrite(() => createRoom({ name: trimmed, icon: newIcon }));
      resetAdd();
    } catch {
      addError = "Couldn't create the room — try again.";
    } finally {
      adding = false;
    }
  }
</script>

<dialog bind:this={dialogEl} onclose={onClose} class="form-sheet">
  <div>
    <header>
      <h2>Manage rooms</h2>
      <p class="hint">Reorder, rename, set a photo, or remove a room.</p>
    </header>

    <div class="body">
      {#if rows.length > 0}
        <ul
          class="flat-rows"
          use:dndzone={{
            items: rows,
            type: 'rooms',
            flipDurationMs: 150,
            dropTargetStyle: {},
            delayTouchStart: 250,
          }}
          onclickcapture={dropReplayedClick}
          onconsider={handleConsider}
          onfinalize={handleFinalize}
        >
          {#each rows as row (row.id)}
            <li>
              {#if confirmDeleteId === row.id}
                <span class="sure" role="alert">{deleteConfirmText(row.rollup)}</span>
                <span class="acts">
                  <button
                    type="button"
                    class="b-plain"
                    onclick={cancelDelete}
                    disabled={deletingId === row.id}
                  >
                    Keep
                  </button>
                  <button
                    type="button"
                    class="b-danger"
                    onclick={() => doDelete(row)}
                    disabled={deletingId === row.id}
                  >
                    {deletingId === row.id ? 'Deleting…' : 'Delete'}
                  </button>
                </span>
              {:else}
                <span class="row-grip" aria-hidden="true"></span>
                <span class="icon" aria-hidden="true">{row.rollup.icon}</span>
                <span class="name">{row.rollup.name}</span>
                <span class="count">
                  {row.rollup.choreCount}
                  {row.rollup.choreCount === 1 ? 'chore' : 'chores'}
                </span>
                <span class="acts">
                  <button
                    type="button"
                    class="row-tool"
                    aria-label="Edit {row.rollup.name}"
                    onclick={() => onEditRoom(row.rollup)}
                  >
                    <Icon name="edit" size={18} />
                  </button>
                  <button
                    type="button"
                    class="row-tool"
                    aria-label="Delete {row.rollup.name}"
                    onclick={() => askDelete(row.id)}
                  >
                    <Icon name="delete" size={18} />
                  </button>
                </span>
              {/if}
            </li>
          {/each}
        </ul>
      {:else}
        <p class="hint">No rooms yet. Add one below, or create a room while adding a chore.</p>
      {/if}

      {#if general}
        <p class="hint">
          <span aria-hidden="true">{general.icon}</span>
          General — where roomless chores (and a deleted room's chores) live. Not editable.
        </p>
      {/if}

      {#if showAdd}
        <div class="inset-form">
          <IconPicker value={newIcon} onSelect={(i) => (newIcon = i)} label="New room icon" />
          <div class="entry-line">
            <input
              type="text"
              class="entry"
              bind:value={newName}
              autocomplete="off"
              placeholder="Room name (e.g. Garage)"
              aria-label="New room name"
              onkeydown={(e) => {
                if (e.key === 'Enter') {
                  e.preventDefault();
                  addRoom();
                }
              }}
            />
            <button
              type="button"
              class="b-plain"
              onclick={addRoom}
              disabled={adding || !newName.trim()}
            >
              {adding ? 'Adding…' : 'Add'}
            </button>
            <button type="button" class="b-plain" onclick={resetAdd} disabled={adding}>
              Cancel
            </button>
          </div>
          {#if addError}
            <p class="problem" role="alert">{addError}</p>
          {/if}
        </div>
      {:else}
        <button
          type="button"
          class="b-plain add"
          onclick={() => {
            showAdd = true;
            addError = null;
          }}
        >
          ＋ Add room
        </button>
      {/if}
    </div>

    <footer>
      <button type="button" class="b-now" onclick={onClose}>Done</button>
    </footer>
  </div>
  <Toasts />
</dialog>

<style>
  header .hint {
    padding: 0 20px 10px;
  }
  li {
    display: grid;
    grid-template-columns: 30px 32px minmax(0, 1fr) auto auto;
    align-items: center;
    gap: 6px;
    min-height: 56px;
    background: var(--recess);
  }
  li:has(.sure) {
    grid-template-columns: minmax(0, 1fr) auto;
    padding: 4px 4px 4px 14px;
  }
  .icon {
    font-size: 1.5rem;
    line-height: 1;
  }
  .name {
    font-weight: 600;
    font-size: 1.0625rem;
    line-height: 1.2;
    overflow-wrap: anywhere;
  }
  .count {
    color: var(--text-soft);
    font-size: 0.9375rem;
    white-space: nowrap;
  }
  .acts {
    display: flex;
    gap: 3px;
  }
  .sure {
    font-size: 1rem;
    line-height: 1.3;
  }
  .add {
    justify-self: start;
  }
  @media (min-width: 600px) {
    header .hint {
      padding: 0 24px 10px;
    }
  }
</style>
