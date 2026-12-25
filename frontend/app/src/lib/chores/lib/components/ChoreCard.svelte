<script lang="ts">
  import type { ChoreDto, ChoreSubtaskDto, ColorTier, DueState, EffortTier, RecurrenceMode, RosterState } from '../types';
  import { boardStore, memberFor, roomFor } from '../state.svelte';
  import { showPhoto } from '../lightbox.svelte';
  import MemberAvatar from '#lib/shared/MemberAvatar.svelte';
  import Icon from '#lib/shell/Icon.svelte';
  import { dndzone, type DndEvent } from 'svelte-dnd-action';
  import { dropReplayedClick } from '#lib/shared/dnd.ts';
  import { smallPhoto } from '#lib/shared/smallPhoto.ts';
  import { dropSecondTap } from '#lib/shared/tap.ts';

  // One chore as a row: what it is, when, who has it, and the one thing you would do with it next. The
  // rest (checklist, passing it on, snoozing, editing) opens under it.
  //
  // Dueness and decay are the server's (`dueState`, `colorTier`); nothing here works them out, and no Date
  // is ever built from a bare 'YYYY-MM-DD'. Each action calls a handler; the parent does the optimistic
  // write and settles conflicts. Controls are off while one is in flight (`pending`).

  interface Props {
    chore: ChoreDto;
    /** The viewing user's id, to label "you" on owner/assignee. */
    currentUserId: number;
    /** True while a mutation for this chore is in flight (disables controls). */
    pending?: boolean;
    /**
     * Show the room locator chip (which room this chore lives in). True for the
     * cross-room lenses (Needs-attention / Up-for-grabs / Mine); the Rooms lens
     * passes false since its cards are already grouped under a room header.
     */
    showRoom?: boolean;
    onClaim?: (chore: ChoreDto) => void;
    onDrop?: (chore: ChoreDto) => void;
    onComplete?: (chore: ChoreDto) => void;
    onHandOff?: (chore: ChoreDto) => void;
    /** Take a chore held by someone else — assign it to the current user (one tap). */
    onTake?: (chore: ChoreDto) => void;
    /** Assign an up-for-grabs chore to a chosen member (opens the member picker). */
    onAssign?: (chore: ChoreDto) => void;
    /** Commit ("I'm in") on a multi-person chore's roster. */
    onCommit?: (chore: ChoreDto) => void;
    /** Leave ("Not me") a multi-person chore's roster. */
    onLeave?: (chore: ChoreDto) => void;
    /** Open the edit sheet for this chore. */
    onEdit?: (chore: ChoreDto) => void;
    /** Snooze / un-snooze this chore. `request.days` = N days from today; `request.until` = explicit
     *  "YYYY-MM-DD"; both omitted ⇒ un-snooze. The server resolves the floor (MN4 — no client date math). */
    onSnooze?: (chore: ChoreDto, request: { days?: number; until?: string | null }) => void;
  }

  let {
    chore,
    currentUserId,
    pending = false,
    showRoom = true,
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

  // The row says the effort in a word when it isn't the usual one; opened, it says it always, with its points.
  const EFFORT_LABEL: Record<EffortTier, string> = {
    Quick: 'Quick',
    Standard: 'Standard',
    BigJob: 'Big job',
  };

  // ── Dueness pill copy (actionable server `dueState` only) ───────────────
  const ACTIONABLE_DUE_LABEL: Partial<Record<DueState, string>> = {
    overdue: 'Overdue',
    dueToday: 'Due today',
  };

  let effortLabel = $derived(EFFORT_LABEL[chore.effortTier]);
  let effortPointsLabel = $derived(`${chore.effortPoints} pt${chore.effortPoints === 1 ? '' : 's'}`);
  let dueLabel = $derived(ACTIONABLE_DUE_LABEL[chore.dueState] ?? null);

  // colorTier (fresh|mid|due|overdue) is the decay accent — server-computed.
  let tier = $derived<ColorTier>(chore.colorTier);

  let owner = $derived(memberFor(chore.ownerUserId));
  let assignee = $derived(memberFor(chore.assigneeUserId));

  // ── Room locator chips (which room(s) this chore lives in) ───────────────
  // Phase 13: a chore can belong to 0..N rooms → 0..N chips, resolved off the
  // board rollups in the template. Rendered only in the cross-room lenses
  // (showRoom); the Rooms lens groups cards under a room header already. Each id
  // is resolved + guarded in the template (skip an unresolved/stale room id).

  let isUnclaimed = $derived(chore.assignmentKind === 'none' || chore.isClaimStale);
  let isClaimed = $derived(chore.assignmentKind === 'claimed' && !chore.isClaimStale);
  let isAssigned = $derived(chore.assignmentKind === 'assigned');

  // ── Multi-person named roster (rework) ───────────────────────────────────
  // SERVER fields only (MN3 — no client count/membership math). `roster` carries
  // each member's derived state (assigned/in/done); `completedCount`/`requiredCount`
  // are the authoritative "k of X" gate (fresh — the store reconciles via the board
  // GET after each mutation). The viewer's OWN roster state drives which actions show.
  let isMultiPerson = $derived(chore.requiredCount > 1);
  let myRosterState = $derived<RosterState | null>(
    chore.roster.find((m) => m.userId === currentUserId)?.state ?? null,
  );
  let iAmDone = $derived(myRosterState === 'done');
  let onRoster = $derived(myRosterState !== null);
  let rosterMembers = $derived(
    chore.roster.map((m) => ({ userId: m.userId, state: m.state, member: memberFor(m.userId) })),
  );

  const ROSTER_LABEL: Record<RosterState, string> = {
    assigned: 'Assigned',
    in: "I'm in",
    done: 'Done',
  };
  const ROSTER_GLYPH: Record<RosterState, string> = {
    assigned: '○',
    in: '●',
    done: '✓',
  };

  // ── Who can do what (drives the action buttons) ──────────────────────────
  // The viewing user "holds" the chore when they're the active (non-stale)
  // assignee. Drop is Claimed-only (a deliberate Assigned chore can't be
  // dropped — WP-04). The holder can hand off; ANYONE can take a chore held by
  // someone else or reassign it — the service has no holder guard on hand-off
  // ("anyone can reassign, no roles", ChoreService.HandOffAsync). Done is
  // available on any non-pile chore (any member may complete — WP-04 M8).
  let heldByMe = $derived(
    chore.assigneeUserId === currentUserId &&
      (isClaimed || isAssigned),
  );
  // Held (fresh, non-stale) by another member — surfaces Take it / Reassign so
  // you can grab or pass a chore without coordinating with the current holder.
  let heldByOther = $derived(!isUnclaimed && !heldByMe);
  let canDrop = $derived(heldByMe && isClaimed);

  // ── Recurrence hint (human, derived from the plain-string union) ─────────
  const RECURRENCE_HINT: Record<RecurrenceMode, string> = {
    OneOff: 'One-off',
    Fixed: 'Scheduled',
    Flexible: 'Recurring',
  };
  let recurrenceHint = $derived(RECURRENCE_HINT[chore.recurrenceMode]);

  // ── Display-only date formatting (safe: full ISO-8601 UTC strings) ───────
  // NEVER `new Date('YYYY-MM-DD')`. lastCompletedAt is a moment, shown in the
  // viewer's zone; the due day is the household's calendar date (formatDate).
  function formatDay(iso: string | null): string | null {
    if (!iso) return null;
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return null;
    return d.toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
  }

  /** "Jun 12" from a "YYYY-MM-DD": built from its parts and read back in UTC, so the viewer's zone can't move it. */
  function formatDate(date: string | null): string | null {
    if (!date) return null;
    const [y, m, d] = date.split('-').map(Number);
    return new Date(Date.UTC(y, m - 1, d)).toLocaleDateString(undefined, { month: 'short', day: 'numeric', timeZone: 'UTC' });
  }

  let nextDueLabel = $derived(formatDate(chore.nextDueOn));
  let lastDoneLabel = $derived(formatDay(chore.lastCompletedAt));

  function nameOf(userId: number | null, displayName: string | null): string {
    if (userId != null && userId === currentUserId) return 'You';
    return displayName ?? 'Someone';
  }

  // ── Checklist / subtasks (Phase 14 — momentum aid, NEVER gates completion) ─
  // Rendered only when the chore already has at least one item; the FIRST item
  // is added from the edit sheet. All ops go straight to the versionless store
  // path (boardStore.{toggle,remove,add}Subtask) — last-write-wins, no version,
  // and they never disable the chore's own controls. No dueness/Date here.
  let subtasks = $derived(chore.subtasks);
  let hasChecklist = $derived(subtasks.length > 0);
  let doneCount = $derived(subtasks.filter((s) => s.isDone).length);
  let totalCount = $derived(subtasks.length);

  /** The row is open: everything about the chore, and everything else that can be done with it. */
  let open = $state(false);
  /** Inline "add item" draft for the expanded checklist. */
  let newItemTitle = $state('');

  function submitNewItem() {
    const title = newItemTitle.trim();
    if (!title) return;
    boardStore.addSubtask(chore.id, title);
    newItemTitle = '';
  }

  // ── Drag-reorder (svelte-dnd-action — the room-manager house pattern) ──────
  // A local working list re-synced from the chore's subtasks except while a drag
  // is in flight (a guard so a mid-drag board reload can't clobber the order). On
  // drop we persist the new order via the versionless bulk reorder store path.
  let checkRows = $state<ChoreSubtaskDto[]>([]);
  let draggingChecklist = $state(false);
  $effect(() => {
    if (!draggingChecklist) checkRows = [...subtasks];
  });

  function handleChecklistConsider(e: CustomEvent<DndEvent<ChoreSubtaskDto>>) {
    draggingChecklist = true;
    checkRows = e.detail.items;
  }
  async function handleChecklistFinalize(e: CustomEvent<DndEvent<ChoreSubtaskDto>>) {
    checkRows = e.detail.items;
    const ordered = checkRows.map((s) => s.id);
    try {
      await boardStore.reorderSubtasks(chore.id, ordered);
    } finally {
      // Release the guard last so the resync lands on the persisted order.
      draggingChecklist = false;
    }
  }

  /** "Who ticked it" label for a done item — the member's initials (tooltip = name + when). */
  function actorLabel(s: ChoreSubtaskDto): { initials: string; tooltip: string } | null {
    if (!s.isDone || s.completedByUserId == null) return null;
    const member = memberFor(s.completedByUserId);
    if (!member) return null;
    const when = formatDay(s.completedAt);
    const you = s.completedByUserId === currentUserId;
    const name = you ? 'you' : member.displayName;
    return { initials: member.initials, tooltip: when ? `Done by ${name} · ${when}` : `Done by ${name}` };
  }

  // ── Snooze / set-next-due (board quick-snooze) ───────────────────────────
  // The "Snooze" button reveals a small preset row; a preset or a picked date
  // calls onSnooze with the RAW request — the server resolves the floor date in
  // the household timezone (MN4 — NO client date math, no min/default computed
  // here). The chip (when isSnoozed) binds the server `nextDueAt` (the
  // schedule-aware RESUME date), never snoozedUntil.
  let snoozeOpen = $state(false);

  function doSnooze(request: { days?: number; until?: string | null }) {
    onSnooze?.(chore, request);
    snoozeOpen = false;
  }

  function onPickDate(e: Event) {
    const input = e.currentTarget as HTMLInputElement;
    const value = input.value; // raw "YYYY-MM-DD" — sent unchanged; server validates > today
    if (value) doSnooze({ until: value });
  }

  let rooms = $derived(showRoom ? chore.roomIds.map(roomFor).filter((r) => r != null) : []);
</script>

{#snippet button(action: string, label: string, run: () => void, title: string, main = false)}
  <button type="button" class="btn" class:main data-action={action} onclick={run} disabled={pending} {title}>{label}</button>
{/snippet}

<article class="chore" class:pending class:open aria-label={chore.name} aria-busy={pending}>
  <div class="row">
    <button type="button" class="what" aria-expanded={open} onclick={() => (open = !open)}>
      <span class="icon" aria-hidden="true">
        {#if chore.photoPath}<img src={smallPhoto(chore.photoPath)} alt="" loading="lazy" />{:else}{chore.icon || '•'}{/if}
      </span>
      <span class="words">
        <span class="name">{chore.name}</span>
        <span class="line">
          {#if dueLabel}
            <span class="due due-{tier}">{dueLabel}</span>
          {:else if chore.isSnoozed}
            <span>Snoozed{#if nextDueLabel}, due {nextDueLabel}{/if}</span>
          {:else if nextDueLabel}
            <span>Next: {nextDueLabel}</span>
          {:else if lastDoneLabel}
            <span>Done {lastDoneLabel}</span>
          {/if}
          {#if isMultiPerson}<span>{chore.completedCount} of {chore.requiredCount} done</span>{/if}
          {#if hasChecklist}<span class="checks"><Icon name="check" size={15} weight={2.6} /> {doneCount}/{totalCount}</span>{/if}
          {#each rooms.slice(0, -1) as room (room.roomId)}<span>{room.name}</span>{/each}
          <span class="last">
            {#if rooms.length}<span>{rooms[rooms.length - 1].name}</span>{/if}
            {#if chore.effortTier !== 'Standard'}<span class="weight" title="Effort: {effortLabel}, {effortPointsLabel}">{effortLabel}</span>{/if}
          </span>
        </span>
      </span>
      {#if isMultiPerson}
        <span class="who">
          {#each rosterMembers as r (r.userId)}
            {#if r.member}
              <span class="member member-{r.state}" title="{nameOf(r.userId, r.member.displayName)}: {ROSTER_LABEL[r.state]}">
                <MemberAvatar name={r.member.displayName} initials={r.member.initials} pictureUrl={r.member.pictureUrl} size={30} relation={ROSTER_LABEL[r.state]} />
                {#if r.state === 'done'}<span class="badge"><Icon name="check" size={11} weight={3.4} /></span>{/if}
              </span>
            {/if}
          {/each}
        </span>
      {:else if (isClaimed || isAssigned) && assignee}
        <span class="who">
          <MemberAvatar
            name={assignee.displayName}
            initials={assignee.initials}
            pictureUrl={assignee.pictureUrl}
            size={30}
            relation={isClaimed ? 'Claimed by' : 'Assigned to'}
          />
        </span>
      {/if}
    </button>

    <div class="do" onclickcapture={dropSecondTap}>
      {#if isMultiPerson}
        {#if iAmDone}
          <span class="yours"><Icon name="check" size={18} weight={2.8} /> You're done</span>
        {:else if myRosterState === 'in'}
          {@render button('complete', 'Done', () => onComplete?.(chore), 'Mark your part done', true)}
        {:else}
          {@render button('commit', onRoster ? "I'm in" : "I'll help", () => onCommit?.(chore), onRoster ? "Confirm you're in" : "Join in — I'll help")}
        {/if}
      {:else if isUnclaimed}
        {@render button('claim', 'Claim', () => onClaim?.(chore), 'Claim this chore')}
      {:else}
        {@render button('complete', 'Done', () => onComplete?.(chore), 'Mark this chore done', heldByMe)}
      {/if}
    </div>
  </div>

  {#if open}
    <div class="more">
      {#if chore.description}<p class="about">{chore.description}</p>{/if}
      <ul class="facts">
        <li>{effortLabel}, {effortPointsLabel}</li>
        <li>{recurrenceHint}</li>
        {#if lastDoneLabel}<li title="Last done {lastDoneLabel}">Done {lastDoneLabel}</li>{/if}
        {#if owner}<li title="Makes sure this gets done">Minder: {nameOf(chore.ownerUserId, owner.displayName)}</li>{/if}
        {#if isMultiPerson && rosterMembers.length === 0}<li>Needs {chore.requiredCount} — no one yet</li>{/if}
        {#if isUnclaimed && !isMultiPerson}<li>Up for grabs</li>{/if}
      </ul>
      {#if chore.photoPath}
        <button type="button" class="photo" data-action="photo" onclick={() => showPhoto(chore.photoPath, chore.name)} aria-label="View photo for {chore.name}">
          <img src={smallPhoto(chore.photoPath)} alt="" loading="lazy" />
        </button>
      {/if}

      {#if hasChecklist}
        <!-- Ticking these never decides whether the chore is done. The add row sits outside the drag zone. -->
        <ul
          class="checklist"
          aria-label="Checklist for {chore.name}"
          use:dndzone={{
            items: checkRows,
            type: `subtasks-${chore.id}`,
            flipDurationMs: 150,
            dropTargetStyle: {},
            delayTouchStart: 250,
          }}
          onclickcapture={dropReplayedClick}
          onconsider={handleChecklistConsider}
          onfinalize={handleChecklistFinalize}
        >
          {#each checkRows as s (s.id)}
            {@const actor = actorLabel(s)}
            <li class:ticked={s.isDone}>
              <button
                type="button"
                class="tick-row"
                data-action="subtask-toggle"
                aria-pressed={s.isDone}
                onclick={() => boardStore.toggleSubtask(chore.id, s.id, !s.isDone)}
                title={s.isDone ? 'Mark not done' : 'Mark done'}
              >
                <span class="tick"><Icon name="check" size={15} weight={3} /></span>
                <span>{s.title}</span>
              </button>
              {#if actor}<span class="by" title={actor.tooltip}>{actor.initials}</span>{/if}
              <button
                type="button"
                class="drop"
                data-action="subtask-remove"
                onclick={() => boardStore.removeSubtask(chore.id, s.id)}
                title="Remove this item"
                aria-label="Remove {s.title}"
              >
                <Icon name="close" size={18} />
              </button>
            </li>
          {/each}
        </ul>
        <div class="add">
          <input
            type="text"
            bind:value={newItemTitle}
            autocomplete="off"
            placeholder="Add an item…"
            aria-label="Add a checklist item"
            onkeydown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault();
                submitNewItem();
              }
            }}
          />
          <button type="button" data-action="subtask-add" onclick={submitNewItem} disabled={!newItemTitle.trim()} aria-label="Add checklist item">
            <Icon name="add" size={20} weight={2.3} />
          </button>
        </div>
      {/if}

      <div class="actions" onclickcapture={dropSecondTap}>
        {#if isMultiPerson}
          {#if !iAmDone && myRosterState !== 'in'}
            {@render button('complete', 'Mark my part done', () => onComplete?.(chore), 'Mark your part done')}
          {/if}
          {#if !iAmDone && onRoster}
            {@render button('leave', 'Not me', () => onLeave?.(chore), "I can't do this one — take me off")}
          {/if}
        {:else if isUnclaimed}
          {#if onAssign}{@render button('assign', 'Assign', () => onAssign?.(chore), 'Assign this chore to someone')}{/if}
        {:else if heldByMe}
          {@render button('handoff', 'Hand off', () => onHandOff?.(chore), 'Hand off or release this chore')}
          {#if canDrop}{@render button('drop', 'Drop', () => onDrop?.(chore), 'Put this chore back in the pile')}{/if}
        {:else if heldByOther}
          {@render button('take', 'Take it', () => onTake?.(chore), 'Take this chore — claim it for yourself')}
          {@render button('handoff', 'Reassign', () => onHandOff?.(chore), 'Reassign this chore to someone else or release it')}
        {/if}
        {#if onSnooze}
          {#if chore.isSnoozed}
            {@render button('unsnooze', 'Un-snooze', () => doSnooze({ until: null }), 'Un-snooze — make this active again now')}
          {:else}
            <button
              type="button"
              class="btn"
              data-action="snooze"
              onclick={() => (snoozeOpen = !snoozeOpen)}
              disabled={pending}
              aria-expanded={snoozeOpen}
              title="Snooze — not today">Snooze</button
            >
          {/if}
        {/if}
        {#if onEdit}
          <button type="button" class="btn" data-action="edit" onclick={() => onEdit?.(chore)} disabled={pending} title="Edit this chore" aria-label="Edit {chore.name}">
            <Icon name="edit" size={18} />
          </button>
        {/if}
      </div>

      {#if onSnooze && snoozeOpen && !chore.isSnoozed}
        <!-- The server adds the days to today in the household's timezone, and checks a picked date. -->
        <div class="actions" role="group" aria-label="Snooze until">
          <button type="button" class="btn" onclick={() => doSnooze({ days: 1 })} disabled={pending}>Tomorrow</button>
          <button type="button" class="btn" onclick={() => doSnooze({ days: 3 })} disabled={pending}>3 days</button>
          <button type="button" class="btn" onclick={() => doSnooze({ days: 7 })} disabled={pending}>1 week</button>
          <label class="date">
            Pick a date
            <input type="date" onchange={onPickDate} disabled={pending} aria-label="Snooze until a date" />
          </label>
        </div>
      {/if}
    </div>
  {/if}
</article>

<style>
  .chore {
    min-width: 0;
    background: var(--paper);
  }
  .pending {
    opacity: 0.6;
  }
  .row {
    display: flex;
    align-items: center;
    padding-right: 12px;
  }
  .what {
    display: flex;
    align-items: center;
    gap: 12px;
    flex: 1;
    align-self: stretch;
    min-width: 0;
    min-height: 66px;
    padding: 0 10px 0 0;
    border: none;
    background: none;
    color: inherit;
    font: inherit;
    text-align: left;
    cursor: pointer;
  }
  .icon {
    display: grid;
    place-items: center;
    flex: none;
    align-self: stretch;
    width: 58px;
    background: var(--recess);
    font-size: 1.5rem;
    line-height: 1;
    overflow: hidden;
  }
  .icon img {
    width: 100%;
    height: 100%;
    max-height: 100px;
    object-fit: cover;
  }
  .words {
    display: flex;
    flex-direction: column;
    gap: 3px;
    flex: 1;
    min-width: 0;
    padding: 9px 0;
  }
  .name {
    font-size: 1.0625rem;
    font-weight: 600;
    line-height: 1.2;
    overflow-wrap: anywhere;
  }
  .what:hover .name {
    text-decoration: underline;
    text-underline-offset: 3px;
  }
  .line {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 1px 10px;
    color: var(--text-soft);
    font-size: 0.9375rem;
    font-weight: 500;
    line-height: 1.3;
  }
  .due {
    color: var(--text);
    font-weight: 600;
  }
  .due-due {
    color: var(--color-warning);
  }
  .due-overdue {
    color: var(--danger);
  }
  .checks {
    display: inline-flex;
    align-items: center;
    gap: 3px;
  }
  /* The effort stays with the last room when the line wraps. */
  .last {
    display: inline-flex;
    align-items: center;
    gap: 10px;
    min-width: 0;
  }
  .weight {
    flex: none;
  }
  .hidden {
    position: absolute;
    width: 1px;
    height: 1px;
    overflow: hidden;
    clip-path: inset(50%);
  }
  .who {
    display: flex;
    flex: none;
  }
  .member {
    position: relative;
    display: flex;
    border-radius: 50%;
    box-shadow: 0 0 0 2px var(--paper);
  }
  .member + .member {
    margin-left: -8px;
  }
  .member-assigned {
    filter: saturate(0.35) opacity(0.65);
  }
  .badge {
    position: absolute;
    right: -3px;
    bottom: -3px;
    display: grid;
    place-items: center;
    width: 16px;
    height: 16px;
    border-radius: 50%;
    background: var(--color-success);
    color: var(--paper);
  }
  .do {
    flex: none;
  }
  .yours {
    display: inline-flex;
    align-items: center;
    gap: 5px;
    padding: 0 8px;
    color: var(--color-success);
    font-weight: 620;
  }
  .btn {
    display: inline-grid;
    place-items: center;
    min-width: 76px;
    min-height: 44px;
    padding: 0 18px;
    border: none;
    border-radius: 8px;
    background: var(--recess);
    color: var(--text);
    font: inherit;
    font-weight: 600;
    white-space: nowrap;
    cursor: pointer;
  }
  .btn:hover:not(:disabled) {
    background: var(--recess-deep);
  }
  .btn.main {
    background: var(--now);
    color: var(--on-now);
  }
  .btn.main:hover:not(:disabled) {
    background: var(--now-raised);
  }
  .btn:disabled {
    cursor: default;
  }

  .more {
    display: flex;
    flex-direction: column;
    gap: 12px;
    padding: 14px 16px 16px 78px;
  }
  .about {
    margin: 0;
    line-height: 1.4;
  }
  .facts {
    display: flex;
    flex-wrap: wrap;
    gap: 2px 18px;
    margin: 0;
    padding: 0;
    color: var(--text-soft);
    font-size: 0.96rem;
    list-style: none;
  }
  .photo {
    width: 132px;
    padding: 0;
    border: none;
    border-radius: 8px;
    background: none;
    line-height: 0;
    cursor: zoom-in;
    overflow: hidden;
  }
  .photo img {
    width: 100%;
    aspect-ratio: 4 / 3;
    object-fit: cover;
  }
  .checklist {
    margin: 0;
    padding: 0;
    list-style: none;
  }
  .checklist li {
    display: flex;
    align-items: center;
    background: var(--paper);
  }
  .tick-row {
    display: flex;
    align-items: center;
    gap: 11px;
    flex: 1;
    min-width: 0;
    min-height: 44px;
    padding: 4px 0;
    border: none;
    background: none;
    color: inherit;
    font: inherit;
    text-align: left;
    overflow-wrap: anywhere;
    cursor: pointer;
  }
  .tick {
    display: grid;
    place-items: center;
    flex: none;
    width: 25px;
    height: 25px;
    border-radius: 50%;
    box-shadow: inset 0 0 0 2px var(--color-line-strong);
    color: transparent;
  }
  .ticked .tick {
    background: var(--color-success);
    box-shadow: none;
    color: var(--paper);
  }
  .ticked .tick-row {
    color: var(--text-soft);
    text-decoration: line-through;
  }
  .by {
    color: var(--text-soft);
    font-size: 0.88rem;
    font-weight: 600;
  }
  .drop {
    display: grid;
    place-items: center;
    width: 44px;
    height: 44px;
    margin-right: -10px;
    padding: 0;
    border: none;
    border-radius: 8px;
    background: none;
    color: var(--text-soft);
    cursor: pointer;
  }
  .drop:hover {
    color: var(--danger);
  }
  .add {
    display: flex;
    gap: 8px;
  }
  .add input,
  .date input {
    min-height: 44px;
    padding: 0 14px;
    border: none;
    border-radius: 8px;
    background: var(--ground);
    color: inherit;
    font: inherit;
  }
  .add input {
    flex: 1;
    min-width: 0;
  }
  .add button {
    display: grid;
    place-items: center;
    width: 44px;
    height: 44px;
    padding: 0;
    border: none;
    border-radius: 8px;
    background: var(--recess);
    color: inherit;
    cursor: pointer;
  }
  .add button:disabled {
    color: var(--color-text-disabled);
    cursor: default;
  }
  .actions {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px;
  }
  .actions .btn {
    min-width: 44px;
  }
  .date {
    display: inline-flex;
    align-items: center;
    gap: 10px;
    padding-left: 6px;
    font-weight: 600;
  }
  @media (max-width: 959.98px) {
    .chore {
      border-radius: 0;
    }
    .more {
      padding: 14px 16px 16px;
    }
  }
</style>
