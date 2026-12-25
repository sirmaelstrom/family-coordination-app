<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Quick-add sheet (WP-11). A bottom sheet from the FAB to create a chore.
  //
  //  • What needs doing  — free text (required)
  //  • How often         — 3 segmented buttons (D4-B; NO monthly-on-day):
  //                          Just once       → OneOff
  //                          Every N days     → Flexible (+ positive intervalDays)
  //                          Specific day(s)  → Fixed   (+ a DaysOfWeek selection)
  //  • Effort            — Quick / Standard / Big job chips (NAMED tiers, P3 —
  //                        never a raw number field)
  //  • Room              — optional chip row defaulting to General
  //  • Who's on it       — optional; default "Leave for anyone" (pile), with copy
  //                        that no one gets nagged
  //  • Photo             — optional; TWO-STEP (council C2): the parent POSTs the
  //                        create JSON first (no file), then uploads the photo to
  //                        the dedicated /photo route. This sheet just hands the
  //                        chosen File up; it NEVER puts a file in the JSON body.
  //
  // ⚠ M5/M6: no `new Date('YYYY-MM-DD')` anywhere. The "Every N days" cadence is
  // a plain positive integer; "Specific day(s)" is a weekday flag set. "Just once"
  // takes an optional due date — the native date input yields a "YYYY-MM-DD" string
  // we pass straight through as anchorDate (no Date construction). Recurring cadences
  // send no anchorDate (the server derives their dueness from cadence + completion).
  // ───────────────────────────────────────────────────────────────────────
  import type { EffortTier, RecurrenceMode, MemberDto, RoomRollupDto } from '../types';
  import type { CreateChoreRequest } from '../api';
  import { createRoom, uploadRoomPhoto } from '../api';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import { minFloorDate } from '../dates';
  import IconPicker from './IconPicker.svelte';
  import { assignableMembers } from '../assignable';
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import Toasts from '#lib/shared/Toasts.svelte';
  import { untrack } from 'svelte';

  /** What the parent needs to create the chore + (optionally) attach a photo. */
  export interface QuickAddValue {
    request: CreateChoreRequest;
    photo: File | null;
    /** Checklist item titles — created by the parent AFTER the chore POST returns an id. */
    subtasks: string[];
  }

  interface Props {
    open: boolean;
    submitting: boolean;
    /** Household members: the headcount for "How many people?" (everyone, disabled members included). */
    members: MemberDto[];
    /** Who the assignee chips may offer: the board's assignable (enabled) members (quest 59b0e3b6). */
    assignableUserIds: number[];
    /** Room rollups from the board (incl. the virtual General group, roomId null). */
    rooms: RoomRollupDto[];
    onClose: () => void;
    onSubmit: (value: QuickAddValue) => Promise<void> | void;
    /** Each time the sheet opens: whether it still holds the text from before (closed with Back or Esc). */
    onOpen?: (keptText: boolean) => void;
  }

  let { open, submitting, members, assignableUserIds, rooms, onClose, onSubmit, onOpen }: Props = $props();

  // A new chore has nobody on it yet, so the chips offer assignable members only.
  let choices = $derived(assignableMembers(members, assignableUserIds));

  // ── Form state ───────────────────────────────────────────────────────────
  type Cadence = 'once' | 'everyN' | 'days';

  let name = $state('');
  /** Optional emoji icon; '' = none. Reuses the shared <IconPicker>. */
  let choreIcon = $state<string>('');
  let cadence = $state<Cadence>('once');
  let intervalDays = $state('3'); // string for input coercion; parsed at submit
  let selectedDays = $state(new Set<string>());
  /** "YYYY-MM-DD" for the "Just once" due date; '' = none. Passed straight as anchorDate. */
  let dueDate = $state('');
  /**
   * "YYYY-MM-DD" first-due floor for a RECURRING chore; '' = due now (the burst fix — a new recurring chore
   * otherwise reads due immediately). Sent as `snoozedUntil` on create (MN4 — passed straight through).
   */
  let firstDueDate = $state('');
  let effort = $state<EffortTier>('Standard');
  /** Phase 13: multi-select room membership. [] ⇒ General (roomless). */
  let roomIds = $state<number[]>([]);
  /** Toggle a room in/out of the selection via IMMUTABLE reassignment (push/splice won't trigger $state). */
  function toggleRoom(id: number): void {
    roomIds = roomIds.includes(id) ? roomIds.filter((x) => x !== id) : [...roomIds, id];
  }
  /** null ⇒ "Leave for anyone" (pile). */
  let assigneeUserId = $state<number | null>(null);
  /** 1 = single person (default); ≥2 = multi-person requirement. */
  let requiredCount = $state(1);
  /** Named roster for a multi-person chore (assigned at create as a soft pre-opt-in). Ignored when 1. */
  let assignedUserIds = $state<number[]>([]);
  let photo = $state<File | null>(null);
  let localError = $state<string | null>(null);

  // ── Checklist (optional) — collected locally; a new chore has no id yet, so
  //    subtasks can't attach until it exists. The parent (App.handleQuickAdd)
  //    creates each item after the chore POST returns an id.
  let subtaskTitles = $state<string[]>([]);
  let newSubtaskTitle = $state('');

  function addSubtaskDraft(): void {
    const t = newSubtaskTitle.trim();
    if (!t) return;
    subtaskTitles = [...subtaskTitles, t];
    newSubtaskTitle = '';
  }
  function removeSubtaskDraft(index: number): void {
    subtaskTitles = subtaskTitles.filter((_, i) => i !== index);
  }

  // ── Inline "new room" (v1.2 quick win) ─────────────────────────────────────
  // Create a room without leaving the sheet (the full room manager is deferred —
  // see ROADMAP Phase 12). Created rooms merge into the picker chips and are
  // selected immediately; a later board reload carries them in `rooms`.
  let createdRooms = $state<RoomRollupDto[]>([]);
  let showNewRoom = $state(false);
  let newRoomName = $state('');
  let newRoomIcon = $state<string>('🧹');
  let newRoomPhotoFile = $state<File | null>(null);
  let newRoomError = $state<string | null>(null);
  let creatingRoom = $state(false);

  let dialogEl: HTMLDialogElement | null = $state(null);
  let nameInput: HTMLInputElement | null = $state(null);

  const CADENCES: { id: Cadence; label: string }[] = [
    { id: 'once', label: 'Just once' },
    { id: 'everyN', label: 'Every few days' },
    { id: 'days', label: 'Specific day(s)' },
  ];

  const EFFORTS: { id: EffortTier; label: string }[] = [
    { id: 'Quick', label: 'Quick' },
    { id: 'Standard', label: 'Standard' },
    { id: 'BigJob', label: 'Big job' },
  ];

  // camelCase flag names — must match the C# [Flags] ChoreDaysOfWeek enum
  // serialized via JsonStringEnumConverter(CamelCase). Sunday-first.
  const WEEKDAYS: { flag: string; short: string }[] = [
    { flag: 'sunday', short: 'Sun' },
    { flag: 'monday', short: 'Mon' },
    { flag: 'tuesday', short: 'Tue' },
    { flag: 'wednesday', short: 'Wed' },
    { flag: 'thursday', short: 'Thu' },
    { flag: 'friday', short: 'Fri' },
    { flag: 'saturday', short: 'Sat' },
  ];

  // Picker chips = board rooms + any just-created rooms, deduped by id (the board
  // copy wins once a reload carries real counts). General (roomId null) renders
  // separately, so it's excluded here.
  let roomChips = $derived.by(() => {
    const byId = new Map<number, RoomRollupDto>();
    for (const r of createdRooms) if (r.roomId !== null) byId.set(r.roomId, r);
    for (const r of rooms) if (r.roomId !== null) byId.set(r.roomId, r);
    return [...byId.values()].sort((a, b) => a.sortOrder - b.sortOrder);
  });

  async function addNewRoom(): Promise<void> {
    const trimmed = newRoomName.trim();
    if (!trimmed) {
      newRoomError = 'Give the room a name.';
      return;
    }
    if (creatingRoom) return;
    newRoomError = null;
    creatingRoom = true;
    try {
      const created = await createRoom({ name: trimmed, icon: newRoomIcon });
      // Optional cover photo: upload after create (we now have the room id), then
      // carry the returned path on the local rollup. A failed upload still keeps
      // the room — only the photo is skipped (a later board reload reconciles).
      let createdPhotoPath = created.photoPath;
      if (newRoomPhotoFile) {
        try {
          const up = await uploadRoomPhoto(created.id, newRoomPhotoFile);
          createdPhotoPath = up.photoPath;
        } catch {
          showToast({ message: "Room added, but the photo didn't upload.", kind: 'info' });
        }
      }
      createdRooms = [
        ...createdRooms,
        {
          roomId: created.id,
          name: created.name,
          icon: created.icon,
          photoPath: createdPhotoPath,
          sortOrder: created.sortOrder,
          choreCount: 0,
          dueCount: 0,
          status: 'clean',
        },
      ];
      // Inline-created room is ADDED to the selection (not replace it — a chore may span several rooms).
      roomIds = [...roomIds, created.id];
      newRoomName = '';
      newRoomPhotoFile = null;
      showNewRoom = false;
    } catch {
      newRoomError = "Couldn't create the room — try again.";
    } finally {
      creatingRoom = false;
    }
  }

  function reset() {
    name = '';
    choreIcon = '';
    cadence = 'once';
    intervalDays = '3';
    selectedDays = new Set<string>();
    dueDate = '';
    firstDueDate = '';
    effort = 'Standard';
    roomIds = [];
    assigneeUserId = null;
    requiredCount = 1;
    assignedUserIds = [];
    photo = null;
    subtaskTitles = [];
    newSubtaskTitle = '';
    localError = null;
    // Reset the inline new-room form UI (keep createdRooms — a later board reload dedups them).
    showNewRoom = false;
    newRoomName = '';
    newRoomPhotoFile = null;
    newRoomError = null;
    creatingRoom = false;
  }

  // Back and Esc are easy to hit by accident, so the next opening brings the text back. Cancel and Add start clean.
  let keepText = false;
  function dismissed() {
    keepText = !submitting;
  }
  backCloses('add-chore', () => open, () => {
    dismissed();
    onClose();
  });

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      const kept = keepText;
      if (!kept) reset();
      keepText = false;
      untrack(() => onOpen?.(kept));
      dialogEl.showModal();
      queueMicrotask(() => nameInput?.focus());
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  function toggleDay(flag: string) {
    const next = new Set(selectedDays);
    if (next.has(flag)) next.delete(flag);
    else next.add(flag);
    selectedDays = next;
  }

  /** Toggle a member in the multi-person create-time roster (assigned). */
  function toggleAssignee(userId: number) {
    assignedUserIds = assignedUserIds.includes(userId)
      ? assignedUserIds.filter((id) => id !== userId)
      : [...assignedUserIds, userId];
  }

  function onPhotoChange(e: Event) {
    const input = e.currentTarget as HTMLInputElement;
    photo = input.files && input.files.length > 0 ? input.files[0] : null;
  }

  /** Map the 3-button cadence into the API recurrence fields (D4-B). */
  function buildRecurrence():
    | { ok: true; mode: RecurrenceMode; intervalDays: number | null; daysOfWeek: string | null }
    | { ok: false; message: string } {
    switch (cadence) {
      case 'once':
        return { ok: true, mode: 'OneOff', intervalDays: null, daysOfWeek: null };
      case 'everyN': {
        const n = Number(intervalDays);
        if (!Number.isInteger(n) || n < 1) {
          return { ok: false, message: 'Enter how many days between this chore (1 or more).' };
        }
        // Flexible: recurring, decays from the last completion over N days.
        return { ok: true, mode: 'Flexible', intervalDays: n, daysOfWeek: null };
      }
      case 'days': {
        if (selectedDays.size === 0) {
          return { ok: false, message: 'Pick at least one day of the week.' };
        }
        // Fixed weekly-on-weekday. CSV of camelCase flag names.
        const csv = WEEKDAYS.filter((d) => selectedDays.has(d.flag))
          .map((d) => d.flag)
          .join(', ');
        return { ok: true, mode: 'Fixed', intervalDays: null, daysOfWeek: csv };
      }
    }
  }

  async function handleSubmit(e: SubmitEvent) {
    e.preventDefault();
    if (submitting) return;
    const trimmed = name.trim();
    if (!trimmed) {
      localError = 'Give the chore a name.';
      return;
    }
    const recurrence = buildRecurrence();
    if (!recurrence.ok) {
      localError = recurrence.message;
      return;
    }
    localError = null;

    const request: CreateChoreRequest = {
      name: trimmed,
      description: null,
      // Phase 13: send the multi-select membership set. General = [] (empty selection).
      roomIds,
      recurrenceMode: recurrence.mode,
      intervalDays: recurrence.intervalDays,
      anchorDate: cadence === 'once' ? dueDate || null : null,
      daysOfWeek: recurrence.daysOfWeek,
      dayOfMonth: null,
      effortTier: effort,
      icon: choreIcon,
      ownerUserId: null,
      // X=1 uses the single-holder trio; X>1 ignores it and seeds the named roster instead.
      assigneeUserId: requiredCount > 1 ? null : assigneeUserId,
      requiredCount,
      assignedUserIds: requiredCount > 1 ? assignedUserIds : undefined,
      // First-due floor (recurring only; OneOff uses anchorDate). Blank ⇒ due now.
      snoozedUntil: cadence === 'once' ? null : firstDueDate || null,
      // Photo is NEVER in the create JSON (council C2) — the parent uploads it
      // separately to /api/chores/{id}/photo after the create returns an id.
      photoPath: null,
    };

    await onSubmit({ request, photo, subtasks: subtaskTitles });
  }
