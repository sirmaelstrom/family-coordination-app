<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Root of the recipes EDIT view (#recipes-edit-root, data-view="edit").
  // ctx.recipeId is null for /recipes/new, set for /recipes/edit/{id}. Loads the
  // recipe (or draft, or blank) into the edit store and renders the form
  // sections, ingredient entry/list (dnd), instructions, autosave indicator, and
  // Save/Cancel/Delete. Single-user form ⇒ NO liveness.
  //
  // ⚠ Loop safety (spec §10): the one-time setup $effect is wrapped ENTIRELY in
  // untrack() — store.load() reads then writes store $state, so without untrack
  // the effect would loop. untrack gives it zero reactive deps (runs once).
  //
  // Nav-lock: a `beforeunload` handler warns on unsaved changes (replaces the
  // Blazor NavigationLock). Save/Cancel/Delete clear `dirty` before navigating,
  // so only an unsaved manual nav-away prompts.
  // ───────────────────────────────────────────────────────────────────────
  import { untrack } from 'svelte';
  import type { ShellContext } from './lib/types';
  import { recipeEditStore } from './lib/recipeEditStore.svelte';
  import { isEmptyDiff } from './lib/conflictDiff';
  import BasicInfoSection from './lib/components/BasicInfoSection.svelte';
  import ImageSection from './lib/components/ImageSection.svelte';
  import IngredientEntry from './lib/components/IngredientEntry.svelte';
  import IngredientList from './lib/components/IngredientList.svelte';
  import BulkPasteDialog from './lib/components/BulkPasteDialog.svelte';
  import ImagePickerDialog from './lib/components/ImagePickerDialog.svelte';
  import ImportDialog from './lib/components/ImportDialog.svelte';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';
  import PageHead from '#lib/shell/PageHead.svelte';
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { wide } from '#lib/shared/viewport.ts';

  interface Props {
    ctx: ShellContext;
  }

  let { ctx }: Props = $props();

  const store = recipeEditStore;

  let bulkOpen = $state(false);
  let pickerOpen = $state(false);
  let importOpen = $state(false);
  let deleteOpen = $state(false);
  let discardOpen = $state(false);

  function handleBeforeUnload(e: BeforeUnloadEvent): void {
    if (store.dirty) {
      e.preventDefault();
      e.returnValue = '';
    }
  }

  $effect(() => {
    untrack(() => {
      store.init(ctx);
      store.load(ctx.recipeId); // reads then writes store $state — MUST be inside untrack
      window.addEventListener('beforeunload', handleBeforeUnload);
    });

    return () => {
      window.removeEventListener('beforeunload', handleBeforeUnload);
      store.teardown();
    };
  });
</script>

<div class="page">
  <PageHead title={store.isEdit ? 'Edit Recipe' : 'New Recipe'}>
    {#snippet actions()}
      {#if store.isEdit}
        <button type="button" class="b-text danger" onclick={() => (deleteOpen = true)}>Delete</button>
      {:else if !wide.current}
        <!-- A wide screen offers this beside "Write a recipe" on the Recipes page. -->
        <button type="button" class="b-text" onclick={() => (importOpen = true)}>Import from a link</button>
      {/if}
    {/snippet}
  </PageHead>

  {#if store.loading}
    <p class="waiting">Loading recipe…</p>
  {:else}
    {#if store.conflict}
      <!-- Stale-version 409: NON-destructive — the form (and the user's typing) stays. The banner first shows
           what differs from the latest saved version (quest adfe3d57, answer (c)), then offers Keep mine (save over
           exactly the version shown) or Use theirs (reloadAfterConflict: the typed state is kept as a draft). -->
      <div class="conflict" role="alert">
        {#if store.conflictLoading}
          <span>Someone else saved this recipe while you were editing. Loading their version…</span>
        {:else if store.conflictDiff}
          {@const diff = store.conflictDiff}
          <div>
            <p>
              Someone else saved this recipe while you were editing.
              {#if isEmptyDiff(diff)}
                Their version has the same content as yours.
              {:else}
                Here is what differs:
              {/if}
            </p>
            {#if diff.fields.length > 0}
              <table>
                <thead>
                  <tr><th scope="col">Field</th><th scope="col">Yours</th><th scope="col">Theirs</th></tr>
                </thead>
                <tbody>
                  {#each diff.fields as row (row.field)}
                    <tr>
                      <th scope="row">{row.label}</th>
                      <td><div>{row.yours || '(empty)'}</div></td>
                      <td><div>{row.theirs || '(empty)'}</div></td>
                    </tr>
                  {/each}
                </tbody>
              </table>
            {/if}
            {#if diff.ingredients}
              <div>
                <strong>Ingredients:</strong>
                {#if diff.ingredients.reorderedOnly}
                  the same ingredients, in a different order.
                {:else}
                  <ul>
                    {#each diff.ingredients.onlyYours as line, i (`y${i}`)}
                      <li><span>only yours</span> {line}</li>
                    {/each}
                    {#each diff.ingredients.onlyTheirs as line, i (`t${i}`)}
                      <li><span>only theirs</span> {line}</li>
                    {/each}
                  </ul>
                {/if}
              </div>
            {/if}
            <div class="acts">
              <button
                type="button"
                class="b-plain"
                onclick={() => store.keepMine()}
                disabled={store.saving || store.reloading || store.discarding}
              >
                {store.saving ? 'Saving…' : 'Keep mine (replace theirs)'}
              </button>
              <button
                type="button"
                class="b-plain"
                onclick={() => store.reloadAfterConflict()}
                disabled={store.saving || store.reloading || store.discarding}
              >
                {store.reloading ? 'Loading…' : 'Use theirs (keep mine as a draft)'}
              </button>
            </div>
          </div>
        {:else}
          <span>
            {#if store.conflictGone}
              This recipe was removed while you were editing.
            {:else}
              This recipe changed — reload to get the latest. Your edits stay on screen until you reload (reloading
              keeps them as a draft).
            {/if}
          </span>
          <button
            type="button"
            class="b-plain"
            onclick={() => store.reloadAfterConflict()}
            disabled={store.reloading || store.discarding}
          >
            {store.reloading ? 'Reloading…' : 'Reload'}
          </button>
        {/if}
      </div>
    {/if}

    {#if store.error}
      <p class="problem" role="alert">{store.error}</p>
    {/if}

    <div class="form">
      <BasicInfoSection />

      <ImageSection onChooseExisting={() => (pickerOpen = true)} />

      <section class="side">
        <div class="part-head">
          <h2>Ingredients ({store.ingredients.length})</h2>
          <button type="button" class="b-text" onclick={() => (bulkOpen = true)}>Bulk Paste</button>
        </div>
        <IngredientEntry
          categories={store.categories}
          onAdd={(i) => store.addIngredient(i)}
        />
        <IngredientList
          ingredients={store.ingredients}
          categories={store.categories}
          onReorder={(rows) => store.reorder(rows)}
          onUpdate={(id, patch) => store.updateIngredient(id, patch)}
          onRemove={(id) => store.removeIngredient(id)}
        />
      </section>

      <section>
        <h2 class="part-head">Instructions</h2>
        <textarea
          class="entry steps" aria-label="Instructions"
          rows="10"
          bind:value={store.form.instructions}
          oninput={() => store.onEdit()}
          placeholder="Write step-by-step instructions…"
        ></textarea>
      </section>
    </div>

    <div class="foot">
      <div class="draft" aria-live="polite">
        {#if store.autosaveStatus === 'saving'}
          <span class="spin" aria-hidden="true"></span>
          <span>Saving draft…</span>
        {:else if store.autosaveStatus === 'saved'}
          <span>✓ Draft saved</span>
        {/if}
      </div>

      <div class="acts">
        {#if store.hasDraft}
          <!-- Discard the autosaved draft and show the saved recipe again (quest adfe3d57). Cancel keeps the draft. -->
          <button
            type="button"
            class="b-plain"
            onclick={() => (discardOpen = true)}
            disabled={store.discarding || store.saving || store.reloading}
          >
            {store.discarding ? 'Discarding…' : 'Discard draft'}
          </button>
        {/if}
        <button type="button" class="b-plain" onclick={() => store.cancel()}>Cancel</button>
        <button
          type="button"
          class="b-now"
          onclick={() => store.save()}
          disabled={store.saving || store.discarding}
        >
          {store.saving ? 'Saving…' : store.isEdit ? 'Save Changes' : 'Create Recipe'}
        </button>
      </div>
    </div>
  {/if}
</div>

<BulkPasteDialog
  open={bulkOpen}
  categories={store.categories}
  onClose={() => (bulkOpen = false)}
  onImport={(rows) => store.addBulk(rows)}
/>

<ImagePickerDialog
  open={pickerOpen}
  currentImage={store.form.imagePath}
  onClose={() => (pickerOpen = false)}
  onSelect={(path) => store.setImage(path)}
/>

<ImportDialog
  open={importOpen}
  onClose={() => (importOpen = false)}
  onManual={() => (importOpen = false)}
  onImported={(id) => void goto(resolve('/recipes/edit/[id]', { id: String(id) }))}
/>

<ConfirmDialog
  open={deleteOpen}
  danger
  title="Delete Recipe"
  message={`Are you sure you want to delete "${store.form.name}"? This action cannot be undone.`}
  onCancel={() => (deleteOpen = false)}
  onConfirm={() => {
    deleteOpen = false;
    store.delete();
  }}
/>

<ConfirmDialog
  open={discardOpen}
  danger
  title="Discard Draft"
  message={store.isEdit
    ? 'Discard your unsaved edits and show the saved recipe? This cannot be undone.'
    : 'Discard this unsaved recipe and start over? This cannot be undone.'}
  confirmLabel="Discard"
  onCancel={() => (discardOpen = false)}
  onConfirm={() => {
    discardOpen = false;
    store.discardDraft();
  }}
/>

<style>
  .page {
    max-width: 1440px;
    padding: 12px 24px 0;
  }
  .form {
    display: grid;
    gap: 30px;
    padding: 8px 0 32px;
  }
  .form :global(section) {
    display: grid;
    align-content: start;
    gap: 16px;
    min-width: 0;
  }
  .part-head {
    align-items: center;
  }
  .part-head h2 {
    margin: 0;
    font: inherit;
  }
  .part-head .b-text {
    min-height: 44px;
    margin: -11px 0 -8px auto;
  }
  .steps {
    min-height: 260px;
    line-height: 1.5;
  }
  .acts {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }

  /* Someone else saved first: what differs, and which one to keep. */
  .conflict {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 12px;
    margin-bottom: 20px;
    padding: 16px;
    background: var(--now);
    color: var(--on-now);
    line-height: 1.4;
  }
  .conflict > span {
    flex: 1 1 240px;
  }
  .conflict > div {
    flex: 1 1 100%;
    display: grid;
    gap: 14px;
    min-width: 0;
  }
  .conflict p {
    margin: 0;
  }
  .conflict .b-plain {
    background: var(--now-raised);
    color: var(--on-now);
  }
  table {
    width: 100%;
    table-layout: fixed;
    border-collapse: collapse;
  }
  th,
  td {
    padding: 6px 10px 6px 0;
    border-bottom: 1px solid var(--now-line);
    text-align: left;
    vertical-align: top;
    font-weight: 500;
  }
  thead th {
    color: var(--on-now-soft);
  }
  tbody th {
    width: 28%;
    font-weight: 650;
  }
  /* The whole value, never cut: a difference past the first lines has to be readable before Keep mine. */
  td {
    overflow-wrap: anywhere;
    white-space: pre-line;
  }
  td div {
    max-height: 12em;
    overflow-y: auto;
  }
  .conflict ul {
    margin: 4px 0 0;
    padding-left: 18px;
  }
  li span {
    color: var(--on-now-soft);
    font-size: 0.875rem;
  }

  .foot {
    position: sticky;
    bottom: 0;
    z-index: 5;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 4px 12px;
    margin: 0 -24px;
    padding: 12px 24px;
    background: var(--ground);
    border-top: 1px solid var(--line);
  }
  /* From a keyboard, what has the focus comes clear of the bars over the page's ends. */
  .form :global(:is(a, button, input, textarea, select, li)) {
    scroll-margin-block: calc(var(--shell-appbar-height) + 8px) 88px;
  }
  .foot .acts {
    margin-left: auto;
  }
  .draft {
    display: flex;
    align-items: center;
    gap: 8px;
    color: var(--text-soft);
  }
  .draft:not(:has(span)) {
    margin-right: -12px;
  }
  @media (min-width: 960px) {
    /* What it is on the left, what goes in it on the right. */
    .form {
      grid-template-columns: minmax(0, 5fr) minmax(0, 6fr);
      grid-template-rows: auto auto 1fr;
      column-gap: 40px;
    }
    .form > :global(*) {
      grid-column: 1;
    }
    .form > .side {
      grid-column: 2;
      grid-row: 1 / span 3;
    }
  }
  @media (max-width: 959.98px) {
    .page {
      padding: 4px 16px 0;
    }
    .foot {
      bottom: calc(var(--shell-mobile-nav-height) + env(safe-area-inset-bottom, 0px));
      margin: 0 -16px;
      padding: 8px 16px;
    }
    .form :global(:is(a, button, input, textarea, select, li)) {
      scroll-margin-block: 8px calc(var(--shell-mobile-nav-height) + env(safe-area-inset-bottom, 0px) + 80px);
    }
    .foot .acts {
      flex: 1 1 auto;
    }
    .foot .b-now {
      flex: 1;
    }
  }
</style>
