<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Complete dialog (WP-07, D7). Shown ONLY for multi-person (co-sign) chores
  // — `requiredCount > 1`. Mirrors the HandOffPicker modal pattern: a styled
  // <dialog> hosted in App.svelte, opened via the card's `onComplete` callback.
  //
  // It lets the present member record who marked the chore done — themselves
  // (prefilled) plus, optionally, another household member who's also present
  // (the escape hatch that satisfies the count in one action). Members already
  // in `contributorUserIds` have signed THIS occurrence already; they're shown
  // checked + disabled (D6 distinctness — the server dedupes regardless).
  //
  // v1 is participant selection ONLY — there is no completion note/photo UI in
  // the app today, so adding one is out of scope (WP-07 boundary).
  //
  // SERVER fields only (MN3): `completedCount`/`requiredCount`/`contributorUserIds`
  // come straight off the chore DTO; no client count/membership math.
  // ───────────────────────────────────────────────────────────────────────
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { ChoreDto, MemberDto } from '../types';
  import { memberFor } from '../state.svelte';
  import MemberAvatar from '#lib/shared/MemberAvatar.svelte';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    /** The target co-sign chore (null while closed). Drives the heading + progress. */
    chore: ChoreDto | null;
    members: MemberDto[];
    /** The viewing user's id — prefilled as a participant. */
    currentUserId: number;
    onClose: () => void;
    /** The chosen NEW participant ids (current user + any newly selected; never the already-in). */
    onSubmit: (participantUserIds: number[]) => void;
  }

  let { open, chore, members, currentUserId, onClose, onSubmit }: Props = $props();

  let dialogEl: HTMLDialogElement | null = $state(null);

  // The members who have already completed THIS occurrence — the roster's done members (server field).
  let alreadyIn = $derived<number[]>(
    (chore?.roster ?? []).filter((m) => m.state === 'done').map((m) => m.userId),
  );

  // The members the user can newly select (everyone NOT already in). The
  // current user, if not already in, is prefilled (see `selected` seeding).
  let selectable = $derived(members.filter((m) => !alreadyIn.includes(m.userId)));

  // Newly-selected participant ids (excludes the already-in contributors). A
  // Set swapped by reference so the `$state` reactivity fires.
  let selected = $state(new Set<number>());

  // (Re)seed the selection whenever the dialog opens for a chore: prefill the
  // current user if they haven't already signed. Tracking `open`/`chore` makes
  // this re-run on each open (and on a target change).
  backCloses('complete-chore', () => open, () => onClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      const next = new Set<number>();
      const doneIds = (chore?.roster ?? []).filter((m) => m.state === 'done').map((m) => m.userId);
      if (chore && !doneIds.includes(currentUserId)) {
        next.add(currentUserId);
      }
      selected = next;
      dialogEl.showModal();
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  function toggle(userId: number): void {
    const next = new Set(selected);
    if (next.has(userId)) next.delete(userId);
    else next.add(userId);
    selected = next;
  }

  function nameOf(userId: number): string {
    if (userId === currentUserId) return 'You';
    return memberFor(userId)?.displayName ?? 'Someone';
  }

  // At least the current user (or one newly-selected member) is required to
  // submit. If the user is already in, they must pick someone new.
  let canSubmit = $derived(selected.size > 0);

  function submit(): void {
    if (!canSubmit) return;
    // The server dedupes against existing contributors, but we send only the
    // NEW ids ("who's signing now") — never re-send the already-in.
    onSubmit([...selected]);
  }
</script>

<dialog bind:this={dialogEl} onclose={onClose} class="sh-dialog">
  {#if open && chore}
    <div>
      <h2>Mark done</h2>
      <p>
        “{chore.name}” needs {chore.requiredCount} people — {chore.completedCount} of {chore.requiredCount}
        done. Who's marking it done?
      </p>

      {#if alreadyIn.length > 0}
        <div class="in">
          <span>Already in</span>
          {#each alreadyIn as uid (uid)}
            {@const m = memberFor(uid)}
            <span class="one" title="{nameOf(uid)} has marked this done">
              <MemberAvatar
                name={m?.displayName ?? null}
                initials={m?.initials ?? null}
                pictureUrl={m?.pictureUrl ?? null}
                size={24}
                relation="Marked done by"
              />
              {nameOf(uid)}
            </span>
          {/each}
        </div>
      {/if}

      <div class="people-rows" role="group" aria-label="Who's marking this done">
        {#if selectable.length === 0}
          <p>Everyone has already marked this done.</p>
        {:else}
          {#each selectable as member (member.userId)}
            <label>
              <MemberAvatar
                name={member.displayName}
                initials={member.initials}
                pictureUrl={member.pictureUrl}
                size={36}
                relation="Mark done for"
              />
              <span>{nameOf(member.userId)}</span>
              <input type="checkbox" checked={selected.has(member.userId)} onchange={() => toggle(member.userId)} />
            </label>
          {/each}
        {/if}
      </div>

      <div class="ends">
        <button type="button" class="b-plain" onclick={onClose}>Cancel</button>
        <button type="button" class="b-now" onclick={submit} disabled={!canSubmit}>Mark done</button>
      </div>
    </div>
  {/if}
  <Toasts />
</dialog>

<style>
  .in {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px 14px;
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  .one {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    color: var(--text);
  }
</style>
