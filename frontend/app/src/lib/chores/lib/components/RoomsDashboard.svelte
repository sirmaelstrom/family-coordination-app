<script lang="ts">
  import type { RoomGroup } from '../state.svelte';
  import type { ChoreDto, RoomRollupDto, RoomRollupStatus } from '../types';
  import { showPhoto } from '../lightbox.svelte';
  import { smallPhoto } from '#lib/shared/smallPhoto.ts';
  import ChoreCard from './ChoreCard.svelte';
  import RoomEditSheet from './RoomEditSheet.svelte';
  import RoomManagerSheet from './RoomManagerSheet.svelte';

  // ───────────────────────────────────────────────────────────────────────
  // Rooms lens (S7) — a rollup dashboard (D9): one card per room (incl. the
  // virtual "General" group, roomId === null) showing the room's dirtiness
  // status (clean / attention / needs-work) computed SERVER-SIDE. Tapping a
  // room drills into its chore list, rendered with the shared `ChoreCard`.
  //
  // ⚠ M5/M6/M11: the rollup `status` + `dueCount` are SERVER-computed and
  // arrive on the board payload; we never recompute dirtiness here. This is a
  // CLIENT-SIDE grouping of the ONE board payload — no fetch on drill-in.
  // ───────────────────────────────────────────────────────────────────────

  interface Props {
    groups: RoomGroup[];
    currentUserId: number;
    isPending: (choreId: number) => boolean;
    onClaim: (chore: ChoreDto) => void;
    onDrop: (chore: ChoreDto) => void;
    onComplete: (chore: ChoreDto) => void;
    onHandOff: (chore: ChoreDto) => void;
    onTake: (chore: ChoreDto) => void;
    onAssign: (chore: ChoreDto) => void;
    onCommit: (chore: ChoreDto) => void;
    onLeave: (chore: ChoreDto) => void;
    onEdit: (chore: ChoreDto) => void;
    onSnooze: (chore: ChoreDto, request: { days?: number; until?: string | null }) => void;
  }

  let {
    groups,
    currentUserId,
    isPending,
    onClaim,
    onDrop,
    onComplete,
    onHandOff,
    onTake,
    onAssign,
    onCommit,
    onLeave,
    onEdit,
    onSnooze,
  }: Props = $props();

  // The drilled-into room (by roomId; null = the General group; undefined = the
  // dashboard grid). Number-or-null can't disambiguate "General" from "grid", so
  // we track a separate boolean.
  let openRoomId = $state<number | null>(null);
  let drilledIn = $state(false);

  let openGroup = $derived.by<RoomGroup | null>(() => {
    if (!drilledIn) return null;
    return groups.find((g) => (g.rollup.roomId ?? null) === openRoomId) ?? null;
  });

  function openRoom(group: RoomGroup): void {
    openRoomId = group.rollup.roomId ?? null;
    drilledIn = true;
  }
  function backToGrid(): void {
    drilledIn = false;
    openRoomId = null;
  }

  // ── Server rollup status → label / accent (no client dirtiness recompute) ──
  const STATUS_LABEL: Record<RoomRollupStatus, string> = {
    clean: 'All clean',
    attention: 'Needs a look',
    needsWork: 'Needs work',
  };

  // ── Room edit (v1.2 minimal room manager) ─────────────────────────────────
  // Editing is only offered for real rooms (roomId !== null) — never the virtual
  // General group. RoomEditSheet handles updateRoom + photo upload + board reload.
  let editOpen = $state(false);
  let editRoom = $state<RoomRollupDto | null>(null);

  function openEditRoom(rollup: RoomRollupDto): void {
    editRoom = rollup;
    editOpen = true;
  }

  let canEditOpenRoom = $derived((openGroup?.rollup.roomId ?? null) !== null);

  // ── Manage rooms (v1.2 room manager: reorder / delete / add) ───────────────
  // A list surface over the real rooms; per-room rename / icon / photo is
  // delegated to the existing RoomEditSheet (no duplication). Shown only when
  // there's at least one real room to manage (General is virtual).
  let manageOpen = $state(false);
  let hasRealRooms = $derived(groups.some((g) => g.rollup.roomId !== null));
</script>

