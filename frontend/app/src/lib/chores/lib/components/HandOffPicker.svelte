<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Hand-off picker (WP-11). A small modal listing household members so the
  // current holder can pass a chore to someone else — or release it back to the
  // pile ("Leave for anyone"). The parent runs the store `handOff` mutation
  // (optimistic + 409 reconcile) with the chosen target (null ⇒ pile).
  // ───────────────────────────────────────────────────────────────────────
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { MemberDto } from '../types';
  import Icon from '#lib/shell/Icon.svelte';
  import MemberAvatar from '#lib/shared/MemberAvatar.svelte';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    /** Chore name, for the dialog heading. */
    choreName: string;
    members: MemberDto[];
    /** Hide the current holder from the list (no point handing to yourself). */
    excludeUserId?: number | null;
    /**
     * 'handoff' (default) — passing a HELD chore on, with a "Leave for anyone"
     * pile option. 'assign' — pushing an UP-FOR-GRABS chore onto someone; the
     * pile option is hidden (it's already in the pile) and the copy says "Assign".
     * Both call the SAME hand-off mechanism server-side (a member target ⇒ Assigned).
     */
    mode?: 'handoff' | 'assign';
    onClose: () => void;
    /** targetUserId null ⇒ return to the pile ("Leave for anyone"). */
    onSelect: (targetUserId: number | null) => void;
  }

  let { open, choreName, members, excludeUserId = null, mode = 'handoff', onClose, onSelect }: Props =
    $props();

  let dialogEl: HTMLDialogElement | null = $state(null);

  let isAssign = $derived(mode === 'assign');
  let heading = $derived(isAssign ? 'Assign chore' : 'Hand off');
  let subtitle = $derived(
    isAssign
      ? `Pick who should take “${choreName}”.`
      : `Pass “${choreName}” to someone — or leave it for anyone.`,
  );

  let pickable = $derived(members.filter((m) => m.userId !== excludeUserId));

  backCloses('hand-off', () => open, () => onClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      dialogEl.showModal();
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  function choose(targetUserId: number | null) {
    onSelect(targetUserId);
  }
</script>

<dialog bind:this={dialogEl} onclose={onClose} class="sh-dialog">
  <div>
    <h2>{heading}</h2>
    <p>{subtitle}</p>

    <div class="people-rows">
      {#if !isAssign}
        <button type="button" onclick={() => choose(null)}>
          <span class="anyone" aria-hidden="true"><Icon name="people" size={20} /></span>
          <span>Leave for anyone<small>No one gets nagged</small></span>
        </button>
      {/if}
      {#each pickable as member (member.userId)}
        <button type="button" onclick={() => choose(member.userId)}>
          <MemberAvatar
            name={member.displayName}
            initials={member.initials}
            pictureUrl={member.pictureUrl}
            size={36}
            relation={isAssign ? 'Assign to' : 'Hand off to'}
          />
          <span>{member.displayName}</span>
        </button>
      {/each}
    </div>

    <div class="ends"><button type="button" class="b-plain" onclick={onClose}>Cancel</button></div>
  </div>
  <Toasts />
</dialog>

<style>
  .anyone {
    display: grid;
    place-items: center;
    width: 36px;
    height: 36px;
    border-radius: 50%;
    background: var(--paper);
    color: var(--text-soft);
  }
</style>
