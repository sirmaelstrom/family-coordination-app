<script lang="ts">
  // Categories view (#settings-categories-root). Parity with Categories.razor:
  // add form, active list with drag-reorder (svelte-dnd-action), edit dialog,
  // soft-delete with an "in use" confirm, and a deleted-list with restore.
  import PageHead from '#lib/shell/PageHead.svelte';
  import { onMount } from 'svelte';
  import { resolve } from '$app/paths';
  import { dndzone, type DndEvent } from 'svelte-dnd-action';
  import { dropReplayedClick } from '#lib/shared/dnd.ts';
  import type { ShellContext, CategoryDto, CategoryWriteRequest } from './lib/types';
  import { categoriesStore } from './lib/categoriesStore.svelte';
  import { formatDeletedDate } from './lib/dates';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import CategoryEditDialog from './lib/components/CategoryEditDialog.svelte';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';
  import Icon from '#lib/shell/Icon.svelte';

  // ctx is provided by the Razor host; the store calls /api directly (household resolved server-side).
  let { ctx }: { ctx: ShellContext } = $props();

  const store = categoriesStore;

  // One-time load — onMount is not reactive, so it can't form the setup-effect fetch loop.
  onMount(() => {
    void ctx; // host context available; not needed by the store
    void store.load();
  });

  // Add form.
  let newName = $state('');
  let newEmoji = $state('');
  let newColor = $state('#808080');

  async function add() {
    if (!newName.trim()) {
      showToast({ message: 'Category name is required.', kind: 'error' });
      return;
    }
    const body: CategoryWriteRequest = { name: newName.trim(), iconEmoji: newEmoji.trim() || null, color: newColor };
    if (await store.add(body)) {
      newName = '';
      newEmoji = '';
      newColor = '#808080';
    }
  }

  // Drag-reorder: a local copy svelte-dnd-action mutates during a drag, resynced
  // from the store whenever we're NOT dragging (the chores/recipes pattern).
  // svelte-dnd-action requires every item to carry an `id`; CategoryDto keys on
  // `categoryId`, so we drag over a lightweight row that ADDS `id` — without it,
  // svelte-dnd-action (0.9.70) throws 'missing id property for item' on init and
  // reorder is dead (same class as the shopping-list cross-category drag bug).
  type DragRow = CategoryDto & { id: number };
  let rows = $state<DragRow[]>([]);
  let dragging = $state(false);
  $effect(() => {
    if (!dragging) rows = store.active.map((c) => ({ ...c, id: c.categoryId }));
  });
  function handleConsider(e: CustomEvent<DndEvent<DragRow>>) {
    dragging = true;
    rows = e.detail.items;
  }
  function handleFinalize(e: CustomEvent<DndEvent<DragRow>>) {
    rows = e.detail.items;
    dragging = false;
    void store.reorder(rows.map((c) => c.categoryId));
  }

  // Edit dialog.
  let editing = $state<CategoryDto | null>(null);
  function openEdit(c: CategoryDto) {
    editing = c;
  }
  async function saveEdit(body: CategoryWriteRequest) {
    const target = editing;
    if (!target) return;
    editing = null;
    await store.update(target.categoryId, body);
  }

  // Delete confirm (with the in-use round-trip, parity).
  let confirmCategory = $state<CategoryDto | null>(null);
  let confirmMessage = $state('');
  async function askDelete(c: CategoryDto) {
    const inUse = await store.checkInUse(c.categoryId);
    confirmMessage = inUse
      ? `"${c.name}" is used by ingredients in your recipes. You can still delete it, but those ingredients keep their category.`
      : `Delete the "${c.name}" category?`;
    confirmCategory = c;
  }
  async function confirmDelete() {
    const target = confirmCategory;
    confirmCategory = null;
    if (target) await store.remove(target.categoryId);
  }
</script>

<PageHead title="Manage Categories" />
<p class="page-lead">Customize ingredient categories for your household. Drag to reorder to match your store layout.</p>

