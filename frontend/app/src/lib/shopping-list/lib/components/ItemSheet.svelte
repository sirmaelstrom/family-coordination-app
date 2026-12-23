<script lang="ts">
  import { untrack } from 'svelte';
  import Sheet from '#lib/tonight/Sheet.svelte';
  import type { ShoppingListItemDto } from '../types';

  // Everything about one item: what, how much, which aisle. The amounts are typed, so "½" or a wrong unit can be put
  // right here.

  export interface ItemFormValue {
    name: string;
    quantity: number | null;
    unit: string | null;
    category: string;
  }

  interface Props {
    item: ShoppingListItemDto | null;
    aisles: string[];
    submitting: boolean;
    onClose: () => void;
    onSubmit: (value: ItemFormValue) => Promise<void>;
    onDelete: (item: ShoppingListItemDto) => void;
  }

  let { item, aisles, submitting, onClose, onSubmit, onDelete }: Props = $props();

  let name = $state('');
  let quantity = $state('');
  let unit = $state('');
  let category = $state('');

  const itemId = $derived(item?.id);
  // Filled when an item opens. A change to it after that leaves what has been typed alone.
  $effect.pre(() => {
    if (itemId === undefined) return;
    untrack(() => {
      if (!item) return;
      name = item.name;
      quantity = item.quantity == null ? '' : String(item.quantity);
      unit = item.unit ?? '';
      category = item.category;
    });
  });
  const options = $derived(category && !aisles.includes(category) ? [...aisles, category] : aisles);

  function save(e: SubmitEvent): void {
    e.preventDefault();
    if (!name.trim() || submitting) return;
    const typed = quantity.trim() === '' ? null : Number(quantity);
    void onSubmit({
      name: name.trim(),
      quantity: typed != null && Number.isFinite(typed) ? typed : null,
      unit: unit.trim() || null,
      category,
    });
  }
</script>

<Sheet open={item != null} name="item" title="Edit item" doneLabel="Cancel" {onClose}>
  <form onsubmit={save}>
    <label>
      <span>Name</span>
      <input type="text" bind:value={name} required autocomplete="off" />
    </label>
    <div class="two">
      <label>
        <span>Quantity</span>
        <input type="text" inputmode="decimal" pattern="[0-9]*\.?[0-9]*" bind:value={quantity} />
      </label>
      <label>
        <span>Unit</span>
        <input type="text" bind:value={unit} autocomplete="off" placeholder="e.g. lb, box" />
      </label>
    </div>
    <label>
      <span>Category</span>
      <select bind:value={category}>
        {#each options as c (c)}<option value={c}>{c}</option>{/each}
      </select>
    </label>
    {#if item?.addedByName}<p>Added by {item.addedByName}</p>{/if}
    <div class="ends">
      <button type="button" class="b-text" onclick={() => item && onDelete(item)}>Delete</button>
      <button type="submit" class="b-now" disabled={submitting || !name.trim()}>{submitting ? 'Saving…' : 'Save'}</button>
    </div>
  </form>
</Sheet>

<style>
  form {
    display: grid;
    gap: 14px;
  }
  .two {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 12px;
  }
  label {
    display: grid;
    gap: 5px;
    font-size: 0.9375rem;
    color: var(--text-soft);
  }
  input,
  select {
    width: 100%;
    height: 50px;
    padding: 0 12px;
    border: 1.5px solid var(--color-line-strong);
    border-radius: 8px;
    background: var(--paper);
    color: var(--text);
    font: 500 1.0625rem/1 var(--ui);
  }
  p {
    margin: 0;
    font-size: 0.9375rem;
    color: var(--text-soft);
  }
  .ends {
    display: flex;
    justify-content: space-between;
    margin-top: 4px;
  }
  .ends .b-text {
    margin-left: -10px;
    color: var(--danger);
  }
  .ends .b-now {
    min-width: 150px;
  }
</style>
