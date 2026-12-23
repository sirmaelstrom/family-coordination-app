<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Edit-chore sheet (WP-10). A bottom sheet pre-filled from an existing
  // ChoreDto that drives PUT /api/chores/{id} via the store.
  //
  //  • Same 3-segment cadence as QuickAddSheet (D4-B; NO monthly-on-day):
  //      Just once       → OneOff
  //      Every N days    → Flexible (+ positive intervalDays)
  //      Specific day(s) → Fixed   (+ a DaysOfWeek selection)
  //  • Assignment is NOT editable (v1.0 D6 — moves via claim/handoff).
  //  • Edit-photo (council C4): if the user picks a new file, we upload it
  //    first (POST /photo → { photoPath }) then include the returned path in
  //    the PUT body. To keep the existing photo, send the current photoPath
  //    unchanged. No file in the JSON body (same two-step as QuickAdd C2).
  //
  // ⚠ MN9: no `new Date('YYYY-MM-DD')` anywhere. intervalDays is a plain
  //   positive integer; daysOfWeek is a weekday CSV; anchorDate (one-off due
  //   date) is the date input's "YYYY-MM-DD" string passed straight through.
  // ───────────────────────────────────────────────────────────────────────
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { EffortTier, RecurrenceMode, MemberDto, RoomRollupDto, ChoreDto } from '../types';
  import type { UpdateChoreRequest } from '../api';
  import { boardStore } from '../state.svelte';
  import { uploadChorePhoto, createRoom, uploadRoomPhoto } from '../api';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import { minFloorDate, nextDueToSave, onceSnoozeToSave } from '../dates';
  import IconPicker from './IconPicker.svelte';
  import { assignableMembers } from '../assignable';
  import { choreToForm, conflictNotice, rebaseForm, type Cadence, type EditForm } from '../edit-form';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    /** The chore being edited — used to pre-fill the form. */
    chore: ChoreDto | null;
    /** Household members: the headcount for "How many people?" (everyone, disabled members included). */
    members: MemberDto[];
    /** Who a NEW pick may name: the board's assignable (enabled) members (quest 59b0e3b6). */
    assignableUserIds: number[];
    /** Room rollups from the board. */
    rooms: RoomRollupDto[];
    onClose: () => void;
  }

  let { open, chore, members, assignableUserIds, rooms, onClose }: Props = $props();

  // Each role picker offers the assignable members plus whoever ALREADY holds that role, so a disabled member stays
  // visible where they are but can't be picked into another role (the server refuses a new assignment to them).
  let minderChoices = $derived(assignableMembers(members, assignableUserIds, [chore?.ownerUserId]));
  let assigneeChoices = $derived(assignableMembers(members, assignableUserIds, [chore?.assigneeUserId]));
  let rosterChoices = $derived(
    assignableMembers(members, assignableUserIds, chore?.roster.map((r) => r.userId) ?? []),
  );

  // ── Form state ────────────────────────────────────────────────────────────
  let name = $state('');
  let description = $state('');
  /** Optional emoji icon; '' = none. Reuses the shared <IconPicker>. */
  let choreIcon = $state<string>('');
  let cadence = $state<Cadence>('once');
  let intervalDays = $state('3');
  let selectedDays = $state(new Set<string>());
  /** "YYYY-MM-DD" for the "Just once" due date; '' = none. Passed straight as anchorDate. */
  let dueDate = $state('');
  /**
   * "YYYY-MM-DD" next-due floor (snooze) for a RECURRING chore; '' = no floor. Pre-filled from the chore's
   * snoozedUntil; sent as `snoozedUntil` in the PUT (MN4 — passed straight through, no Date construction). Only
   * surfaced for recurring cadences; for a OneOff the due-date field is the reschedule lever instead.
   */
  let nextDueDate = $state('');
  let effort = $state<EffortTier>('Standard');
  /** Phase 13: multi-select room membership. [] ⇒ General (roomless). */
  let roomIds = $state<number[]>([]);
  /** Toggle a room in/out of the selection via IMMUTABLE reassignment (push/splice won't trigger $state). */
  function toggleRoom(id: number): void {
    roomIds = roomIds.includes(id) ? roomIds.filter((x) => x !== id) : [...roomIds, id];
  }
  let ownerUserId = $state<number | null>(null);
  /**
   * Single-person assignee (null = up for grabs). Assignment is NOT part of the
   * PUT contract — it's applied via the dedicated hand-off endpoint after the
   * metadata save (see handleSubmit). Only meaningful when requiredCount === 1.
   */
  let assignTo = $state<number | null>(null);
  /**
   * Multi-person roster selection (when requiredCount > 1). Pre-filled from the
   * chore's current roster; reconciled via the roster assign/leave endpoints on
   * save. Ignored when requiredCount === 1 (that path uses `assignTo`).
   */
  let assignedUserIds = $state<number[]>([]);
  /** 1 = single person (default); ≥2 = multi-person requirement. */
  let requiredCount = $state(1);
  let existingPhotoPath = $state<string | null>(null);
  let newPhotoFile = $state<File | null>(null);
  let localError = $state<string | null>(null);
  /** The copy of the chore this form was built on: its version, and what counts as "changed here". */
  let base = $state.raw<ChoreDto | null>(null);
  let conflict = $state<string | null>(null);
  let submitting = $state(false);
  // Delete is a two-tap confirm (irreversible). The store's optimistic remove() handles
  // rollback + reconcile + error toast; we just close the sheet after firing it.
  let confirmingDelete = $state(false);
  let deleting = $state(false);

  // ── Inline "new room" (v1.2 quick win) ─────────────────────────────────────
  // Create a room without leaving the sheet (the full room manager is deferred —
  // see ROADMAP Phase 12). Created rooms are merged into the picker chips below
  // and selected immediately; a later board reload carries them in `rooms`.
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

  function readForm(): EditForm {
    return {
      name,
      description,
      choreIcon,
      roomIds,
      effort,
      ownerUserId,
      assignTo,
      assignedUserIds,
      requiredCount,
      existingPhotoPath,
      cadence,
      intervalDays,
      selectedDays: [...selectedDays],
      dueDate,
      nextDueDate,
    };
  }

  function writeForm(f: EditForm): void {
    name = f.name;
    description = f.description;
    choreIcon = f.choreIcon;
    roomIds = f.roomIds;
    effort = f.effort;
    ownerUserId = f.ownerUserId;
    assignTo = f.assignTo;
    assignedUserIds = f.assignedUserIds;
    requiredCount = f.requiredCount;
    existingPhotoPath = f.existingPhotoPath;
    cadence = f.cadence;
    intervalDays = f.intervalDays;
    selectedDays = new Set(f.selectedDays);
    dueDate = f.dueDate;
    nextDueDate = f.nextDueDate;
  }

  function openWith(c: ChoreDto): void {
    base = $state.snapshot(c) as ChoreDto;
    writeForm(choreToForm(base));
    newPhotoFile = null;
    localError = null;
    conflict = null;
    confirmingDelete = false;
    deleting = false;
  }

  /** After a 409: move this form onto the refreshed chore. False when the chore has left the board. */
  async function rebase(from: ChoreDto): Promise<boolean> {
    await boardStore.settled();
    const live = boardStore.choresById.get(from.id);
    if (!live) return false;
    const fresh = $state.snapshot(live) as ChoreDto;
    const { form, clashes } = rebaseForm(choreToForm(from), readForm(), choreToForm(fresh));
    base = fresh;
    writeForm(form);
    conflict = conflictNotice(clashes);
    return true;
  }

  /** Not while a save is running: the form it was read from must not be handed to another chore. */
  function dismiss(): void {
    if (!submitting) onClose();
  }
  backCloses('edit-chore', () => open, dismiss);

  $effect(() => {
    if (!dialogEl) return;
    if (open && chore && !dialogEl.open) {
      openWith(chore);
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

  /** Toggle a member in the multi-person roster selection (requiredCount > 1). */
  function toggleAssignee(userId: number) {
    assignedUserIds = assignedUserIds.includes(userId)
      ? assignedUserIds.filter((id) => id !== userId)
      : [...assignedUserIds, userId];
  }

  function onPhotoChange(e: Event) {
    const input = e.currentTarget as HTMLInputElement;
    newPhotoFile = input.files && input.files.length > 0 ? input.files[0] : null;
  }

  // ── Checklist (optional) — immediate / versionless store ops (Phase 14) ────
  // These run independently of the sheet's PUT-on-Save flow: each calls the
  // versionless store path (boardStore.{add,rename,remove}Subtask) at once. The
  // sheet renders the chore's LIVE subtasks straight off the (deep-reactive)
  // board chore, so an add/remove reflects without a local mirror. Checking
  // items is from the card; the sheet manages the list. Never gates completion.
  let newSubtaskTitle = $state('');

  // Render the checklist from the LIVE board chore (looked up by id), NOT the
  // `chore` prop. App captures that prop reference when the sheet opens, so a
  // liveness refetch (~20s) swaps the board proxy underneath and the prop goes
  // stale — an added item lands on the live proxy but the sheet kept rendering
  // the old one (it only showed after save/close/reopen). The id-based lookup
  // always tracks the current proxy, so add/remove/rename reflect immediately.
  let liveSubtasks = $derived(
    (chore ? boardStore.choresById.get(chore.id)?.subtasks : null) ?? chore?.subtasks ?? [],
  );

  function addSubtaskItem(): void {
    if (!chore) return;
    const title = newSubtaskTitle.trim();
    if (!title) return;
    boardStore.addSubtask(chore.id, title);
    newSubtaskTitle = '';
  }

  /** Rename on blur/Enter only when the value actually changed (store ignores blanks/no-ops). */
  function renameSubtaskItem(subtaskId: number, value: string): void {
    if (!chore) return;
    boardStore.renameSubtask(chore.id, subtaskId, value);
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
        return { ok: true, mode: 'Flexible', intervalDays: n, daysOfWeek: null };
      }
      case 'days': {
        if (selectedDays.size === 0) {
          return { ok: false, message: 'Pick at least one day of the week.' };
        }
        const csv = WEEKDAYS.filter((d) => selectedDays.has(d.flag))
          .map((d) => d.flag)
          .join(', ');
        return { ok: true, mode: 'Fixed', intervalDays: null, daysOfWeek: csv };
      }
    }
  }

  async function handleSubmit(e: SubmitEvent) {
    e.preventDefault();
    if (submitting || !base) return;
    const chore = base;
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
    conflict = null;
    submitting = true;
    const sent = readForm(); // the form stays live while this is on its way

    try {
      // Edit-photo flow (council C4): if the user picked a new file, upload it
      // first to get a photoPath, then include it in the PUT body.
      // To keep the existing photo, send the current photoPath unchanged.
      let resolvedPhotoPath: string | null = sent.existingPhotoPath;
      if (newPhotoFile) {
        try {
          const uploadResult = await uploadChorePhoto(chore.id, newPhotoFile);
          resolvedPhotoPath = uploadResult.photoPath;
        } catch {
          // The edit can still proceed without a photo.
          showToast({ message: "Photo upload failed — saving other changes.", kind: 'info' });
          resolvedPhotoPath = sent.existingPhotoPath;
        }
      }

      const body: UpdateChoreRequest = {
        name: trimmed,
        description: sent.description.trim() || null,
        // Phase 13: send the multi-select membership set. Empty selection clears to General.
        roomIds: sent.roomIds,
        recurrenceMode: recurrence.mode,
        intervalDays: recurrence.intervalDays,
        // One-off due date: pass the date input's "YYYY-MM-DD" straight through as
        // anchorDate (no Date construction — MN9). Recurring cadences send null; the
        // server manages their anchor dates.
        anchorDate: sent.cadence === 'once' ? sent.dueDate || null : null,
        daysOfWeek: recurrence.daysOfWeek,
        dayOfMonth: null,
        effortTier: sent.effort,
        icon: sent.choreIcon,
        ownerUserId: sent.ownerUserId,
        requiredCount: sent.requiredCount,
        version: chore.version,
        photoPath: resolvedPhotoPath,
        // Next-due floor (snooze). For a recurring chore it's the "Next due date" field above (blank ⇒ clear).
        // For a OneOff there is no floor field — the "Due date" (anchorDate) IS the reschedule lever (sheet
        // header note): so when the user CHANGES the due date, clear any existing floor so the new date is
        // authoritative (the calculator uses SnoozedUntil ?? AnchorDate — a stale floor would otherwise silently
        // override the edit). When the due date is untouched, preserve the floor so an unrelated edit (e.g. a
        // rename) never drops a card-set snooze. Plain string compare of the date inputs — no Date math (MN4).
        snoozedUntil:
          recurrence.mode === 'OneOff'
            ? onceSnoozeToSave(chore, sent.dueDate)
            : nextDueToSave(chore, sent.nextDueDate),
      };

      // Snapshot the roster BEFORE the save so the multi-person reconcile diffs
      // against the chore's pre-edit roster (the PUT response carries an empty one).
      const originalRoster = chore.roster.map((m) => ({ userId: m.userId, state: m.state }));

      const edited = await boardStore.edit(chore.id, body);
      // Never run the assignment step after an edit that didn't go through (council r6, quest 41337b6f):
      // a conflict/rejection keeps the chore pending until its board refresh lands, so the step would
      // only be skipped silently.
      //  • conflict — someone else changed the chore. Resending this form under the new token would undo
      //    their change unseen, so it is rebased onto the refreshed chore and the person saves again.
      //  • rejected, or the chore has left the board — close; the store has toasted and refreshed.
      //  • failed (5xx / network) — nothing was written, the token is still current: stay open, retry.
      //  • skipped — a write on this chore is still in flight: stay open, say so.
      if (edited === 'conflict' && (await rebase(chore))) return;
      if (edited === 'conflict' || edited === 'rejected') {
        onClose();
        return;
      }
      if (edited !== 'ok') {
        if (edited === 'skipped') {
          showToast({ message: 'That chore is still saving — try again in a moment.', kind: 'info' });
        }
        return;
      }

      // Assignment isn't part of the PUT contract — it moves via the dedicated
      // claim/hand-off + roster endpoints. Apply it AFTER the metadata save:
      // boardStore.edit just refreshed this chore's version in the board, so the
      // follow-on read carries a fresh xmin (no self-409).
      if (sent.requiredCount === 1) {
        // Single-person: a member target lands a deliberate Assigned via hand-off;
        // clearing back to "Up for grabs" returns a held chore to the pile.
        const currentAssignee =
          chore.assignmentKind !== 'none' ? (chore.assigneeUserId ?? null) : null;
        if (sent.assignTo !== currentAssignee) {
          if (sent.assignTo === null) {
            if (currentAssignee !== null) await boardStore.handOff(chore.id, null);
          } else {
            await boardStore.handOff(chore.id, sent.assignTo);
          }
        }
      } else {
        // Multi-person: reconcile the named roster to the chosen set (adds/removes
        // via the roster endpoints, diffed against the pre-edit roster). The loop waits out a
        // conflicted/rejected op's refresh before the next one, so none is skipped.
        await boardStore.applyRosterSelection(chore.id, originalRoster, sent.assignedUserIds);
      }

      // Close even when an assignment op didn't go through: its own toast says so, and the edit has
      // advanced the chore's version, so this form could no longer be resubmitted safely (slim-review on
      // fca#158 — a kept-open sheet would 409 on every retry, or overwrite under a rebased token).
      onClose();
    } finally {
      submitting = false;
    }
  }

  async function handleDelete() {
    if (!chore || deleting) return;
    deleting = true;
    try {
      // Optimistic removal + rollback/reconcile + error toast all live in the store.
      await boardStore.remove(chore.id);
      onClose();
    } finally {
      deleting = false;
    }
  }
</script>

<!-- The target check: a cancelled photo picker sends its own `cancel` up through here. -->
<dialog bind:this={dialogEl} oncancel={(e) => e.target === dialogEl && submitting && e.preventDefault()} onclose={onClose} class="form-sheet">
  <form method="dialog" onsubmit={handleSubmit}>
    <header>
      <h2>Edit chore</h2>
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

      <label class="field">
        <span>Description (optional)</span>
        <input
          type="text"
          bind:value={description}
          autocomplete="off"
          placeholder="Any extra detail…"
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
            Next due date (snooze floor). Recurring-only: a OneOff uses its Due date
            above. Sent as snoozedUntil in the PUT; the date input's "YYYY-MM-DD" is
            passed straight through (MN4 — no Date construction). Clearing it un-snoozes.
          -->
          <label class="field">
            <span>Next due date (optional)</span>
            <input type="date" bind:value={nextDueDate} aria-label="Next due date" min={minFloorDate()} />
          </label>
          <p class="hint">
            Setting a next-due date doesn't change the schedule — this chore will still come due on its normal
            recurring day(s) from then on.
          </p>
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
        <legend>Minder (optional)</legend>
        <div class="choices wrap" role="group" aria-label="Minder">
          <button
            type="button"
            aria-pressed={ownerUserId === null}
            onclick={() => (ownerUserId = null)}
          >
            No minder
          </button>
          {#each minderChoices as member (member.userId)}
            <button
              type="button"
              aria-pressed={ownerUserId === member.userId}
              onclick={() => (ownerUserId = member.userId)}
            >
              {member.displayName}
            </button>
          {/each}
        </div>
      </fieldset>

      <!--
        Assignment is applied through the dedicated assignment endpoints on save
        (handleSubmit), NOT the PUT body — so the assignment trio / roster events
        stay the single source of truth.
          • single-person (requiredCount === 1): "Assign to" one member, via hand-off.
          • multi-person (requiredCount > 1): "Assign people", reconciled against the
            chore's named roster via roster assign/leave.
        The field tracks the LIVE requiredCount, so flipping "How many people?"
        above swaps which picker shows.
      -->
      {#if requiredCount === 1}
        <fieldset class="field">
          <legend>Assign to (optional)</legend>
          <div class="choices wrap" role="group" aria-label="Assign to">
            <button
              type="button"
              aria-pressed={assignTo === null}
              onclick={() => (assignTo = null)}
            >
              Up for grabs
            </button>
            {#each assigneeChoices as member (member.userId)}
              <button
                type="button"
                aria-pressed={assignTo === member.userId}
                onclick={() => (assignTo = member.userId)}
              >
                {member.displayName}
              </button>
            {/each}
          </div>
          <p class="hint">Pin this on one person, or leave it up for grabs for anyone to claim.</p>
        </fieldset>
      {:else}
        <fieldset class="field">
          <legend>Assign people (optional)</legend>
          <div class="choices wrap" role="group" aria-label="Assign people">
            {#each rosterChoices as member (member.userId)}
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
            Name who's on this one — assigning is a suggestion: anyone can still join (“I'm in”) or
            step off. Removing someone else needs you to be the chore's minder or creator.
          </p>
        </fieldset>
      {/if}

      {#if chore}
        <fieldset class="field">
          <legend>Checklist (optional)</legend>
          {#if liveSubtasks.length > 0}
            <ul class="items">
              {#each liveSubtasks as s (s.id)}
                <li>
                  <input
                    type="text"
                    class="entry"
                    value={s.title}
                    autocomplete="off"
                    aria-label="Checklist item"
                    onblur={(e) => renameSubtaskItem(s.id, (e.currentTarget as HTMLInputElement).value)}
                    onkeydown={(e) => {
                      if (e.key === 'Enter') {
                        e.preventDefault();
                        (e.currentTarget as HTMLInputElement).blur();
                      }
                    }}
                  />
                  <button
                    type="button"
                    class="drop"
                    onclick={() => boardStore.removeSubtask(chore.id, s.id)}
                    title="Remove this item"
                    aria-label="Remove {s.title}"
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
                  addSubtaskItem();
                }
              }}
            />
            <button
              type="button"
              class="b-plain"
              onclick={addSubtaskItem}
              disabled={!newSubtaskTitle.trim()}
            >
              Add
            </button>
          </div>
          <p class="hint">
            A quick checklist for this chore — anyone can tick items off from the card. It's optional and
            never needed to finish the chore.
          </p>
        </fieldset>
      {/if}

      <label class="field">
        <span>Photo (optional)</span>
        {#if existingPhotoPath && !newPhotoFile}
          <p class="hint">Photo attached — pick a new file to replace it.</p>
        {/if}
        <input type="file" accept="image/*" onchange={onPhotoChange} />
        {#if newPhotoFile}
          <span class="hint">{newPhotoFile.name} (will replace existing)</span>
        {/if}
      </label>

      {#if localError}
        <p class="problem" role="alert">{localError}</p>
      {/if}
    </div>

    {#if conflict}
      <p class="problem" role="alert">{conflict}</p>
    {/if}

    <footer>
      {#if confirmingDelete}
        <span role="alert">Delete this chore? This can't be undone.</span>
        <button
          type="button"
          class="b-plain"
          onclick={() => (confirmingDelete = false)}
          disabled={deleting}
        >
          Keep it
        </button>
        <button type="button" class="b-danger" onclick={handleDelete} disabled={deleting}>
          {deleting ? 'Deleting…' : 'Delete'}
        </button>
      {:else}
        <button
          type="button"
          class="b-text danger"
          onclick={() => (confirmingDelete = true)}
          disabled={submitting}
        >
          Delete
        </button>
        <button type="button" class="b-plain" onclick={dismiss} disabled={submitting}>
          Cancel
        </button>
        <button type="submit" class="b-now" disabled={submitting || !name.trim()}>
          {submitting ? 'Saving…' : 'Save changes'}
        </button>
      {/if}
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
