<script lang="ts">
  import Icon from '#lib/shell/Icon.svelte';
  import { storedAmount } from '#lib/recipes/lib/cook/units.ts';
  import { oneTap } from '../oneTap.ts';
  import type { ShoppingListItemDto } from '../types';
  import { WAIT_CUE_MS, waitingRows } from '../waitingCue.svelte.ts';

  // One thing to buy. The row ticks it; the amount at the end opens what can be changed about it.

  interface Props {
    item: ShoppingListItemDto;
    pending: boolean;
    open: boolean;
    onTick: () => void;
    /** Move it up or down its aisle from the keyboard. */
    onShift: (by: -1 | 1) => void;
    onOpen: () => void;
    onQuantity: (delta: number) => void;
    onEdit: () => void;
    onDelete: () => void;
  }

  let { item, pending, open, onTick, onShift, onOpen, onQuantity, onEdit, onDelete }: Props = $props();
  const amount = $derived(item.quantity == null ? (item.unit ?? '') : storedAmount(item.quantity, item.unit));

  // "Not saved yet" waits WAIT_CUE_MS so a fast answer never flashes it; it stays until the write settles.
  let waiting = $state(false);
  $effect(() => {
    if (!pending) {
      waiting = false;
      return;
    }
    const t = setTimeout(() => (waiting = true), WAIT_CUE_MS);
    return () => clearTimeout(t);
  });
  $effect(() => {
    if (!waiting) return;
    const id = item.id;
    waitingRows.set(id, item.name);
    return () => waitingRows.delete(id);
  });
  const cueId = $derived(`wait-${item.id}`);
  // It stands where the amount does. If the amount has the focus, the row's own tick takes it.
  let tickEl = $state<HTMLButtonElement>();
  let amountEl = $state<HTMLButtonElement>();
  $effect(() => {
    if (waiting && document.activeElement === amountEl) tickEl?.focus();
  });
  const tapTick = oneTap(() => onTick());

  function shift(e: KeyboardEvent): void {
    const by = e.key === 'ArrowUp' ? -1 : e.key === 'ArrowDown' ? 1 : 0;
    if (!by || !e.altKey) return;
    e.preventDefault();
    onShift(by);
  }
</script>

