<script lang="ts">
  // One recipe, full page. `?for=6` is how many the plan cooks it for, `?from=2` the connected household it belongs to.
  // `/recipes/new` and `/recipes/import` are routes of their own and win over this one.
  import { page } from '$app/state';
  import IslandRoute from '#lib/shared/IslandRoute.svelte';
  import RecipeApp from '#lib/recipes/RecipeApp.svelte';

  const recipeId = $derived(Number(page.params.id));
  const planned = $derived(count(page.url.searchParams.get('for')));
  const from = $derived(count(page.url.searchParams.get('from')));

  function count(raw: string | null): number | null {
    const n = Number(raw);
    return raw && Number.isInteger(n) && n > 0 && n <= 100000 ? n : null;
  }
</script>

<IslandRoute>
  {#key `${from}/${recipeId}`}<RecipeApp {recipeId} {planned} {from} />{/key}
</IslandRoute>
