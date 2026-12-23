<script lang="ts">
  // The two ways a recipe comes in, side by side where there is room. A phone's plus goes straight
  // to a blank recipe, and that page offers the other way.
  import { resolve } from '$app/paths';
  import Icon from '#lib/shell/Icon.svelte';
  import { wide } from '#lib/shared/viewport.ts';

  let { onImport }: { onImport: () => void } = $props();
</script>

{#if wide.current}
  <button type="button" class="b-plain" onclick={onImport}>Import from a link</button>
  <a class="b-plain" href={resolve('/recipes/new')}>Write a recipe</a>
{:else}
  <a class="plus" href={resolve('/recipes/new')} aria-label="Write a recipe"><Icon name="add" size={25} weight={2.3} /></a>
{/if}

<style>
  .plus {
    display: grid;
    place-items: center;
    width: 44px;
    height: 44px;
    border-radius: 8px;
    color: inherit;
  }
</style>
