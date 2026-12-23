<script lang="ts">
  // Manage Users view (#settings-users-root). Parity with WhitelistAdmin.razor:
  // add-by-email, a member list with "You" + status, and enable/disable/delete.
  // Button visibility mirrors the server guards (self / last-active / last-user);
  // the server is the source of truth (review R-A2) — the client gate is cosmetic.
  import PageHead from '#lib/shell/PageHead.svelte';
  import { onMount } from 'svelte';
  import type { ShellContext, MemberDto } from './lib/types';
  import { membersStore } from './lib/membersStore.svelte';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';

  let { ctx }: { ctx: ShellContext } = $props();

  const store = membersStore;

  onMount(() => {
    void ctx; // host context available; not needed by the store
    store.addError = null;
    void store.load();
  });

  let newEmail = $state('');
  async function add() {
    if (!newEmail.trim()) return;
    if (await store.add(newEmail)) newEmail = '';
  }

  function isSelf(m: MemberDto): boolean {
    return m.userId === store.currentUserId;
  }
  // Disable is offered only for an active member while more than one remains active.
  function canDisable(m: MemberDto): boolean {
    return !isSelf(m) && m.isWhitelisted && store.activeCount > 1;
  }
  function canEnable(m: MemberDto): boolean {
    return !isSelf(m) && !m.isWhitelisted;
  }
  // Delete is offered for a non-self member while more than one user remains.
  function canDelete(m: MemberDto): boolean {
    return !isSelf(m) && store.members.length > 1;
  }

  // Delete confirm.
  let confirmMember = $state<MemberDto | null>(null);
  let confirmMessage = $state('');
  function askDelete(m: MemberDto) {
    confirmMessage =
      `Permanently delete ${m.displayName ?? m.email} (${m.email})? ` +
      `This removes their account from the household. Their recipes and feedback are kept. This can't be undone.`;
    confirmMember = m;
  }
  async function confirmDelete() {
    const target = confirmMember;
    confirmMember = null;
    if (target) await store.remove(target.userId);
  }
</script>

<PageHead title="Manage Family Members" />

{#if store.loading}
  <p class="waiting">Loading…</p>
{:else if store.error}
  <p class="problem" role="alert">{store.error}</p>
{:else}
  <div class="page-two">
    <section class="page-part">
      <h2 class="part-head">Add Family Member</h2>
      <div class="entry-line">
        <input
          class="entry"
          type="email"
          placeholder="email@example.com"
          aria-label="Email"
          aria-invalid={store.addError != null}
          aria-describedby={store.addError ? 'add-member-error' : undefined}
          bind:value={newEmail}
          oninput={() => (store.addError = null)}
          onkeydown={(e) => e.key === 'Enter' && add()}
        />
        <button type="button" class="b-now" onclick={add}>Add</button>
      </div>
      {#if store.addError}
        <p class="problem" id="add-member-error" role="alert">{store.addError}</p>
      {/if}
    </section>

    <section class="page-part main">
      <h2 class="part-head">Current Members</h2>
      <ul class="flat-rows">
        {#each store.members as m (m.userId)}
          <li class="flat-row">
            <span class="what">
              <b>{m.displayName ?? m.email}</b>
              {#if isSelf(m)}<span class="row-tag">You</span>{/if}
              <small>{#if m.displayName}{m.email}&ensp;{/if}{m.isWhitelisted ? 'Active' : 'Disabled'}</small>
            </span>
            {#if !isSelf(m)}
              <span class="acts">
                {#if canDisable(m)}
                  <button type="button" class="b-text" onclick={() => store.toggle(m.userId, false)}>Disable</button>
                {:else if canEnable(m)}
                  <button type="button" class="b-text" onclick={() => store.toggle(m.userId, true)}>Enable</button>
                {/if}
                {#if canDelete(m)}
                  <button type="button" class="b-text danger" onclick={() => askDelete(m)}>Delete</button>
                {/if}
              </span>
            {/if}
          </li>
        {/each}
      </ul>
    </section>
  </div>
{/if}

<ConfirmDialog
  open={confirmMember != null}
  danger
  title="Delete User"
  message={confirmMessage}
  confirmLabel="Delete"
  onCancel={() => (confirmMember = null)}
  onConfirm={confirmDelete}
/>
