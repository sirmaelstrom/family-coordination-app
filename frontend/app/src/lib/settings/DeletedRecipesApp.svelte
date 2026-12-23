<script lang="ts">
  // Deleted Recipes view (/settings/deleted-recipes): the household's deleted
  // recipes, most recently deleted first, each with a Restore action. The same
  // shape as the "Deleted Categories" card on the Categories page. A restored
  // recipe goes back to Recipes, search and the meal plan with its ingredients.
  import PageHead from '#lib/shell/PageHead.svelte';
  import { onMount } from 'svelte';
  import { resolve } from '$app/paths';
  import type { ShellContext } from './lib/types';
  import { deletedRecipesStore } from './lib/deletedRecipesStore.svelte';
  import { formatDeletedDate } from './lib/dates';
  import { recipeTypeLabel } from '#lib/api/recipeType.ts';

  // ctx is provided by the route; the store calls /api directly (household resolved server-side).
  let { ctx }: { ctx: ShellContext } = $props();

  const store = deletedRecipesStore;

  // One-time load — onMount is not reactive, so it can't form the setup-effect fetch loop.
  onMount(() => {
    void ctx; // host context available; not needed by the store
    void store.load();
  });
</script>

<PageHead title="Deleted Recipes" />
<p class="page-lead">
  Recipes your household deleted. Restore one to put it back in
  <a class="text-link" href={resolve('/recipes')}>Recipes</a>, search and the meal plan, with its ingredients.
</p>

{#if store.loading}
  <p class="waiting">Loading…</p>
{:else if store.error}
  <div class="problem" role="alert">
    {store.error}
    <button type="button" class="b-text" onclick={() => store.load()}>Retry</button>
  </div>
{:else if store.recipes.length === 0}
  <p class="hint">No deleted recipes.</p>
{:else}
  <ul class="flat-rows" aria-label="Deleted recipes">
    {#each store.recipes as recipe (recipe.recipeId)}
      {@const deletedOn = formatDeletedDate(recipe.deletedAt)}
      <li class="flat-row">
        <span class="what">
          <b>{recipe.name}</b>
          <small>{recipeTypeLabel(recipe.recipeType)}{#if deletedOn}&ensp;(deleted {deletedOn}){/if}</small>
        </span>
        <button type="button" class="b-text" aria-label={`Restore ${recipe.name}`} onclick={() => store.restore(recipe)}>Restore</button>
      </li>
    {/each}
  </ul>
{/if}

<style>
  .flat-rows {
    max-width: 780px;
  }
</style>
