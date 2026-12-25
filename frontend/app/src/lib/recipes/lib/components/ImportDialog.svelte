<script lang="ts">
  // Import-from-URL dialog — scrape → PREVIEW → confirm (nothing is persisted until
  // the user confirms). Phase 'url': URL field, supported-sites note, a spinner
  // (YouTube variant warns it's slower), duplicate detection ("View Existing" /
  // "Import Anyway"=force), and an error → "Add Manually" fallback. Phase 'preview':
  // the parsed result (title, image, meta, ingredients, steps, source) — a PARTIAL
  // parse still previews (with a warning; confirm needs at least a title). Confirm
  // POSTs the payload to the plain create endpoint, then the parent navigates to
  // /recipes/edit/{id}; Back/Cancel persist nothing.
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import { resolve } from '$app/paths';
  import { goto } from '$app/navigation';
  import { previewImport, createRecipe, ApiError } from '../api';
  import {
    decodePreview,
    previewViewModel,
    toWriteRequest,
    type ImportOutcome,
  } from '../importFlow';
  import Toasts from '#lib/shared/Toasts.svelte';
  import { AttemptTracker } from '#lib/data/addRequest.ts';

  interface Props {
    open: boolean;
    onClose: () => void;
    onImported: (recipeId: number) => void;
    /** "Add Recipe Manually": opens a blank recipe unless the page has its own answer. */
    onManual?: () => void;
  }

  let { open, onClose, onImported, onManual = blankRecipe }: Props = $props();

  let dialogEl: HTMLDialogElement | null = $state(null);
  let url = $state('');
  let importing = $state(false);
  let confirming = $state(false);
  let confirmError = $state<string | null>(null);

  // ONE outcome (the importFlow state machine — quest 1a8b49ea); every flag the template
  // reads is a projection of it, so there are no hand-maintained clear-lists left to drift.
  let outcome = $state<ImportOutcome | null>(null);

  // One request id per opening: tapping Add Recipe again on the same preview after a lost answer is a retry, and is
  // answered with the recipe already saved. Reopening starts a new one; importing the same address again is caught
  // by the preview's "already imported". A save, a conflict and "Import Anyway" start a new one too.
  let confirmAttempt = new AttemptTracker();
  /** Counts the dialog's closings: an answer that arrives after its opening closed changes nothing on the page. */
  let opening = 0;

  let phase = $derived(
    outcome?.kind === 'preview' || outcome?.kind === 'partial' ? 'preview' : 'url',
  );
  let preview = $derived(outcome?.kind === 'preview' ? outcome.preview : null);
  let partial = $derived(outcome?.kind === 'partial' ? outcome.partial : null);
  let previewWarning = $derived(outcome?.kind === 'partial' ? outcome.warning : null);
  let error = $derived(
    outcome?.kind === 'duplicate' || outcome?.kind === 'error' ? outcome.message : null,
  );
  let existingId = $derived(outcome?.kind === 'duplicate' ? outcome.existingRecipeId : null);
  let showManual = $derived(outcome?.kind === 'error' && outcome.offerManual);

  let isYouTube = $derived(/youtube\.com|youtu\.be/i.test(url));

  let view = $derived(previewViewModel(outcome, url));

  let canConfirm = $derived(!confirming && toWriteRequest(outcome, url) != null);

  backCloses('import', () => open, () => handleClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      dialogEl.showModal();
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  function reset(): void {
    url = '';
    importing = false;
    confirming = false;
    confirmError = null;
    outcome = null;
  }

  function handleClose(): void {
    reset();
    opening++;
    confirmAttempt = new AttemptTracker();
    onClose();
  }

  /** Back to the URL step — discards the preview (nothing was persisted). */
  function backToUrl(): void {
    outcome = null;
    confirmError = null;
  }

  async function doPreview(force = false): Promise<void> {
    if (!url.trim() || importing) return;
    importing = true;
    outcome = null;
    // "Import Anyway" is asked for after being told the recipe is already there: a second copy, on purpose.
    if (force) confirmAttempt.reset();
    const mine = opening;
    try {
      // The response→outcome decision ladder lives in importFlow.decodePreview.
      const answer = await previewImport(url.trim(), force);
      if (mine === opening) outcome = decodePreview(answer);
    } catch (e) {
      if (e instanceof ApiError) {
        console.warn(`Recipe import preview failed (HTTP ${e.status}):`, e.message);
      }
      if (mine === opening) {
        outcome = {
          kind: 'error',
          message: "Couldn't import that recipe right now.",
          offerManual: true,
        };
      }
    } finally {
      if (mine === opening) importing = false;
    }
  }

  /** Confirm: create the previewed recipe via the plain create endpoint, then navigate. */
  async function confirmImport(): Promise<void> {
    const body = toWriteRequest(outcome, url);
    if (confirming || body == null) return;

    confirming = true;
    confirmError = null;
    const attempt = confirmAttempt;
    const mine = opening;
    try {
      const created = await createRecipe({ ...body, requestId: attempt.idFor(body) });
      attempt.reset();
      if (mine === opening) onImported(created.recipeId);
    } catch (e) {
      if (e instanceof ApiError) {
        console.warn(`Recipe import save failed (HTTP ${e.status}):`, e.message);
      }
      const refused = e instanceof ApiError && e.isConflict;
      if (refused) attempt.reset();
      if (mine !== opening) return;
      confirmError = refused ? (e as ApiError).message : "Couldn't save the recipe right now.";
      confirming = false;
    }
  }

  function viewExisting(): void {
    if (existingId != null) void goto(resolve('/recipes/edit/[id]', { id: String(existingId) }));
  }

  function importAnyway(): void {
    void doPreview(true);
  }

  function blankRecipe(): void {
    void goto(resolve('/recipes/new'));
  }
</script>

<dialog bind:this={dialogEl} onclose={handleClose} class="form-sheet">
  {#if open}
    <div>
      <header><h2>{phase === 'preview' ? 'Preview Recipe' : 'Import Recipe'}</h2></header>

      {#if phase === 'url'}
        <div class="body">
          <p class="hint">Paste a recipe URL to import. Tested and working with: AllRecipes, BBC Good Food, NYT Cooking, Serious Eats, YouTube</p>

          <label class="field">
            <span>Recipe URL</span>
            <input
              type="url"
              placeholder="https://www.allrecipes.com/recipe/..."
              bind:value={url}
              disabled={importing}
            />
          </label>

          {#if importing}
            <div class="busy">
              <span class="spin" aria-hidden="true"></span>
              <span>
                {isYouTube
                  ? 'Extracting recipe from video… This may take a moment.'
                  : 'Fetching recipe…'}
              </span>
            </div>
          {/if}

          {#if error}
            <div class="told" class:bad={existingId == null}>
              <p>{error}</p>
              {#if existingId != null}
                <div class="acts">
                  <button type="button" class="b-plain" onclick={viewExisting}>View Existing</button>
                  <button type="button" class="b-plain" onclick={importAnyway}>Import Anyway</button>
                </div>
              {:else if showManual}
                <button type="button" class="b-plain" onclick={onManual}>Add Recipe Manually</button>
              {/if}
            </div>
          {/if}
        </div>

        <footer>
          <button type="button" class="b-plain" onclick={handleClose} disabled={importing}>Cancel</button>
          <button
            type="button"
            class="b-now"
            onclick={() => doPreview(false)}
            disabled={importing || !url.trim()}
          >
            Import
          </button>
        </footer>
      {:else if view}
        <div class="body">
          {#if previewWarning}
            <div class="told">
              <p>{previewWarning}</p>
              {#if !canConfirm}
                <button type="button" class="b-plain" onclick={onManual}>Add Recipe Manually</button>
              {/if}
            </div>
          {/if}

          <p class="hint">Nothing is saved yet — review what was found, then add it.</p>

          {#if view.imageUrl}
            <img
              class="shot"
              src={view.imageUrl}
              alt=""
              loading="lazy"
              onerror={(e) => ((e.currentTarget as HTMLImageElement).style.display = 'none')}
            />
          {/if}

          <h3 class="dish" class:none={!view.name?.trim()}>
            {view.name?.trim() || 'No title found'}
          </h3>

          {#if view.description}
            <p class="hint">{view.description}</p>
          {/if}

          {#if view.servings != null || view.prepTimeMinutes != null || view.cookTimeMinutes != null}
            <p class="hint meta">
              {#if view.servings != null}<span>Serves {view.servings}</span>{/if}
              {#if view.prepTimeMinutes != null}<span>Prep {view.prepTimeMinutes} min</span>{/if}
              {#if view.cookTimeMinutes != null}<span>Cook {view.cookTimeMinutes} min</span>{/if}
            </p>
          {/if}

          <h4>Ingredients ({view.ingredients.length})</h4>
          {#if view.ingredients.length > 0}
            <ul>
              {#each view.ingredients as line, i (i)}
                <li>{line}</li>
              {/each}
            </ul>
          {:else}
            <p class="hint">No ingredients found — you can add them after saving.</p>
          {/if}

          <h4>Instructions</h4>
          {#if view.instructions?.trim()}
            <p class="steps">{view.instructions}</p>
          {:else}
            <p class="hint">No instructions found.</p>
          {/if}

          <p class="hint">Source: <span>{view.sourceUrl}</span></p>

          {#if confirming}
            <div class="busy">
              <span class="spin" aria-hidden="true"></span>
              <span>Saving recipe…</span>
            </div>
          {/if}

          {#if confirmError}
            <div class="told bad">
              <p>{confirmError}</p>
            </div>
          {/if}
        </div>

        <footer>
          <button type="button" class="b-text back" onclick={backToUrl} disabled={confirming}>
            Back
          </button>
          <button type="button" class="b-plain" onclick={handleClose} disabled={confirming}>Cancel</button>
          <button type="button" class="b-now" onclick={confirmImport} disabled={!canConfirm}>
            Add Recipe
          </button>
        </footer>
      {/if}
    </div>
  {/if}
  <Toasts />
</dialog>

<style>
  .busy {
    display: flex;
    align-items: center;
    gap: 12px;
    color: var(--text-soft);
  }
  .told {
    display: grid;
    justify-items: start;
    gap: 10px;
    padding: 14px;
    background: var(--recess);
  }
  .told p {
    margin: 0;
    line-height: 1.4;
  }
  .told .b-plain {
    background: var(--recess-deep);
  }
  .bad {
    background: color-mix(in srgb, var(--danger) 12%, var(--paper));
  }
  .bad p {
    color: var(--danger);
  }
  .acts {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }
  .shot {
    display: block;
    width: 100%;
    max-height: 240px;
    object-fit: cover;
    border-radius: 6px;
  }
  .dish {
    margin: 0;
    font: 650 1.375rem/1.2 var(--dish);
    letter-spacing: -0.01em;
    overflow-wrap: anywhere;
  }
  .none {
    color: var(--text-soft);
  }
  .meta {
    display: flex;
    flex-wrap: wrap;
    gap: 4px 16px;
  }
  h4 {
    margin: 0 0 -12px;
    font: 650 1.0625rem/1.3 var(--ui);
  }
  ul {
    display: grid;
    gap: 5px;
    margin: 0;
    padding-left: 20px;
    line-height: 1.35;
  }
  .steps {
    margin: 0;
    line-height: 1.5;
    white-space: pre-line;
  }
  .hint span {
    overflow-wrap: anywhere;
  }
  .back {
    margin-right: auto;
  }
</style>