</script>

<!-- The target check: a cancelled photo picker sends its own `cancel` up through here. -->
<dialog
  bind:this={dialogEl}
  oncancel={(e) => e.target === dialogEl && dismissed()}
  onclose={onClose}
  class="form-sheet"
>
  <form method="dialog" onsubmit={handleSubmit}>
    <header>
      <h2>Add a chore</h2>
    </header>

    <div class="body">
      <label class="field">
        <span>What needs doing?</span>
        <input
          bind:this={nameInput}
          type="text"
          bind:value={name}
          required
          autocomplete="off"
          placeholder="e.g. Wipe down the counters"
        />
      </label>

      <fieldset class="field">
        <legend>Icon (optional)</legend>
        <IconPicker value={choreIcon || null} onSelect={(i) => (choreIcon = i)} label="Chore icon" none="No icon" />
      </fieldset>

      <fieldset class="field">
        <legend>How often?</legend>
        <div class="choices wrap" role="group" aria-label="How often">
          {#each CADENCES as c (c.id)}
            <button
              type="button"
              aria-pressed={cadence === c.id}
              onclick={() => (cadence = c.id)}
            >
              {c.label}
            </button>
          {/each}
        </div>

        {#if cadence === 'once'}
          <label class="field">
            <span>Due date (optional)</span>
            <input type="date" bind:value={dueDate} aria-label="Due date" />
          </label>
        {:else if cadence === 'everyN'}
          <label class="every">
            Every
            <input
              type="text"
              inputmode="numeric"
              pattern="[0-9]*"
              bind:value={intervalDays}
              class="entry"
              aria-label="Number of days"
            />
            days
          </label>
        {:else if cadence === 'days'}
          <div class="choices even" role="group" aria-label="Days of the week">
            {#each WEEKDAYS as day (day.flag)}
              <button
                type="button"
                aria-pressed={selectedDays.has(day.flag)}
                onclick={() => toggleDay(day.flag)}
              >
                {day.short}
              </button>
            {/each}
          </div>
        {/if}

        {#if cadence === 'everyN' || cadence === 'days'}
          <!--
            First-due date (recurring only). Blank = due now; a future date holds the
            new chore as Scheduled until then (the burst fix). Sent as snoozedUntil on
            create; the date input's "YYYY-MM-DD" is passed straight through (MN4).
          -->
          <label class="field">
            <span>First due (optional)</span>
            <input type="date" bind:value={firstDueDate} aria-label="First due date" min={minFloorDate()} />
          </label>
        {/if}
      </fieldset>

      <fieldset class="field">
        <legend>Effort</legend>
        <div class="choices wrap" role="group" aria-label="Effort">
          {#each EFFORTS as e (e.id)}
            <button
              type="button"
              aria-pressed={effort === e.id}
              onclick={() => (effort = e.id)}
            >
              {e.label}
            </button>
          {/each}
        </div>
      </fieldset>

      {#if members.length >= 2}
        <fieldset class="field">
          <legend>How many people?</legend>
          <div class="choices wrap" role="group" aria-label="How many people">
            <button
              type="button"
              aria-pressed={requiredCount === 1}
              onclick={() => (requiredCount = 1)}
            >
              One person
            </button>
            <button
              type="button"
              aria-pressed={requiredCount > 1}
              onclick={() => { if (requiredCount < 2) requiredCount = 2; }}
            >
              Needs more than one
            </button>
          </div>
          {#if requiredCount > 1}
            <div class="choices wrap" role="group" aria-label="Number of people needed">
              {#each { length: members.length - 1 } as _, i (i)}
                {@const n = i + 2}
                <button
                  type="button"
                  aria-pressed={requiredCount === n}
                  onclick={() => (requiredCount = n)}
                >
                  Needs {n} people
                </button>
              {/each}
            </div>
          {/if}
        </fieldset>
      {/if}

      <fieldset class="field">
        <legend>Rooms</legend>
        <div class="choices wrap" role="group" aria-label="Rooms">
          {#each roomChips as room (room.roomId ?? 'general')}
            {#if room.roomId !== null}
              {@const rid = room.roomId}
              <button
                type="button"
                aria-pressed={roomIds.includes(rid)}
                onclick={() => toggleRoom(rid)}
              >
                {room.icon} {room.name}
              </button>
            {/if}
          {/each}
          {#if !showNewRoom}
            <button
              type="button"
              class="more"
              onclick={() => {
                showNewRoom = true;
                newRoomError = null;
              }}
            >
              ＋ New room
            </button>
          {/if}
        </div>
        {#if roomIds.length === 0}
          <p class="hint">Will appear in <strong>General</strong>.</p>
        {/if}

        {#if showNewRoom}
          <div class="inset-form">
            <IconPicker value={newRoomIcon} onSelect={(i) => (newRoomIcon = i)} label="New room icon" />
            <div class="entry-line">
              <input
                type="text"
                class="entry"
                bind:value={newRoomName}
                autocomplete="off"
                placeholder="Room name (e.g. Garage)"
                aria-label="New room name"
                onkeydown={(e) => {
                  if (e.key === 'Enter') {
                    e.preventDefault();
                    addNewRoom();
                  }
                }}
              />
              <button
                type="button"
                class="b-plain"
                onclick={addNewRoom}
                disabled={creatingRoom || !newRoomName.trim()}
              >
                {creatingRoom ? 'Adding…' : 'Add'}
              </button>
              <button
                type="button"
                class="b-plain"
                onclick={() => {
                  showNewRoom = false;
                  newRoomName = '';
                  newRoomPhotoFile = null;
                  newRoomError = null;
                }}
                disabled={creatingRoom}
              >
                Cancel
              </button>
            </div>
            <label class="field">
              <span class="hint">Cover photo (optional)</span>
              <input
                type="file"
                accept="image/*"
                onchange={(e) => {
                  const input = e.currentTarget as HTMLInputElement;
                  newRoomPhotoFile = input.files && input.files.length > 0 ? input.files[0] : null;
                }}
              />
              {#if newRoomPhotoFile}
                <span class="hint">{newRoomPhotoFile.name}</span>
              {/if}
            </label>
            {#if newRoomError}
              <p class="problem" role="alert">{newRoomError}</p>
            {/if}
          </div>
        {/if}
      </fieldset>

      <fieldset class="field">
        <legend>
          {requiredCount > 1 ? 'Assign people (optional)' : "Who's on it?"}
        </legend>
        {#if requiredCount > 1}
          <div class="choices wrap" role="group" aria-label="Assign people">
            {#each choices as member (member.userId)}
              <button
                type="button"
                aria-pressed={assignedUserIds.includes(member.userId)}
                onclick={() => toggleAssignee(member.userId)}
              >
                {member.displayName}
              </button>
            {/each}
          </div>
          <p class="hint">
            Name up to {requiredCount} — or leave it open and let people pitch in. Assigning is just a
            suggestion: anyone can join (“I'm in”) or step off.
          </p>
        {:else}
          <div class="choices wrap" role="group" aria-label="Assignee">
            <button
              type="button"
              aria-pressed={assigneeUserId === null}
              onclick={() => (assigneeUserId = null)}
            >
              Leave for anyone
            </button>
            {#each choices as member (member.userId)}
              <button
                type="button"
                aria-pressed={assigneeUserId === member.userId}
                onclick={() => (assigneeUserId = member.userId)}
              >
                {member.displayName}
              </button>
            {/each}
          </div>
          {#if assigneeUserId === null}
            <p class="hint">Anyone can pick it up — no one gets nagged.</p>
          {/if}
        {/if}
      </fieldset>

      <fieldset class="field">
        <legend>Checklist (optional)</legend>
        {#if subtaskTitles.length > 0}
          <ul class="items">
            {#each subtaskTitles as t, i (i)}
              <li>
                <span>{t}</span>
                <button
                  type="button"
                  class="drop"
                  onclick={() => removeSubtaskDraft(i)}
                  title="Remove this item"
                  aria-label="Remove {t}"
                >
                  ×
                </button>
              </li>
            {/each}
          </ul>
        {/if}
        <div class="entry-line">
          <input
            type="text"
            class="entry"
            bind:value={newSubtaskTitle}
            autocomplete="off"
            placeholder="Add an item…"
            aria-label="Add a checklist item"
            onkeydown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                addSubtaskDraft();
              }
            }}
          />
          <button
            type="button"
            class="b-plain"
            onclick={addSubtaskDraft}
            disabled={!newSubtaskTitle.trim()}
          >
            Add
          </button>
        </div>
        <p class="hint">
          A quick checklist anyone can tick off from the card — optional, and never needed to finish the chore.
        </p>
      </fieldset>

      <label class="field">
        <span>Photo (optional)</span>
        <input type="file" accept="image/*" onchange={onPhotoChange} />
        {#if photo}
          <span class="hint">{photo.name}</span>
        {/if}
      </label>

      {#if localError}
        <p class="problem" role="alert">{localError}</p>
      {/if}
    </div>

    <footer>
      <button type="button" class="b-plain" onclick={onClose} disabled={submitting}>
        Cancel
      </button>
      <button type="submit" class="b-now" disabled={submitting || !name.trim()}>
        {submitting ? 'Adding…' : 'Add chore'}
      </button>
    </footer>
  </form>
  <Toasts />
</dialog>

<style>
  .every {
    display: flex;
    align-items: center;
    gap: 10px;
    color: var(--text);
    font-size: 1.0625rem;
  }
  .every input {
    width: 72px;
    text-align: center;
  }
  .items {
    list-style: none;
    display: grid;
    gap: 3px;
    margin: 0;
    padding: 0;
  }
  .items li {
    display: grid;
    grid-template-columns: minmax(0, 1fr) 48px;
    align-items: center;
    gap: 3px;
    color: var(--text);
    font-size: 1.0625rem;
    overflow-wrap: anywhere;
  }
  .drop {
    display: grid;
    place-items: center;
    width: 48px;
    height: 48px;
    padding: 0;
    border: 0;
    border-radius: 8px;
    background: none;
    color: var(--text-soft);
    font: 400 1.5rem/1 var(--ui);
    cursor: pointer;
  }
  .drop:hover {
    background: var(--color-action-hover);
    color: var(--text);
  }
</style>
