<script lang="ts">
  // Calendar-feed card (quest 17e38a88): a settings surface where each household
  // member creates, copies, rotates, and revokes their OWN meal-plan feed link
  // (per-member links, quest 8dba87f4), and can revoke the legacy shared link while
  // one is active. Fronts /api/meal-plan/calendar-token (fca#114). A second card does the
  // same for the member's chores feed (/api/chores/calendar-token, quest 3bdbcab7). Loads each status ONCE;
  // no polling (a settings surface, parity with the connections island).
  import PageHead from '#lib/shell/PageHead.svelte';
  import { untrack } from 'svelte';
  import type { ShellContext } from './lib/types';
  import { feedStore as store, choresFeedStore as chores, type FeedStore } from './lib/feedStore.svelte';
  import {
    CHORES_REVOKE_CONFIRM,
    CHORES_ROTATE_CONFIRM,
    CLIENT_HOWTO,
    REVOKE_CONFIRM,
    REVOKE_SHARED_CONFIRM,
    ROTATE_CONFIRM,
    describeCreatedAt,
    postIsRotate,
    primaryActionLabel,
    sharedLinkLine,
    statusLine,
    type FeedKind,
  } from './lib/feed-ops';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';

  let { ctx }: { ctx: ShellContext } = $props();

  /** The legacy shared-link block's copy, or null while no shared link is active. */
  const sharedLine = $derived(sharedLinkLine({ sharedLinkActive: store.shared.active }));

  // ⚠ Loop safety (memory svelte5-setup-effect-async-loader-loop): untrack() gives
  // the one-time setup effect zero reactive deps so it runs exactly once.
  $effect(() => {
    untrack(() => {
      void ctx; // household resolved server-side from the cookie
      void store.load();
      void chores.load();
    });
  });

  function onPrimary(s: FeedStore): void {
    if (postIsRotate(s.phase)) {
      s.confirm = 'rotate';
    } else {
      void s.createOrRotate();
    }
  }
</script>

