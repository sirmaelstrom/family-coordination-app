<script lang="ts">
  // Bulk-paste dialog (mirrors BulkPasteDialog.razor): a multi-line textarea →
  // POST /parse-ingredients (one round-trip) → a preview list (qty/unit/name/notes
  // + an incomplete-parse warning) → import all into the edit form.
  import Icon from '#lib/shell/Icon.svelte';
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { NewIngredientInput } from '../recipeEditStore.svelte';
  import type { ParsedIngredientDto } from '../types';
  import { parseIngredients } from '../api';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    categories: string[];
    onClose: () => void;
    onImport: (rows: NewIngredientInput[]) => void;
  }

  let { open, categories, onClose, onImport }: Props = $props();

  let dialogEl: HTMLDialogElement | null = $state(null);
  let pastedText = $state('');
  let parsed = $state<ParsedIngredientDto[]>([]);
  let parsing = $state(false);
  let parseTimer: ReturnType<typeof setTimeout> | null = null;

  backCloses('bulk-paste', () => open, () => handleClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) dialogEl.showModal();
    else if (!open && dialogEl.open) dialogEl.close();
  });

  function findCategory(suggested: string): string {
    const match = categories.find((c) => c.toLowerCase() === suggested.toLowerCase());
    return match ?? categories[0] ?? 'Pantry';
  }

  function onText(value: string): void {
    pastedText = value;
    if (parseTimer) clearTimeout(parseTimer);
    const lines = value
      .split(/\r?\n/)
      .map((l) => l.trim())
      .filter((l) => l.length > 0);
    if (lines.length === 0) {
      parsed = [];
      return;
    }
    parseTimer = setTimeout(async () => {
      parsing = true;
      try {
        parsed = await parseIngredients(lines);
      } catch {
        parsed = [];
      } finally {
        parsing = false;
      }
    }, 300);
  }

  function removeRow(index: number): void {
    parsed = parsed.filter((_, i) => i !== index);
  }

  function reset(): void {
    pastedText = '';
    parsed = [];
    parsing = false;
  }

  function handleClose(): void {
    reset();
    onClose();
  }

  function importAll(): void {
    const rows: NewIngredientInput[] = parsed.map((p) => ({
      name: p.name,
      quantity: p.quantity,
      unit: p.unit,
      category: findCategory(p.suggestedCategory),
      notes: p.notes,
    }));
    onImport(rows);
    reset();
    onClose();
  }
</script>

<dialog bind:this={dialogEl} onclose={handleClose} class="form-sheet wide">
  {#if open}
    <div>
      <header><h2>Bulk Paste Ingredients</h2></header>

      <div class="body">
        <p class="hint">
          Paste ingredients, one per line. We'll split amounts and units automatically.
        </p>
        <textarea
          class="entry"
          rows="8"
          placeholder="2 cups flour&#10;1/2 lb chicken, boneless&#10;3 cloves garlic, minced"
          value={pastedText}
          oninput={(e) => onText(e.currentTarget.value)}
        ></textarea>

        {#if parsing}
          <p class="waiting">Reading ingredients…</p>
        {:else if parsed.length > 0}
          <h3>Ingredients preview ({parsed.length})</h3>
          <div class="found">
            {#each parsed as p, i (i)}
              <div class="one" class:unsure={!p.isComplete}>
                <b>{p.name}</b>
                <button type="button" aria-label="Remove" onclick={() => removeRow(i)}><Icon name="close" size={18} /></button>
                <span class="amounts">
                  <span>Qty: {p.quantity ?? '—'}</span>
                  <span>Unit: {p.unit ?? '—'}</span>
                </span>
                {#if p.notes}
                  <span class="amounts">Notes: {p.notes}</span>
                {/if}
                {#if !p.isComplete}
                  <span class="check">Check this line after adding — amount or unit wasn't clear.</span>
                {/if}
              </div>
            {/each}
          </div>
        {/if}
      </div>

      <footer>
        <button type="button" class="b-plain" onclick={handleClose}>Cancel</button>
        <button type="button" class="b-now" onclick={importAll} disabled={parsed.length === 0}>
          Import {parsed.length} Ingredient{parsed.length !== 1 ? 's' : ''}
        </button>
      </footer>
    </div>
  {/if}
  <Toasts />
</dialog>

<style>
  h3 {
    margin: 0;
    font: 650 1.0625rem/1.3 var(--ui);
  }
  .found {
    display: grid;
    gap: 3px;
  }
  .one {
    display: grid;
    grid-template-columns: minmax(0, 1fr) 44px;
    padding: 8px 0 10px 14px;
    background: var(--recess);
    line-height: 1.35;
    overflow-wrap: anywhere;
  }
  .one > * {
    grid-column: 1;
  }
  .one b {
    font-weight: 600;
    font-size: 1.0625rem;
  }
  .one button {
    grid-area: 1 / 2 / span 2;
    display: grid;
    place-items: center;
    height: 44px;
    padding: 0;
    border: 0;
    border-radius: 8px;
    background: none;
    color: var(--text-soft);
    cursor: pointer;
  }
  .one button:hover {
    background: var(--color-action-hover);
    color: var(--text);
  }
  .amounts {
    display: flex;
    flex-wrap: wrap;
    gap: 0 16px;
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  .check {
    color: var(--color-warning);
    font-size: 0.9375rem;
  }
</style>
