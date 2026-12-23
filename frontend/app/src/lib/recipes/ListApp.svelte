<script lang="ts">
  // The household's recipes as a wall of dishes: search and one row of filters, then every dish side by side. A dish
  // opens the recipe's own page. On a phone the search stays under the thumb.
  import { untrack } from 'svelte';
  import { resolve } from '$app/paths';
  import { goto } from '$app/navigation';
  import type { RecipeType, ShellContext } from './lib/types';
  import { recipeListStore } from './lib/recipeListStore.svelte';
  import { RECIPE_TYPES, recipeTypeShort } from './lib/recipeType';
  import { startLiveness, type LivenessHandle } from '#lib/liveness.ts';
  import { wide } from '#lib/shared/viewport.ts';
  import AddRecipe from './lib/components/AddRecipe.svelte';
  import RecipeTile from './lib/components/RecipeTile.svelte';
  import ImportDialog from './lib/components/ImportDialog.svelte';
  import Icon from '#lib/shell/Icon.svelte';
  import PageHead from '#lib/shell/PageHead.svelte';
  import Reach from '#lib/shell/Reach.svelte';

  interface Props {
    ctx: ShellContext;
    /** When true (the /recipes/import route), the import dialog opens on mount. */
    openImport?: boolean;
    /** Called when the import dialog closes: the /recipes/import route navigates back to /recipes. */
    onImportClose?: () => void;
  }

  let { ctx, openImport = false, onImportClose }: Props = $props();

  const store = recipeListStore;

  // Search waits for a pause in the typing before it asks the server.
  let searchValue = $state(untrack(() => store.query));
  let searchTimer: ReturnType<typeof setTimeout> | null = null;
  function onSearchInput(value: string): void {
    searchValue = value;
    if (searchTimer) clearTimeout(searchTimer);
    searchTimer = setTimeout(() => void store.search(searchValue), 300);
  }

  async function onSelectHousehold(id: number | null): Promise<void> {
    if (id === store.selectedConnectedId) return;
    searchValue = '';
    kind = null;
    await store.setConnected(id);
  }

  // ── Filters ───────────────────────────────────────────────────────────────
  let kind = $state<RecipeType | null>(null);
  /** Only kinds this household has cooked up, in their usual order. */
  let kinds = $derived(RECIPE_TYPES.filter((t) => t === kind || store.recipes.some((r) => r.recipeType === t)));
  let shown = $derived(kind == null ? store.displayed : store.displayed.filter((r) => r.recipeType === kind));
  function showAll(): void {
    kind = null;
    if (store.showFavoritesOnly) store.toggleFavoritesFilter();
  }

  let importOpen = $state(untrack(() => openImport));
  function onImported(recipeId: number): void {
    void goto(resolve('/recipes/edit/[id]', { id: String(recipeId) }));
  }

  let query = $derived(store.query.trim());
  let empty = $derived.by<{ title: string; hint?: string; first?: boolean }>(() => {
    if (query) return { title: `No recipes match “${query}”.`, hint: 'Try a shorter search.' };
    if (store.isViewingConnected) return { title: `No recipes from ${store.selectedConnectedName} yet.` };
    if (kind) return { title: `Nothing under ${recipeTypeShort(kind)} yet.` };
    if (store.showFavoritesOnly) return { title: 'No favorites yet', hint: 'Tap the heart on a recipe to save it here.' };
    return { title: 'No recipes yet', hint: 'Add a family favorite by hand or paste a link from the web.', first: true };
  });

  async function load(): Promise<void> {
    await store.load();
  }

  $effect(() => {
    let liveness: LivenessHandle | null = null;
    // Once, on mount: the loads read and write the store, so a tracked body would re-run forever.
    untrack(() => {
      store.init(ctx);
      store.setRefresh(load);
      void load();
      void store.loadConnections();
      liveness = startLiveness(() => store.reconcile());
    });
    return () => {
      liveness?.stop();
      if (searchTimer) clearTimeout(searchTimer);
    };
  });
</script>