{#snippet feedBody(s: FeedStore, kind: FeedKind)}
  {#if !s.loaded && s.loading}
    <p class="waiting">Loading…</p>
  {:else if !s.loaded && s.error}
    <div class="problem" role="alert">
      {s.error}
      <button type="button" class="b-text" onclick={() => void s.load()}>Retry</button>
    </div>
  {:else}
    {@render feedControls(s, kind)}
  {/if}
{/snippet}

{#snippet feedControls(s: FeedStore, kind: FeedKind)}
  <p class="state" data-phase={s.phase.kind}>
    {statusLine(s.phase, kind)}
    {#if s.phase.kind !== 'none' && s.phase.createdAt}<small>{describeCreatedAt(s.phase.createdAt)}</small>{/if}
  </p>

  {#if s.url}
    <div class="entry-line">
      <input class="entry" type="text" readonly value={s.url} aria-label={kind === 'chores' ? 'Chores subscription link' : 'Meal plan subscription link'} onfocus={(e) => (e.currentTarget as HTMLInputElement).select()} />
      <button type="button" class="b-now" onclick={() => void s.copyUrl()}>Copy link</button>
    </div>
  {/if}

  <div class="acts">
    <button type="button" class="b-plain" disabled={s.busy} onclick={() => onPrimary(s)}>
      {primaryActionLabel(s.phase)}
    </button>
    {#if s.phase.kind !== 'none'}
      <button type="button" class="b-text danger" disabled={s.busy} onclick={() => (s.confirm = 'revoke')}>Revoke link</button>
    {/if}
  </div>
{/snippet}

<PageHead title="Calendar Feed" />

<div class="feeds">
  <!-- Each card has its own loading/error boundary: one feed's failed status load must not hide the other's controls. -->
  <section class="page-part" data-testid="cal-meal-feed">
    <h2 class="part-head">Subscribe to the meal plan</h2>
    <p class="hint">
      Add the household meal plan to your phone or calendar app. It shows the current week and the next three,
      one all-day event per meal, and updates on its own. The link is yours: every member has their own, and
      rotating or revoking yours does not affect anyone else's.
    </p>
    {@render feedBody(store, 'meal')}
  </section>

  <section class="page-part" data-testid="cal-chores-feed">
    <h2 class="part-head">Subscribe to your chores</h2>
    <p class="hint">
      Add the chores assigned to you, or that you claimed, to your calendar: one all-day event per chore on the day
      it is next due. An overdue chore shows on today. A chore that repeats some days after it was last done moves
      when it is done again. Your calendar app refreshes on its own schedule, so it can be up to a day behind the app.
    </p>
    {@render feedBody(chores, 'chores')}
  </section>

  {#if sharedLine}
    <section class="page-part" data-testid="cal-shared-link">
      <h2 class="part-head">Older shared link</h2>
      <p class="state">
        {sharedLine}
        {#if store.shared.createdAt}<small>{describeCreatedAt(store.shared.createdAt)}</small>{/if}
      </p>
      <div class="acts">
        <button type="button" class="b-text danger" disabled={store.busy} onclick={() => (store.confirm = 'revoke-shared')}>
          Revoke shared link
        </button>
      </div>
    </section>
  {/if}

  <section class="page-part">
    <h2 class="part-head">How to add it</h2>
    <ul>
      {#each CLIENT_HOWTO as row (row.client)}
        <li><strong>{row.client}:</strong> {row.steps}</li>
      {/each}
    </ul>
  </section>
</div>

<ConfirmDialog
  open={store.confirm === 'rotate'}
  danger
  title={ROTATE_CONFIRM.title}
  message={ROTATE_CONFIRM.message}
  confirmLabel={ROTATE_CONFIRM.confirmLabel}
  onCancel={() => (store.confirm = null)}
  onConfirm={() => void store.createOrRotate()}
/>
<ConfirmDialog
  open={store.confirm === 'revoke'}
  danger
  title={REVOKE_CONFIRM.title}
  message={REVOKE_CONFIRM.message}
  confirmLabel={REVOKE_CONFIRM.confirmLabel}
  onCancel={() => (store.confirm = null)}
  onConfirm={() => void store.revoke()}
/>
<ConfirmDialog
  open={chores.confirm === 'rotate'}
  danger
  title={CHORES_ROTATE_CONFIRM.title}
  message={CHORES_ROTATE_CONFIRM.message}
  confirmLabel={CHORES_ROTATE_CONFIRM.confirmLabel}
  onCancel={() => (chores.confirm = null)}
  onConfirm={() => void chores.createOrRotate()}
/>
<ConfirmDialog
  open={chores.confirm === 'revoke'}
  danger
  title={CHORES_REVOKE_CONFIRM.title}
  message={CHORES_REVOKE_CONFIRM.message}
  confirmLabel={CHORES_REVOKE_CONFIRM.confirmLabel}
  onCancel={() => (chores.confirm = null)}
  onConfirm={() => void chores.revoke()}
/>
<ConfirmDialog
  open={store.confirm === 'revoke-shared'}
  danger
  title={REVOKE_SHARED_CONFIRM.title}
  message={REVOKE_SHARED_CONFIRM.message}
  confirmLabel={REVOKE_SHARED_CONFIRM.confirmLabel}
  onCancel={() => (store.confirm = null)}
  onConfirm={() => void store.revokeShared()}
/>

<style>
  .feeds {
    display: grid;
    gap: 34px 40px;
    margin-top: 8px;
  }
  .state {
    margin: 0;
    line-height: 1.4;
  }
  small {
    display: block;
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  .acts {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }
  ul {
    display: grid;
    gap: 9px;
    margin: 0;
    padding: 0;
    list-style: none;
    line-height: 1.45;
  }
  @media (min-width: 1100px) {
    .feeds {
      grid-template-columns: 1fr 1fr;
    }
  }
</style>