<li class:got={item.isChecked} class:open class:pending class:unsaved={waiting}>
  <button type="button" class="tick" role="checkbox" aria-checked={item.isChecked} aria-describedby={waiting ? cueId : undefined} aria-keyshortcuts="Alt+ArrowUp Alt+ArrowDown" bind:this={tickEl} onclick={tapTick} onkeydown={shift}>
    <svg viewBox="0 0 24 24" aria-hidden="true"><path d="m5 12.5 4.6 4.6L19 7.5" /></svg>
    <span class="name">{item.name}</span>
  </button>
  <!-- A fixed box, whatever is in it: a save state can stand here without moving the row. -->
  <div class="side">
    {#if waiting}<span class="wait" id={cueId}>Not saved yet</span>{/if}
    <button type="button" tabindex={waiting ? -1 : undefined} bind:this={amountEl} aria-expanded={open} aria-label="Edit {item.name}{amount ? `, ${amount}` : ''}" onclick={onOpen}>
      {#if amount}{amount}{:else}
        <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 16l.7-3.200L13.600 3.900l2.500 2.500L7.200 15.300z" /></svg>
      {/if}
    </button>
  </div>
  {#if open}
    <div class="change">
      {#if item.quantity != null}
        <button type="button" aria-label="Decrease quantity" disabled={pending || item.quantity <= 1} onclick={() => onQuantity(-1)}>
          <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12" /></svg>
        </button>
        <button type="button" aria-label="Increase quantity" disabled={pending} onclick={() => onQuantity(1)}>
          <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12M10 4v12" /></svg>
        </button>
      {/if}
      <button type="button" class="edit" onclick={onEdit}>Edit item</button>
      <button type="button" aria-label="Delete item" onclick={onDelete}><Icon name="delete" size={20} /></button>
      {#if item.addedByName}<span class="by">Added by {item.addedByName}</span>{/if}
    </div>
  {/if}
</li>

<style>
  li {
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    border-bottom: 1px solid var(--line);
    background: var(--paper);
  }
  button {
    border: 0;
    background: none;
    color: inherit;
    font: 500 1rem/1.2 var(--ui);
    cursor: pointer;
    touch-action: manipulation;
    -webkit-tap-highlight-color: transparent;
  }
  button:focus-visible {
    outline-offset: -3px;
  }
  .tick {
    display: grid;
    grid-template-columns: 30px minmax(0, 1fr);
    align-items: center;
    gap: 12px;
    min-height: var(--row, 58px);
    padding: 5px 0 5px 20px;
    text-align: left;
  }
  .name {
    font-size: 1.125rem;
    line-height: 1.2;
    overflow-wrap: anywhere;
  }
  .tick svg {
    width: 30px;
    height: 30px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.6;
    stroke-linecap: round;
    stroke-linejoin: round;
    border-radius: 50%;
    box-shadow: inset 0 0 0 2px var(--color-line-strong);
    transition: background-color var(--quick);
  }
  .tick path {
    stroke-dasharray: 24;
    stroke-dashoffset: 24;
    transition: stroke-dashoffset var(--quick);
  }
  .got {
    background: none;
    color: var(--text-soft);
  }
  .got .name {
    text-decoration: line-through;
    text-decoration-thickness: 1.5px;
  }
  .got .tick svg {
    background: var(--now);
    color: var(--on-now);
    box-shadow: none;
  }
  .got path {
    stroke-dashoffset: 0;
  }
  /* Never shown as saved before it is: the tick stays faint until the answer comes. */
  .pending .tick {
    opacity: 0.6;
  }
  .side {
    position: relative;
    display: grid;
    align-content: center;
    width: 110px;
    height: var(--row, 58px);
  }
  .side button {
    justify-self: end;
    min-width: 48px;
    min-height: min(48px, var(--row, 48px));
    max-width: 100%;
    padding: 0 20px 0 0;
    font-size: 0.9375rem;
    font-weight: 650;
    text-align: right;
  }
  .unsaved .side button {
    opacity: 0;
    pointer-events: none;
  }
  .wait {
    position: absolute;
    inset: 0;
    display: grid;
    place-content: center end;
    padding-right: 20px;
    color: var(--text);
    font: 600 0.875rem/1.15 var(--ui);
    white-space: nowrap;
  }
  .side svg {
    width: 20px;
    height: 20px;
    fill: none;
    stroke: var(--text-soft);
    stroke-width: 1.7;
    stroke-linejoin: round;
    vertical-align: middle;
  }
  .change {
    grid-column: 1 / -1;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
    padding: 0 20px 12px 62px;
  }
  .change button {
    display: grid;
    place-items: center;
    min-width: 48px;
    height: 48px;
    border-radius: 8px;
    background: var(--recess);
  }
  .change button:disabled {
    opacity: 0.45;
  }
  .change svg {
    width: 20px;
    height: 20px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.2;
    stroke-linecap: round;
  }
  .by {
    flex: 1 0 100%;
    color: var(--text-soft);
    font: 500 0.9375rem/1.3 var(--ui);
  }
  .change .edit {
    margin-left: auto;
    padding: 0 14px;
    font-weight: 600;
  }
  @media (min-width: 640px) {
    .tick {
      padding-left: 6px;
    }
    .side {
      width: 118px;
    }
    .side button {
      padding-right: 8px;
      white-space: nowrap;
    }
    .wait {
      padding-right: 8px;
    }
    .change {
      padding: 0 8px 12px 48px;
    }
  }
  @media (min-width: 960px) and (pointer: fine) {
    li {
      --row: 32px;
      border: 0;
      background: none;
    }
    .tick {
      grid-template-columns: 20px minmax(0, 1fr);
      gap: 9px;
      padding: 3px 0 3px 8px;
    }
    .tick:hover,
    .side button:hover {
      background: color-mix(in srgb, var(--paper) 90%, var(--text));
    }
    .name {
      font-size: 1rem;
    }
    .tick svg {
      width: 20px;
      height: 20px;
      box-shadow: inset 0 0 0 1.5px var(--color-line-strong);
    }
    .side {
      width: max-content;
      min-width: 88px;
      max-width: 130px;
      height: auto;
      align-content: stretch;
    }
    .wait {
      font-size: 0.8125rem;
    }
    .side button {
      min-height: 100%;
      padding: 0 8px 0 4px;
      font-size: 0.9375rem;
      font-weight: 600;
      color: var(--text-soft);
    }
    .open {
      background: var(--recess);
    }
    .change {
      padding: 2px 8px 8px 37px;
    }
    .change .edit {
      padding: 0 10px;
    }
    .change button {
      min-width: 34px;
      height: 36px;
      background: var(--paper);
    }
  }
</style>