{#snippet search()}
  <label class="search">
    <Icon name="search" size={21} weight={2.2} />
    <input
      type="search"
      placeholder="Search recipes or ingredients"
      aria-label="Search recipes or ingredients"
      autocomplete="off"
      enterkeyhint="search"
      value={searchValue}
      oninput={(e) => onSearchInput(e.currentTarget.value)}
    />
  </label>
{/snippet}

{#snippet filters()}
  <div class="filters choices slides" role="group" aria-label="Show">
    <button type="button" aria-pressed={kind == null && !store.showFavoritesOnly} onclick={showAll}>All</button>
    {#if !store.isViewingConnected}
      <button type="button" aria-pressed={store.showFavoritesOnly} onclick={() => store.toggleFavoritesFilter()}>
        <Icon name="heart" size={17} weight={2.2} /> Favorites
      </button>
    {/if}
    {#each kinds as t (t)}
      <button type="button" aria-pressed={kind === t} onclick={() => (kind = kind === t ? null : t)}>{recipeTypeShort(t)}</button>
    {/each}
  </div>
{/snippet}

<div class="page">
  <PageHead title="Recipes">
    {#snippet actions()}
      {#if wide.current}<div class="find">{@render search()}</div>{/if}
      {#if !store.isViewingConnected}<AddRecipe onImport={() => (importOpen = true)} />{/if}
    {/snippet}
  </PageHead>

  <div class="bar">
    {#if store.connections.length > 0}
      <div class="whose choices" role="group" aria-label="Whose recipes">
        <button type="button" aria-pressed={store.selectedConnectedId == null} onclick={() => onSelectHousehold(null)}>Our recipes</button>
        {#each store.connections as c (c.householdId)}
          <button type="button" aria-pressed={store.selectedConnectedId === c.householdId} onclick={() => onSelectHousehold(c.householdId)}>{c.householdName}</button>
        {/each}
      </div>
    {/if}
    {@render filters()}
  </div>

  {#if store.error}
    <div class="problem" role="alert">
      <span>{store.error}</span>
      <button type="button" class="b-text" onclick={load}>Retry</button>
    </div>
  {/if}

  {#if store.loading}
    <ul class="wall" aria-busy="true">
      {#each Array(16) as _, i (i)}<li class="coming"></li>{/each}
    </ul>
  {:else if shown.length === 0}
    {#if !store.error}
      <div class="empty">
        <h2>{empty.title}</h2>
        {#if empty.hint}<p>{empty.hint}</p>{/if}
      </div>
    {/if}
  {:else}
    <ul class="wall">
      {#each shown as recipe (recipe.recipeId)}
        <RecipeTile
          {recipe}
          from={store.selectedConnectedId}
          isFavorite={store.favoriteIds.has(recipe.recipeId)}
          onToggleFavorite={(r) => void store.toggleFavorite(r.recipeId)}
        />
      {/each}
    </ul>
  {/if}

  {#if !store.isViewingConnected}
    <p class="deleted"><a href={resolve('/settings/deleted-recipes')}>Deleted recipes</a></p>
  {/if}
</div>

{#if !wide.current}<Reach>{@render search()}</Reach>{/if}

<ImportDialog
  open={importOpen}
  onClose={() => {
    importOpen = false;
    onImportClose?.();
  }}
  {onImported}
/>

<style>
  .page {
    padding: 6px 24px 32px;
  }
  .find {
    width: min(380px, 30vw);
  }
  .search {
    display: flex;
    align-items: center;
    gap: 10px;
    height: 48px;
    padding: 0 14px;
    border: 1.5px solid var(--color-line-strong);
    border-radius: 8px;
    background: var(--paper);
    color: var(--text-soft);
    cursor: text;
  }
  .search:focus-within {
    border-color: var(--focus);
    box-shadow: 0 0 0 1.5px var(--focus);
  }
  .search input {
    flex: 1;
    min-width: 0;
    height: 100%;
    padding: 0;
    border: 0;
    outline: none;
    background: none;
    color: var(--text);
    font: 500 1.0625rem/1 var(--ui);
  }
  .search input::placeholder {
    color: var(--text-soft);
    opacity: 1;
  }

  .bar {
    display: flex;
    flex-wrap: wrap;
    gap: 8px 24px;
    margin-bottom: 12px;
  }
  .wall {
    list-style: none;
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(206px, 1fr));
    grid-auto-rows: 236px;
    gap: 6px;
    margin: 0;
    padding: 0;
  }
  .coming {
    background: var(--paper);
  }
  .empty {
    max-width: 44ch;
    padding: 64px 0;
    line-height: 1.5;
    color: var(--text-soft);
  }
  .empty h2 {
    margin: 0 0 8px;
    font-size: 1.75rem;
    line-height: 1.15;
    color: var(--text);
    overflow-wrap: anywhere;
  }
  .empty p {
    margin: 0;
  }
  .deleted {
    margin: 20px 0 0;
  }
  .deleted a {
    display: inline-flex;
    align-items: center;
    min-height: 44px;
    color: var(--text-soft);
  }
  .problem {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    margin-bottom: 10px;
    padding: 4px 8px 4px 16px;
    background: color-mix(in srgb, var(--danger) 12%, var(--paper));
    color: var(--danger);
  }

  @media (max-width: 959.98px) {
    .page {
      padding: 0 16px 80px;
    }
    .bar {
      display: grid;
      gap: 3px;
      margin: 0 -16px 10px;
    }
    .whose,
    .filters {
      padding: 0 16px;
    }
    .problem {
      margin: 0 -16px 10px;
    }
    .wall {
      grid-template-columns: repeat(auto-fill, minmax(150px, 1fr));
      grid-auto-rows: 212px;
      gap: 4px;
      margin: 0 -16px;
    }
  }
</style>
