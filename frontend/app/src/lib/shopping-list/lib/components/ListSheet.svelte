<script lang="ts">
  import Sheet from '#lib/tonight/Sheet.svelte';
  import type { ShoppingListDto, ShoppingListSummaryDto } from '../types';

  // The other lists, then what can be done with this one.

  export type ListAction = 'new' | 'rename' | 'generate' | 'regenerate' | 'clear-checked' | 'favorite' | 'archive' | 'past-lists';

  interface Props {
    open: boolean;
    lists: ShoppingListSummaryDto[];
    list: ShoppingListDto | null;
    onClose: () => void;
    onSelect: (listId: number) => void;
    onAction: (action: ListAction) => void;
  }

  let { open, lists, list, onClose, onSelect, onAction }: Props = $props();

  const actions = $derived<[ListAction, string][]>([
    ['generate', 'Make shopping list'],
    ['new', 'Create New List'],
    ...(list
      ? ([
          ['rename', 'Rename List'],
          ...(list.hasMealPlan ? [['regenerate', 'Regenerate from Meal Plan']] : []),
          ...(list.items.some((i) => i.isChecked) ? [['clear-checked', 'Clear checked']] : []),
          ['favorite', list.isFavorite ? 'Remove from favorites' : 'Add to favorites'],
          ['archive', 'Archive List'],
        ] as [ListAction, string][])
      : []),
    ['past-lists', 'Past Lists'],
  ]);

  function choose(act: () => void): void {
    onClose();
    act();
  }
</script>

<Sheet {open} name="lists" title="List options" {onClose}>
  <ul class="lists">
    {#each lists as l (l.id)}
      {@const here = l.id === list?.id}
      <li>
        <button type="button" class:here aria-current={here ? 'true' : undefined} onclick={() => choose(() => !here && onSelect(l.id))}>
          <span>{l.name}</span>
          <span>{l.uncheckedCount} left</span>
        </button>
      </li>
    {/each}
  </ul>
  <ul>
    {#each actions as [action, label] (action)}
      <li><button type="button" onclick={() => choose(() => onAction(action))}>{label}</button></li>
    {/each}
  </ul>
</Sheet>

<style>
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  button {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    width: 100%;
    min-height: 48px;
    padding: 6px 0;
    border: 0;
    background: none;
    color: inherit;
    font: 500 1.0625rem/1.25 var(--ui);
    text-align: left;
    cursor: pointer;
  }
  .lists {
    display: grid;
    gap: 3px;
    margin: 4px 0 14px;
  }
  .lists button {
    min-height: 58px;
    padding: 8px 14px;
    background: var(--paper);
    font: 600 1.125rem/1.2 var(--dish);
  }
  .lists button span:last-child {
    flex: none;
    font: 500 0.9375rem/1 var(--ui);
    color: var(--text-soft);
  }
  .lists .here,
  .lists .here span:last-child {
    background: var(--now);
    color: var(--on-now);
  }
</style>