{#if store.loading}
  <p class="waiting">Loading…</p>
{:else if store.error}
  <p class="problem" role="alert">{store.error}</p>
{:else}
  <div class="page-two">
    <section class="page-part">
      <h2 class="part-head">Add New Category</h2>
      <div class="new">
        <input class="entry" type="text" placeholder="Name" aria-label="Name" bind:value={newName} onkeydown={(e) => e.key === 'Enter' && add()} />
        <input class="entry" type="text" placeholder="Emoji" aria-label="Emoji" bind:value={newEmoji} />
        <input class="color-well" type="color" bind:value={newColor} aria-label="Color" />
        <button type="button" class="b-now" onclick={add}>Add</button>
      </div>
    </section>

    <section class="page-part main">
      <h2 class="part-head">Active Categories</h2>
      {#if rows.length === 0}
        <p class="hint">No categories yet. Add one above.</p>
      {:else}
        <ul
          class="flat-rows"
          use:dndzone={{ items: rows, flipDurationMs: 150, dropTargetStyle: {}, delayTouchStart: 250 }}
          onclickcapture={dropReplayedClick}
          onconsider={handleConsider}
          onfinalize={handleFinalize}
        >
          {#each rows as cat (cat.id)}
            <li class="flat-row aisle" style:--swatch={cat.color}>
              <span class="row-grip" aria-hidden="true"></span>
              <span class="what"><b>{cat.name}</b></span>
              {#if cat.isDefault}<span class="row-tag">Default</span>{/if}
              <span class="acts">
                <button type="button" class="row-tool" aria-label="Edit category" onclick={() => openEdit(cat)}>
                  <Icon name="edit" size={18} />
                </button>
                <button type="button" class="row-tool" aria-label="Delete category" onclick={() => askDelete(cat)}>
                  <Icon name="delete" size={18} />
                </button>
              </span>
            </li>
          {/each}
        </ul>
      {/if}
    </section>

    {#if store.deleted.length > 0}
      <section class="page-part">
        <h2 class="part-head">Deleted Categories</h2>
        <ul class="flat-rows">
          {#each store.deleted as cat (cat.categoryId)}
            <li class="flat-row aisle gone" style:--swatch={cat.color}>
              <span class="what"><b>{cat.name}</b><small>(deleted {formatDeletedDate(cat.deletedAt)})</small></span>
              <button type="button" class="b-text" onclick={() => store.restore(cat.categoryId)}>Restore</button>
            </li>
          {/each}
        </ul>
      </section>
    {/if}
  </div>
{/if}

<!-- The other deleted list. On a phone, Settings opens this page, so this is the way to it. -->
<p class="hint also">
  Deleted a recipe? Restore it from <a class="text-link" href={resolve('/settings/deleted-recipes')}>Deleted Recipes</a>.
</p>

<CategoryEditDialog open={editing != null} category={editing} onCancel={() => (editing = null)} onSave={saveEdit} />
<ConfirmDialog
  open={confirmCategory != null}
  danger
  title="Delete Category"
  message={confirmMessage}
  confirmLabel="Delete"
  onCancel={() => (confirmCategory = null)}
  onConfirm={confirmDelete}
/>

<style>
  .also {
    margin-top: 34px;
  }
  .new {
    display: grid;
    grid-template-columns: minmax(0, 1fr) 64px;
    gap: 6px;
  }
  .new > :first-child,
  .new > .b-now {
    grid-column: 1 / -1;
  }
  .aisle {
    grid-template-columns: 34px minmax(0, 1fr) auto auto;
    padding-left: 0;
    box-shadow: inset 8px 0 0 var(--swatch);
    cursor: grab;
  }
  .aisle .row-grip {
    margin-left: 10px;
  }
  .gone {
    grid-template-columns: minmax(0, 1fr) auto;
    padding-left: 20px;
    cursor: default;
  }
</style>
