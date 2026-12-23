<script lang="ts">
  // Past shopping lists (quest f63bb90a): browse archived lists, reopen, delete, and pick items
  // off into an active list. Read-only by design — editing means reopening. Identity comes from
  // the canonical #lib/session store via ctx (M8); this island never fetches /api/me.
  // The state and its load/write ordering live in PastListsState (quest 41337b6f): two Resources,
  // and a delete that runs inside both their windows.
  import PageHead from '#lib/shell/PageHead.svelte';
  import Icon from '#lib/shell/Icon.svelte';
  import { resolve } from '$app/paths';
  import { goto } from '$app/navigation';
  import type { ShellContext } from '#lib/session.svelte.ts';
  import { PastListsState } from './lib/pastListsState.svelte';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';

  interface Props {
    ctx: ShellContext;
  }

  // ctx is required by the route contract (M8) even though this read-only surface renders no
  // identity of its own yet.
  let {}: Props = $props();

  const past = new PastListsState();
  let confirmDeleteId = $state<number | null>(null);

  async function handleReopen(listId: number): Promise<void> {
    if (await past.reopen(listId)) void goto(resolve('/shopping-list/[listId]', { listId: String(listId) }));
  }

  async function handleConfirmDelete(): Promise<void> {
    const id = confirmDeleteId;
    confirmDeleteId = null;
    if (id == null) return;
    await past.remove(id);
  }

  function formatDate(iso: string): string {
    // Full ISO instant → local date (never new Date('YYYY-MM-DD') — that parses UTC-midnight).
    return new Date(iso).toLocaleDateString(undefined, {
      year: 'numeric',
      month: 'short',
      day: 'numeric',
    });
  }

  $effect(() => {
    void past.favoritesOnly; // re-run on filter flips
    void past.load();
  });
</script>

<div class="page">
  <PageHead title="Past Lists">
    {#snippet beside()}<a class="b-plain back" href={resolve('/shopping-list')}><Icon name="back" size={20} />Shopping</a>{/snippet}
  </PageHead>
  <div class="choices" role="group" aria-label="Filter lists">
    <label class="choice"><input type="checkbox" bind:checked={past.favoritesOnly} />Favorites only</label>
  </div>

  {#if past.error}
    <div class="problem" role="alert">
      {past.error}
      <button type="button" class="b-text" onclick={() => past.load()}>Retry</button>
    </div>
  {/if}

  {#if past.loading}
    <p class="waiting">Loading…</p>
  {:else if past.archived.length === 0}
    <p class="hint">{past.favoritesOnly ? 'No favorite past lists.' : 'No past lists yet — archived lists land here.'}</p>
  {:else}
    <ul class="flat-rows">
      {#each past.archived as row (row.id)}
        <li class="flat-row">
          <button type="button" class="what" aria-expanded={past.detail?.id === row.id} onclick={() => past.toggleDetail(row.id)}>
            <b>{row.isFavorite ? '★ ' : ''}{row.name}</b>
            <small>
              {formatDate(row.createdAt)}, {row.itemCount} item{row.itemCount === 1 ? '' : 's'}{#if row.hasMealPlan}, from meal plan{/if}
            </small>
          </button>
          <span class="acts">
            <button type="button" class="b-plain" onclick={() => handleReopen(row.id)}>Reopen</button>
            <button type="button" class="b-text danger" onclick={() => (confirmDeleteId = row.id)}>Delete</button>
          </span>

          {#if past.detail?.id === row.id}
            <div class="detail">
              {#if past.detail.items.length === 0}
                <p class="hint">This list has no items.</p>
              {:else}
                <ul>
                  {#each past.detail.items as item (item.id)}
                    <li>
                      <label>
                        <input type="checkbox" checked={past.pickedIds.has(item.id)} onchange={() => past.togglePick(item.id)} />
                        <span class:got={item.isChecked}>{item.name}</span>
                        <span class="amount">{#if item.quantity != null}{item.quantity} {item.unit ?? ''}{/if}</span>
                        <small>{item.category}</small>
                      </label>
                    </li>
                  {/each}
                </ul>
                <div class="to">
                  {#if past.activeLists.length > 0}
                    <label>
                      Add to
                      <select class="entry" bind:value={past.targetListId}>
                        {#each past.activeLists as target (target.id)}
                          <option value={target.id}>{target.isFavorite ? '★ ' : ''}{target.name}</option>
                        {/each}
                      </select>
                    </label>
                    <button type="button" class="b-now" disabled={past.pickedIds.size === 0 || past.adding} onclick={() => past.addPicked()}>
                      {past.adding ? 'Adding…' : `Add ${past.pickedIds.size || ''} picked`}
                    </button>
                  {:else}
                    <span class="hint">No active list to add to — reopen this one instead.</span>
                  {/if}
                </div>
              {/if}
            </div>
          {/if}
        </li>
      {/each}
    </ul>
  {/if}

  {#if past.detailLoading}
    <p class="waiting">Loading list…</p>
  {/if}
</div>

<ConfirmDialog
  open={confirmDeleteId != null}
  title="Delete List Permanently"
  message={`Permanently delete ${past.archived.find((l) => l.id === confirmDeleteId)?.name ?? 'this list'}? This cannot be undone.`}
  confirmLabel="Delete forever"
  danger
  onCancel={() => (confirmDeleteId = null)}
  onConfirm={handleConfirmDelete}
/>

<style>
  .page {
    max-width: 860px;
    padding: 12px 24px 40px;
  }
  .back {
    order: -1;
    min-height: 44px;
    padding: 0 14px 0 8px;
  }
  .choices {
    margin: 4px 0 16px;
  }
  .what {
    border: 0;
    background: none;
    color: inherit;
    font: inherit;
    text-align: left;
    cursor: pointer;
  }
  .detail {
    grid-column: 1 / -1;
    padding: 4px 8px 8px 0;
  }
  .detail ul {
    display: grid;
    gap: 0 24px;
    margin: 0;
    padding: 0;
    list-style: none;
  }
  .detail li label {
    display: grid;
    grid-template-columns: 24px minmax(0, 1fr) auto 76px;
    align-items: center;
    gap: 12px;
    min-height: 48px;
    border-top: 1px solid var(--line);
    cursor: pointer;
    overflow-wrap: anywhere;
  }
  .detail input {
    width: 22px;
    height: 22px;
    margin: 0;
  }
  .got {
    color: var(--text-soft);
    text-decoration: line-through;
  }
  .amount {
    font-weight: 600;
  }
  .detail small {
    color: var(--text-soft);
  }
  .to {
    display: flex;
    flex-wrap: wrap;
    align-items: end;
    gap: 8px;
    padding-top: 12px;
    border-top: 1px solid var(--line);
  }
  .to label {
    flex: 1 1 200px;
    display: grid;
    gap: 5px;
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  @media (max-width: 959.98px) {
    .page {
      padding: 4px 16px 32px;
    }
  }
</style>
