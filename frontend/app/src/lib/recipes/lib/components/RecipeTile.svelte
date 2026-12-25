<script lang="ts">
  // One recipe on the wall. A photo over its name, or with no photo one menu card from top to bottom, the way the
  // week shows a dinner.
  import { resolve } from '$app/paths';
  import type { RecipeListItemDto } from '../types';
  import Icon from '#lib/shell/Icon.svelte';
  import Dish from '#lib/tonight/Dish.svelte';
  import { flight, known } from '#lib/tonight/morph.svelte.ts';
  import { typeset } from '#lib/tonight/type.ts';

  interface Props {
    recipe: RecipeListItemDto;
    /** The connected household it belongs to; null for our own. */
    from: number | null;
    isFavorite: boolean;
    onToggleFavorite: (recipe: RecipeListItemDto) => void;
  }

  let { recipe, from, isFavorite, onToggleFavorite }: Props = $props();

  const href = $derived(resolve('/recipes/[id]', { id: String(recipe.recipeId) }) + (from == null ? '' : `?from=${from}`));

  function open(): void {
    flight.recipeId = null;
    // Ids belong to a household, so another family's recipe is not remembered under ours.
    if (from == null) known.set(recipe.recipeId, { name: recipe.name, imagePath: recipe.imagePath });
  }
</script>

<li class:card={!recipe.imagePath}>
  <a {href} onclick={open} aria-label={recipe.name}>
    <span class="picture">
      <Dish name={recipe.name} imagePath={recipe.imagePath} seed={recipe.recipeId} contents={recipe.ingredientPreview} inset={14} beside={from == null ? 34 : 0} tile lazy />
    </span>
    {#if recipe.imagePath}<span class="name">{typeset(recipe.name)}</span>{/if}
  </a>
  {#if from == null}
    <button
      type="button"
      class:on={isFavorite}
      aria-label={isFavorite ? `Remove ${recipe.name} from favorites` : `Add ${recipe.name} to favorites`}
      aria-pressed={isFavorite}
      onclick={() => onToggleFavorite(recipe)}
    >
      <span><Icon name="heart" size={18} weight={2.1} /></span>
    </button>
  {/if}
</li>

<style>
  li {
    position: relative;
    min-width: 0;
    background: var(--paper);
  }
  a {
    display: flex;
    flex-direction: column;
    height: 100%;
    color: inherit;
    text-decoration: none;
  }
  a:focus-visible {
    outline-offset: -4px;
  }
  .picture {
    --light: var(--choice);
    flex: 1;
    display: block;
    min-height: 0;
  }
  a:hover .picture {
    --light: var(--lit);
  }
  .name {
    flex: none;
    min-height: 3.6em;
    padding: 10px 12px 11px;
    font: 600 1.0625rem/1.2 var(--dish);
    letter-spacing: -0.005em;
    overflow-wrap: anywhere;
    text-wrap: balance;
  }
  button {
    position: absolute;
    top: 0;
    right: 0;
    display: grid;
    place-items: center;
    width: 48px;
    height: 48px;
    padding: 0;
    border: 0;
    background: none;
    color: #f3f7f0;
    cursor: pointer;
    touch-action: manipulation;
  }
  button span {
    display: grid;
    place-items: center;
    width: 34px;
    height: 34px;
    border-radius: 8px;
    background: rgba(17, 29, 24, 0.72);
  }
  .on :global(svg) {
    fill: currentColor;
  }
  button:focus-visible {
    outline-offset: -6px;
  }
</style>
