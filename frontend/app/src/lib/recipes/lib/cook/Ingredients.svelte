<script lang="ts">
  import type { RecipeIngredientFullDto } from '../types';
  import type { CookSession } from './session.svelte.ts';
  import { amountText } from './units.ts';

  // What goes in, amount first. The whole row ticks: it is pressed with a knuckle.

  interface Props {
    ingredients: RecipeIngredientFullDto[];
    factor: number;
    session: CookSession;
  }

  let { ingredients, factor, session }: Props = $props();

  const groups = $derived.by(() => {
    const out: { name: string | null; items: RecipeIngredientFullDto[] }[] = [];
    for (const item of ingredients.toSorted((a, b) => a.sortOrder - b.sortOrder)) {
      const last = out.at(-1);
      if (last && last.name === item.groupName) last.items.push(item);
      else out.push({ name: item.groupName, items: [item] });
    }
    return out;
  });
</script>

{#each groups as group, g (g)}
  {#if group.name}<h3>{group.name}</h3>{/if}
  <ul>
    {#each group.items as item (item.ingredientId)}
      {@const got = session.ticked.has(item.ingredientId)}
      <li>
        <button type="button" role="checkbox" aria-checked={got} class:got onclick={() => session.tick(item.ingredientId)}>
          <span class="amount">{item.quantity == null ? (item.unit ?? '') : amountText(item.quantity, item.unit, factor)}</span>
          <span class="name">
            {item.name}{#if item.notes}<i>{item.notes}</i>{/if}
          </span>
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="m5 12.5 4.6 4.6L19 7.5" /></svg>
        </button>
      </li>
    {/each}
  </ul>
{/each}

<style>
  h3 {
    margin: 18px 0 2px;
    font: 650 1.0625rem/1.25 var(--ui);
  }
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  li + li {
    border-top: 1px solid var(--line);
  }
  button {
    display: grid;
    grid-template-columns: 5.6rem minmax(0, 1fr) 26px;
    align-items: center;
    gap: 12px;
    width: 100%;
    min-height: 52px;
    padding: 8px 0;
    border: 0;
    background: none;
    color: inherit;
    font: 500 1.0625rem/1.25 var(--ui);
    text-align: left;
    cursor: pointer;
    touch-action: manipulation;
  }
  .amount {
    font-weight: 700;
    font-variant-numeric: lining-nums;
  }
  .name {
    overflow-wrap: anywhere;
  }
  i {
    display: block;
    font-style: normal;
    font-size: 0.9375rem;
    color: var(--text-soft);
  }
  svg {
    width: 26px;
    height: 26px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.6;
    stroke-linecap: round;
    stroke-linejoin: round;
    border-radius: 50%;
    box-shadow: inset 0 0 0 1.5px var(--color-line-strong);
  }
  path {
    stroke-dasharray: 24;
    stroke-dashoffset: 24;
    transition: stroke-dashoffset var(--quick);
  }
  .got {
    color: var(--text-soft);
  }
  .got .amount,
  .got .name {
    text-decoration: line-through;
    text-decoration-thickness: 1.5px;
  }
  .got svg {
    box-shadow: none;
    color: var(--text);
  }
  .got path {
    stroke-dashoffset: 0;
  }
</style>
