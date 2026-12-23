<script lang="ts">
  // Ingredient entry (mirrors IngredientEntry.razor): a raw NL input that parses
  // on Enter/Tab/blur via POST /parse-ingredient, revealing editable qty / unit /
  // name / category / notes fields. Unit autocomplete is a static list; the
  // ingredient-name autocomplete pulls server suggestions (≥2 chars). A "Bulk
  // Paste" button opens the bulk dialog (hosted by EditApp).
  import Icon from '#lib/shell/Icon.svelte';
  import type { NewIngredientInput } from '../recipeEditStore.svelte';
  import { parseIngredient, ingredientSuggestions } from '../api';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';

  interface Props {
    categories: string[];
    onAdd: (input: NewIngredientInput) => void;
  }

  let { categories, onAdd }: Props = $props();

  const UNITS = [
    'cup', 'cups', 'tbsp', 'tsp', 'oz', 'lb', 'lbs', 'g', 'kg', 'ml', 'l',
    'clove', 'cloves', 'can', 'cans', 'bunch', 'slice', 'slices', 'piece', 'pieces',
  ];

  let rawInput = $state('');
  let showParsed = $state(false);
  let quantity = $state('');
  let unit = $state('');
  let name = $state('');
  let category = $state('Pantry');
  let notes = $state('');
  let parsing = $state(false);

  let nameSuggestions = $state<string[]>([]);
  let suggestTimer: ReturnType<typeof setTimeout> | null = null;

  function findCategory(suggested: string): string {
    const match = categories.find((c) => c.toLowerCase() === suggested.toLowerCase());
    return match ?? categories[0] ?? 'Pantry';
  }

  async function parseInput(): Promise<void> {
    if (!rawInput.trim() || parsing) return;
    parsing = true;
    try {
      const parsed = await parseIngredient(rawInput);
      quantity = parsed.quantity != null ? String(parsed.quantity) : '';
      unit = parsed.unit ?? '';
      name = parsed.name;
      notes = parsed.notes ?? '';
      category = findCategory(parsed.suggestedCategory);
      showParsed = true;
    } catch {
      showToast({ message: "Couldn't parse that ingredient.", kind: 'error' });
    } finally {
      parsing = false;
    }
  }

  async function add(): Promise<void> {
    if (!showParsed) {
      await parseInput();
      if (!showParsed) return;
    }
    if (!name.trim()) return;
    const q = quantity.trim() === '' ? null : Number(quantity);
    onAdd({
      name: name.trim(),
      quantity: q != null && !Number.isNaN(q) ? q : null,
      unit: unit.trim() === '' ? null : unit.trim(),
      category,
      notes: notes.trim() === '' ? null : notes.trim(),
    });
    reset();
  }

  function reset(): void {
    rawInput = '';
    showParsed = false;
    quantity = '';
    unit = '';
    name = '';
    category = categories[0] ?? 'Pantry';
    notes = '';
    nameSuggestions = [];
  }

  function handleKeyDown(e: KeyboardEvent): void {
    if (e.key === 'Enter') {
      e.preventDefault();
      if (showParsed) void add();
      else if (rawInput.trim()) void parseInput();
    } else if (e.key === 'Tab' && !showParsed && rawInput.trim()) {
      void parseInput();
    }
  }

  function handleRawBlur(): void {
    if (!showParsed && rawInput.trim()) void parseInput();
  }

  function onNameInput(value: string): void {
    name = value;
    if (suggestTimer) clearTimeout(suggestTimer);
    if (value.trim().length < 2) {
      nameSuggestions = [];
      return;
    }
    suggestTimer = setTimeout(async () => {
      try {
        nameSuggestions = await ingredientSuggestions(value.trim());
      } catch {
        nameSuggestions = [];
      }
    }, 300);
  }
</script>

<div class="new">
  <div class="entry-line">
    <input
      type="text"
      class="entry"
      placeholder="Add ingredient (e.g., '2 cups flour' or '1/2 lb chicken, boneless')"
      bind:value={rawInput}
      onkeydown={handleKeyDown}
      onblur={handleRawBlur}
    />
    <button type="button" class="b-plain" aria-label="Parse / add" onclick={add}><Icon name="add" size={22} /></button>
  </div>

  {#if showParsed}
    <div class="parts">
      <label class="field qty">
        <span>Quantity</span>
        <input type="text" bind:value={quantity} />
      </label>
      <label class="field unit">
        <span>Unit</span>
        <input type="text" list="rc-unit-list" bind:value={unit} />
        <datalist id="rc-unit-list">
          {#each UNITS as u (u)}
            <option value={u}></option>
          {/each}
        </datalist>
      </label>
      <label class="field name">
        <span>Ingredient</span>
        <input
          type="text"
          list="rc-name-list"
          value={name}
          oninput={(e) => onNameInput(e.currentTarget.value)}
        />
        <datalist id="rc-name-list">
          {#each nameSuggestions as s (s)}
            <option value={s}></option>
          {/each}
        </datalist>
      </label>
      <label class="field cat">
        <span>Category</span>
        <select bind:value={category}>
          {#each categories as cat (cat)}
            <option value={cat}>{cat}</option>
          {/each}
        </select>
      </label>
      <div class="add">
        <button type="button" class="b-plain" onclick={add}>Add</button>
      </div>
      <label class="field notes">
        <span>Notes (optional)</span>
        <input type="text" bind:value={notes} />
      </label>
    </div>
  {/if}
</div>

<style>
  .new {
    display: grid;
    gap: 14px;
  }
  .entry-line {
    flex-wrap: nowrap;
  }
  .entry-line .b-plain {
    padding: 0 14px;
  }
  .parts {
    display: grid;
    grid-template-columns: repeat(12, minmax(0, 1fr));
    gap: 10px;
  }
  .qty,
  .unit {
    grid-column: span 3;
  }
  .name {
    grid-column: span 6;
  }
  .cat {
    grid-column: span 5;
  }
  .notes {
    grid-column: span 7;
  }
  .add {
    grid-column: 1 / -1;
    display: grid;
    justify-content: end;
  }
  .add button {
    min-width: 132px;
  }
  @media (max-width: 599.98px) {
    .qty,
    .unit {
      grid-column: span 6;
    }
    .name,
    .cat,
    .notes {
      grid-column: 1 / -1;
    }
  }
</style>