{#if openGroup}
  <!-- Drill-in: a single room's chore list. -->
  <div class="ch-rooms-drill">
    <div class="ch-rooms-drill-bar">
      <button type="button" class="b-text ch-rooms-back" onclick={backToGrid}>
        <svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
          <path d="M15 18l-6-6 6-6" fill="none" stroke="currentColor" stroke-width="2" />
        </svg>
        All rooms
      </button>
      {#if canEditOpenRoom}
        <button type="button" class="b-plain" onclick={() => openEditRoom(openGroup.rollup)}>
          <svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true">
            <path
              d="M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04a1 1 0 0 0 0-1.41l-2.34-2.34a1 1 0 0 0-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z"
              fill="currentColor"
            />
          </svg>
          Edit room
        </button>
      {/if}
    </div>

    <header class="ch-room-head ch-status-{openGroup.rollup.status}">
      {#if openGroup.rollup.photoPath}
        <button
          type="button"
          class="ch-room-disc ch-room-zoom"
          onclick={() => showPhoto(openGroup.rollup.photoPath, openGroup.rollup.name)}
          aria-label="View photo for {openGroup.rollup.name}"
        >
          <img src={smallPhoto(openGroup.rollup.photoPath)} alt="" loading="lazy" />
        </button>
      {:else}
        <span class="ch-room-disc" aria-hidden="true">{openGroup.rollup.icon}</span>
      {/if}
      <div class="ch-room-head-text">
        <h2 class="ch-room-name">
          {#if openGroup.rollup.photoPath}<span aria-hidden="true">{openGroup.rollup.icon}</span>{/if}
          {openGroup.rollup.name}
        </h2>
        <p class="ch-room-sub">
          <span class="ch-room-status">{STATUS_LABEL[openGroup.rollup.status]}</span>
          <span>
            {#if openGroup.rollup.dueCount > 0}
              {openGroup.rollup.dueCount} due, {openGroup.rollup.choreCount} total
            {:else}
              {openGroup.rollup.choreCount}
              {openGroup.rollup.choreCount === 1 ? 'chore' : 'chores'}
            {/if}
          </span>
        </p>
      </div>
    </header>

    {#if openGroup.chores.length > 0}
      <div class="ch-room-cards">
        {#each openGroup.chores as chore (chore.id)}
          <ChoreCard
            {chore}
            {currentUserId}
            showRoom={false}
            pending={isPending(chore.id)}
            {onClaim}
            {onDrop}
            {onComplete}
            {onHandOff}
            {onTake}
            {onAssign}
            {onCommit}
            {onLeave}
            {onEdit}
            {onSnooze}
          />
        {/each}
      </div>
    {:else}
      <div class="nothing">
        <b>Nothing here.</b>
        <p>This room has no active chores.</p>
      </div>
    {/if}
  </div>
{:else}
  <!-- Dashboard: one rollup card per room. -->
  {#if groups.length > 0}
    <div class="ch-rooms-grid">
      {#each groups as group (group.rollup.roomId ?? 'general')}
        <button
          type="button"
          class="ch-room-card ch-status-{group.rollup.status}"
          onclick={() => openRoom(group)}
          aria-label="{group.rollup.name}: {STATUS_LABEL[group.rollup.status]}, {group.rollup
            .choreCount} chores"
        >
          <span class="ch-room-disc" aria-hidden="true">
            {#if group.rollup.photoPath}
              <img src={smallPhoto(group.rollup.photoPath)} alt="" loading="lazy" />
            {:else}
              {group.rollup.icon}
            {/if}
          </span>
          <span class="ch-room-words">
            <span class="ch-room-card-name">{group.rollup.name}</span>
            <span class="ch-room-status">{STATUS_LABEL[group.rollup.status]}</span>
            <span class="ch-room-card-counts">
              {#if group.rollup.dueCount > 0}
                {group.rollup.dueCount} due, {group.rollup.choreCount} total
              {:else}
                {group.rollup.choreCount}
                {group.rollup.choreCount === 1 ? 'chore' : 'chores'}
              {/if}
            </span>
          </span>
        </button>
      {/each}
      {#if hasRealRooms}
        <button type="button" class="ch-room-card ch-rooms-manage" onclick={() => (manageOpen = true)}>Manage rooms</button>
      {/if}
    </div>
  {:else}
    <div class="nothing">
      <b>No rooms yet.</b>
      <p>Chores will show up here once there are rooms.</p>
    </div>
  {/if}
{/if}

<RoomEditSheet
  open={editOpen}
  room={editRoom}
  onClose={() => {
    editOpen = false;
    editRoom = null;
  }}
/>

<!--
  Manage-rooms list (reorder / delete / add). Per-room rename / icon / photo is
  delegated to the RoomEditSheet above — opening it stacks on top of the manager,
  which stays open so several rooms can be managed in one pass.
-->
<RoomManagerSheet
  open={manageOpen}
  {groups}
  onEditRoom={(room) => openEditRoom(room)}
  onClose={() => (manageOpen = false)}
/>

<style>
  .ch-status-clean {
    --status: var(--color-success);
  }
  .ch-status-attention {
    --status: var(--color-warning);
  }
  .ch-status-needsWork {
    --status: var(--danger);
  }

  .ch-rooms-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(290px, 1fr));
    gap: 6px;
    padding-top: 14px;
  }
  .ch-room-card {
    display: flex;
    align-items: center;
    gap: 16px;
    min-width: 0;
    min-height: 100px;
    padding: 0 16px 0 0;
    border: 0;
    border-radius: 0;
    background: var(--paper);
    color: inherit;
    font: inherit;
    text-align: left;
    cursor: pointer;
  }
  .ch-rooms-manage {
    justify-content: center;
    padding: 0;
    background: none;
    box-shadow: inset 0 0 0 1px var(--color-line-strong);
    font-weight: 600;
  }
  @media (hover: hover) {
    .ch-room-card:hover {
      background: var(--recess);
    }
  }
  .ch-room-disc {
    display: grid;
    flex: none;
    place-items: center;
    align-self: stretch;
    width: 100px;
    padding: 0;
    border: 0;
    background: var(--recess);
    font-size: 2.25rem;
    line-height: 1;
    overflow: hidden;
  }
  .ch-room-disc img {
    width: 100%;
    height: 100%;
    object-fit: cover;
  }
  .ch-room-zoom {
    cursor: zoom-in;
  }
  .ch-room-words {
    display: grid;
    gap: 3px;
    min-width: 0;
    line-height: 1.25;
  }
  .ch-room-card-name {
    font: 650 1.1875rem/1.2 var(--dish);
    letter-spacing: -0.01em;
    overflow-wrap: anywhere;
  }
  .ch-room-status {
    color: var(--status);
    font-weight: 600;
  }
  .ch-room-card-counts {
    color: var(--text-soft);
  }

  .ch-rooms-drill {
    padding-top: 14px;
  }
  .ch-rooms-drill-bar {
    display: flex;
    justify-content: space-between;
    gap: 8px;
  }
  .ch-rooms-back {
    margin-left: -10px;
  }
  .ch-room-head {
    display: flex;
    align-items: center;
    gap: 18px;
    padding: 12px 0 16px;
  }
  .ch-room-head .ch-room-disc {
    align-self: auto;
    height: 100px;
    border-radius: 6px;
  }
  .ch-room-head-text {
    min-width: 0;
  }
  .ch-room-name {
    margin: 0;
    overflow-wrap: anywhere;
    font-size: 1.625rem;
    letter-spacing: -0.018em;
    line-height: 1.1;
  }
  .ch-room-sub {
    display: flex;
    flex-wrap: wrap;
    gap: 2px 12px;
    margin: 6px 0 0;
    color: var(--text-soft);
  }
  .ch-room-cards {
    display: grid;
    gap: 3px;
  }
  @media (min-width: 960px) {
    /* The room on the left, its chores beside it. */
    .ch-rooms-drill {
      display: grid;
      grid-template: 'bar chores' auto 'head chores' 1fr / 340px minmax(0, 1fr);
      gap: 0 32px;
      max-width: 1180px;
    }
    .ch-rooms-drill-bar {
      grid-area: bar;
    }
    .ch-room-head {
      grid-area: head;
      align-self: start;
      display: grid;
      gap: 14px;
    }
    .ch-room-head .ch-room-disc {
      width: 100%;
      height: 220px;
      font-size: 5rem;
    }
    .ch-room-cards,
    .ch-rooms-drill .nothing {
      grid-area: chores;
      align-content: start;
    }
  }
  @media (max-width: 959.98px) {
    .ch-rooms-grid {
      grid-template-columns: 1fr;
      gap: 3px;
      margin-inline: -16px;
      padding-top: 10px;
    }
    .ch-room-card {
      min-height: 88px;
    }
    .ch-room-disc {
      width: 88px;
      font-size: 2rem;
    }
    .ch-rooms-manage {
      min-height: 52px;
      margin: 9px 16px 0;
      border-radius: 8px;
    }
    .ch-room-cards {
      margin-inline: -16px;
    }
  }
  @media (min-width: 640px) and (max-width: 959.98px) {
    .ch-rooms-grid {
      grid-template-columns: 1fr 1fr;
      margin-inline: 0;
    }
    .ch-rooms-manage {
      min-height: 88px;
      margin: 0;
      border-radius: 0;
    }
  }
</style>
