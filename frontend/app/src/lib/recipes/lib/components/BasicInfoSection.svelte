<script lang="ts">
  // Basic-info form section (mirrors RecipeEdit.razor:73-131): name (required),
  // description, prep/cook/servings, source URL, and the recipe-type select.
  // Also shows the "Imported from {domain}" notice for an edited imported recipe.
  import Icon from '#lib/shell/Icon.svelte';
  import { recipeEditStore } from '../recipeEditStore.svelte';
  import { RECIPE_TYPES, recipeTypeLabel } from '../recipeType';

  const store = recipeEditStore;

  function domainOf(url: string): string {
    try {
      return new URL(url).host.replace(/^www\./, '');
    } catch {
      return url;
    }
  }

  function isSafeUrl(url: string): boolean {
    try {
      const u = new URL(url);
      return u.protocol === 'http:' || u.protocol === 'https:';
    } catch {
      return false;
    }
  }
</script>

<section>
  <h2 class="part-head">Basic Info</h2>

  {#if store.isEdit && store.form.sourceUrl.trim()}
    <p class="from">
      <Icon name="link" size={18} />
      <span>
        Imported from
        {#if isSafeUrl(store.form.sourceUrl)}
          <a href={store.form.sourceUrl} target="_blank" rel="noopener noreferrer"
            >{domainOf(store.form.sourceUrl)}</a
          >
        {:else}
          {domainOf(store.form.sourceUrl)}
        {/if}
      </span>
    </p>
  {/if}

  <label class="field">
    <span>Recipe Name <b>*</b></span>
    <input
      type="text"
      bind:value={store.form.name}
      oninput={() => store.onEdit()}
      required
    />
  </label>

  <label class="field">
    <span>Description</span>
    <textarea
      rows="2"
      bind:value={store.form.description}
      oninput={() => store.onEdit()}
      placeholder="Brief introduction to the recipe"
    ></textarea>
  </label>

  <div class="three">
    <label class="field">
      <span>Prep Time (min)</span>
      <input
        type="number"
        min="0"
        bind:value={store.form.prepTimeMinutes}
        oninput={() => store.onEdit()}
      />
    </label>
    <label class="field">
      <span>Cook Time (min)</span>
      <input
        type="number"
        min="0"
        bind:value={store.form.cookTimeMinutes}
        oninput={() => store.onEdit()}
      />
    </label>
    <label class="field">
      <span>Servings</span>
      <input
        type="number"
        min="1"
        bind:value={store.form.servings}
        oninput={() => store.onEdit()}
      />
    </label>
  </div>

  <label class="field">
    <span>Source URL (optional)</span>
    <input
      type="url"
      bind:value={store.form.sourceUrl}
      oninput={() => store.onEdit()}
      placeholder="Link to original recipe"
    />
  </label>

  <label class="field">
    <span>Recipe Type</span>
    <select bind:value={store.form.recipeType} onchange={() => store.onEdit()}>
      {#each RECIPE_TYPES as type (type)}
        <option value={type}>{recipeTypeLabel(type)}</option>
      {/each}
    </select>
  </label>
</section>

<style>
  .from {
    display: flex;
    align-items: center;
    gap: 8px;
    margin: 0;
    color: var(--text-soft);
  }
  .field b {
    color: var(--danger);
  }
  .three {
    display: grid;
    grid-template-columns: minmax(0, 7fr) minmax(0, 7fr) minmax(0, 5fr);
    gap: 12px;
    align-items: end;
  }
</style>
