<script lang="ts">
  // Ingredient list (mirrors IngredientList.razor): drag-reorder via
  // svelte-dnd-action (the chores pattern), INLINE edit (the row swaps to the
  // same qty / unit / name / category / notes fields the add-entry collects,
  // with save/cancel — replaces the old remove-and-re-add flow), and
  // delete-with-undo (the undo lives on the toast). Quantities use the EXACT
  // formatter (formatExactQuantity — entered values are precise). Dragging is
  // disabled while a row is being edited (typing in inputs must not start a drag).
  import type { IngredientRow, IngredientUpdate } from '../recipeEditStore.svelte';
  import { formatExactQuantity } from '../quantity';
  import Icon from '#lib/shell/Icon.svelte';
  import { dndzone, type DndEvent } from 'svelte-dnd-action';
  import { dropReplayedClick } from '#lib/shared/dnd.ts';

  interface Props {
    ingredients: IngredientRow[];
    categories: string[];
    onReorder: (rows: IngredientRow[]) => void;
    onUpdate: (id: number, patch: IngredientUpdate) => void;
    onRemove: (id: number) => void;
  }

  let { ingredients, categories, onReorder, onUpdate, onRemove }: Props = $props();

  // Same static unit list as the add-entry (IngredientEntry).
  const UNITS = [
    'cup', 'cups', 'tbsp', 'tsp', 'oz', 'lb', 'lbs', 'g', 'kg', 'ml', 'l',
    'clove', 'cloves', 'can', 'cans', 'bunch', 'slice', 'slices', 'piece', 'pieces',
  ];

  // Local copy svelte-dnd-action mutates during a drag; resynced from the source
  // whenever we're NOT dragging (chores pattern — avoids fighting the library).
  let rows = $state<IngredientRow[]>([]);
  let dragging = $state(false);
  $effect(() => {
    if (!dragging) rows = [...ingredients];
  });

  // ── Inline edit state (one row at a time; fields are strings while editing) ──
  let editingId = $state<number | null>(null);
  let editQuantity = $state('');
  let editUnit = $state('');
  let editName = $state('');
  let editCategory = $state('Pantry');
  let editNotes = $state('');

  function startEdit(ing: IngredientRow): void {
    editingId = ing.id;
    editQuantity = ing.quantity != null ? String(ing.quantity) : '';
    editUnit = ing.unit ?? '';
    editName = ing.name;
    editCategory = ing.category;
    editNotes = ing.notes ?? '';
  }

  function cancelEdit(): void {
    editingId = null;
  }

  function saveEdit(): void {
    if (editingId == null || !editName.trim()) return;
    const q = editQuantity.trim() === '' ? null : Number(editQuantity);
    onUpdate(editingId, {
      name: editName.trim(),
      quantity: q != null && !Number.isNaN(q) ? q : null,
      unit: editUnit.trim() === '' ? null : editUnit.trim(),
      category: editCategory,
      notes: editNotes.trim() === '' ? null : editNotes.trim(),
    });
    editingId = null;
  }

  function handleEditKeydown(e: KeyboardEvent): void {
    if (e.key === 'Enter') {
      e.preventDefault();
      saveEdit();
    } else if (e.key === 'Escape') {
      e.preventDefault();
      cancelEdit();
    }
  }

  function handleConsider(e: CustomEvent<DndEvent<IngredientRow>>): void {
    dragging = true;
    rows = e.detail.items;
  }
  function handleFinalize(e: CustomEvent<DndEvent<IngredientRow>>): void {
    rows = e.detail.items;
    onReorder([...rows]);
    dragging = false;
  }

  function formatLine(ing: IngredientRow): string {
    const parts: string[] = [];
    if (ing.quantity != null) parts.push(formatExactQuantity(ing.quantity));
    if (ing.unit) parts.push(ing.unit);
    parts.push(ing.name);
    return parts.join(' ');
  }

</script>

{#if ingredients.length === 0}
  <div class="hint">No ingredients yet. Use the form above to add ingredients.</div>
{:else}
  <ul
    class="flat-rows"
    use:dndzone={{
      items: rows,
      flipDurationMs: 150,
      dropTargetStyle: {},
      delayTouchStart: 250,
      dragDisabled: editingId != null,
    }}
    onclickcapture={dropReplayedClick}
    onconsider={handleConsider}
    onfinalize={handleFinalize}
  >
    {#each rows as ing (ing.id)}
      <li class:editing={ing.id === editingId}>
        {#if ing.id === editingId}
          <div class="parts">
            <label class="field qty">
              <span>Quantity</span>
              <input type="text" bind:value={editQuantity} onkeydown={handleEditKeydown} />
            </label>
            <label class="field unit">
              <span>Unit</span>
              <input
                type="text"
                list="rc-il-unit-list"
                bind:value={editUnit}
                onkeydown={handleEditKeydown}
              />
              <datalist id="rc-il-unit-list">
                {#each UNITS as u (u)}
                  <option value={u}></option>
                {/each}
              </datalist>
            </label>
            <label class="field name">
              <span>Ingredient</span>
              <input type="text" bind:value={editName} onkeydown={handleEditKeydown} />
            </label>
            <label class="field cat">
              <span>Category</span>
              <select bind:value={editCategory}>
                {#each categories as cat (cat)}
                  <option value={cat}>{cat}</option>
                {/each}
                {#if !categories.includes(editCategory)}
                  <option value={editCategory}>{editCategory}</option>
                {/if}
              </select>
            </label>
            <label class="field notes">
              <span>Notes (optional)</span>
              <input type="text" bind:value={editNotes} onkeydown={handleEditKeydown} />
            </label>
            <div class="ends">
              <button type="button" class="b-plain" onclick={cancelEdit}>Cancel</button>
              <button type="button" class="b-now" onclick={saveEdit} disabled={!editName.trim()}>
                Save
              </button>
            </div>
          </div>
        {:else}
          <span class="row-grip" aria-hidden="true"></span>
          <span class="what">
            {formatLine(ing).replace(/(\d)\/(\d)/g, '$1⁄$2')}
            {#if ing.notes}<small>{ing.notes}</small>{/if}
          </span>
          <span class="aisle">{ing.category}</span>
          <span class="acts">
            <button type="button" class="row-tool" aria-label="Edit ingredient" onclick={() => startEdit(ing)}>
              <Icon name="edit" size={18} />
            </button>
            <button
              type="button"
              class="row-tool"
              aria-label="Delete ingredient"
              onclick={() => onRemove(ing.id)}
            >
              <Icon name="delete" size={18} />
            </button>
          </span>
        {/if}
      </li>
    {/each}
  </ul>
{/if}

<style>
  li {
    display: grid;
    grid-template-columns: 30px minmax(0, 1fr) auto auto;
    align-items: center;
    min-height: 50px;
    background: var(--paper);
    cursor: grab;
  }
  .editing {
    display: block;
    padding: 14px;
    cursor: default;
  }
  .what {
    padding: 8px 8px 8px 0;
    font-size: 1.0625rem;
    font-weight: 500;
    line-height: 1.25;
    overflow-wrap: anywhere;
  }
  small {
    display: block;
    color: var(--text-soft);
    font-size: 0.9375rem;
    font-weight: 400;
  }
  .aisle {
    padding-right: 6px;
    color: var(--text-soft);
    font-size: 0.9375rem;
    white-space: nowrap;
  }
  .acts {
    display: flex;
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
  .ends {
    grid-column: 1 / -1;
    display: flex;
    justify-content: flex-end;
    gap: 6px;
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
  @media (max-width: 599.98px) {
    .aisle {
      display: none;
    }
  }
</style>
