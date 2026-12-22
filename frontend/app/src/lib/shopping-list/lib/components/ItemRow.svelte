<script lang="ts">
  import type { ShoppingListItemDto } from '../types';
  import UserAvatar from '#lib/shared/UserAvatar.svelte';
  import { oneTap } from '../oneTap.ts';
  import { WAIT_CUE_MS, waitingRows } from '../waitingCue.svelte.ts';

  interface Props {
    item: ShoppingListItemDto;
    pending: boolean;
    draggable: boolean;
    onToggle: (item: ShoppingListItemDto) => void;
    onQuantity: (item: ShoppingListItemDto, delta: number) => void;
    onEdit: (item: ShoppingListItemDto) => void;
    onDelete: (item: ShoppingListItemDto) => void;
  }

  let { item, pending, draggable, onToggle, onQuantity, onEdit, onDelete }: Props = $props();

  // The cue waits WAIT_CUE_MS so a fast answer never flashes it; it stays until the write settles.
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
  const cueId = $derived(`sl-wait-${item.id}`);
  // The cue takes the edit/delete box, so its buttons fade out; a focused one hands focus to the row's own toggle.
  let actionsEl: HTMLDivElement | undefined = $state();
  let bodyEl: HTMLButtonElement | undefined = $state();
  $effect(() => {
    if (waiting && actionsEl?.contains(document.activeElement)) bodyEl?.focus();
  });

  const tapCheckbox = oneTap(() => onToggle(item));
  const tapBody = oneTap(() => onToggle(item));

  function formatQuantity(q: number): string {
    if (q === Math.floor(q)) return q.toFixed(0);
    return q.toFixed(2).replace(/0+$/, '').replace(/\.$/, '');
  }
</script>

<div class="sl-item-row" class:checked={item.isChecked} class:pending class:waiting>
  {#if draggable}
    <span class="sl-drag-handle" aria-label="Drag to reorder" title="Drag to reorder">
      <svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true">
        <path
          d="M8 6h2v2H8zM14 6h2v2h-2zM8 11h2v2H8zM14 11h2v2h-2zM8 16h2v2H8zM14 16h2v2h-2z"
          fill="currentColor"
        />
      </svg>
    </span>
  {/if}

  <button
    type="button"
    class="sl-checkbox"
    onclick={tapCheckbox}
    aria-pressed={item.isChecked}
    aria-label={item.isChecked ? 'Uncheck item' : 'Check item'}
  >
    {#if item.isChecked}
      <svg viewBox="0 0 24 24" width="18" height="18">
        <path d="M9 16.2 4.8 12l-1.4 1.4L9 19 21 7l-1.4-1.4L9 16.2z" fill="currentColor" />
      </svg>
    {/if}
  </button>

  <button
    type="button"
    class="sl-body"
    onclick={tapBody}
    aria-label="Toggle {item.name}"
    aria-describedby={waiting ? cueId : undefined}
    bind:this={bodyEl}
  >
    <span class="sl-name">{item.name}</span>
  </button>

  {#if item.quantity != null}
    <div class="sl-qty" role="group" aria-label="Adjust quantity">
      <button
        type="button"
        class="sl-qty-btn"
        onclick={() => onQuantity(item, -1)}
        disabled={pending || (item.quantity ?? 0) <= 1}
        aria-label="Decrease quantity"
      >
        <svg viewBox="0 0 24 24" width="18" height="18"><path d="M19 13H5v-2h14v2z" fill="currentColor" /></svg>
      </button>
      <span class="sl-qty-value">{formatQuantity(item.quantity)}</span>
      {#if item.unit}
        <span class="sl-qty-unit">{item.unit}</span>
      {/if}
      <button
        type="button"
        class="sl-qty-btn"
        onclick={() => onQuantity(item, 1)}
        disabled={pending}
        aria-label="Increase quantity"
      >
        <svg viewBox="0 0 24 24" width="18" height="18"><path d="M19 13h-6v6h-2v-6H5v-2h6V5h2v6h6v2z" fill="currentColor" /></svg>
      </button>
    </div>
  {/if}

  {#if item.addedByName}
    <span class="sl-avatar">
      <UserAvatar
        name={item.addedByName}
        initials={item.addedByInitials}
        pictureUrl={item.addedByPictureUrl}
        size={24}
      />
    </span>
  {/if}

  <div class="sl-row-actions" bind:this={actionsEl}>
    {#if waiting}
      <span class="sl-wait" id={cueId}>Not saved yet</span>
    {/if}
    <button
      type="button"
      tabindex={waiting ? -1 : undefined}
      class="sl-icon-btn"
      onclick={() => onEdit(item)}
      aria-label="Edit item"
      title="Edit"
    >
      <svg viewBox="0 0 24 24" width="18" height="18">
        <path d="M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04a1 1 0 0 0 0-1.41l-2.34-2.34a1 1 0 0 0-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z" fill="currentColor" />
      </svg>
    </button>
    <button
      type="button"
      tabindex={waiting ? -1 : undefined}
      class="sl-icon-btn sl-icon-btn-danger"
      onclick={() => onDelete(item)}
      aria-label="Delete item"
      title="Delete"
    >
      <svg viewBox="0 0 24 24" width="18" height="18">
        <path d="M6 19a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2V7H6v12zM19 4h-3.5l-1-1h-5l-1 1H5v2h14V4z" fill="currentColor" />
      </svg>
    </button>
  </div>
</div>

<style>
  .sl-item-row {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 8px 16px;
    min-height: 56px;
    border-bottom: 1px solid var(--color-line);
    transition: background-color 0.15s;
    background: var(--color-surface);
    /* Prevent browser long-press selecting row text / showing the
       context menu on iOS. The drag handle has its own touch-action
       so drag still initiates cleanly. */
    user-select: none;
    -webkit-user-select: none;
    -webkit-touch-callout: none;
  }
  .sl-item-row:last-child {
    border-bottom: none;
  }
  .sl-item-row:hover {
    background: var(--color-action-hover);
  }
  .sl-item-row.pending {
    opacity: 0.6;
  }
  /* Once the cue shows it stays at full strength; the row's parts keep the fade. The cue fills the edit/delete
     box, whose size is fixed in every layout, so nothing moves when it comes or goes. */
  .sl-item-row.pending.waiting {
    opacity: 1;
  }
  .sl-item-row.waiting .sl-drag-handle,
  .sl-item-row.waiting .sl-checkbox,
  .sl-item-row.waiting .sl-body,
  .sl-item-row.waiting .sl-qty,
  .sl-item-row.waiting .sl-avatar {
    opacity: 0.6;
  }
  .sl-item-row.waiting .sl-row-actions {
    opacity: 1;
  }
  /* Not visibility: hidden. An edit dialog that closes after a slow save hands focus back to its button, and a hidden
     button would drop it to the page. They leave the tab order instead (tabindex). */
  .sl-item-row.waiting .sl-icon-btn {
    opacity: 0;
    pointer-events: none;
    transition: none;
  }
  .sl-wait {
    position: absolute;
    inset: 2px 0;
    display: flex;
    align-items: center;
    justify-content: center;
    text-align: center;
    padding: 0 2px;
    border: 1px dashed currentColor;
    border-radius: var(--radius-sm);
    font-size: 0.6875rem;
    line-height: 1.15;
    color: var(--color-text);
  }

  .sl-drag-handle {
    flex-shrink: 0;
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 32px;
    height: 40px;
    margin-right: -4px;
    color: var(--color-text-muted);
    border-radius: var(--radius-sm);
    cursor: grab;
    -webkit-tap-highlight-color: transparent;
    /* Touch drag initiates only from the handle. `touch-action: none` hands
       the full gesture to svelte-dnd-action; body/buttons use pan-y or
       manipulation so touches there scroll or tap but never start a drag.
       Spatial separation replaces the earlier delayTouchStart hack. */
    touch-action: none;
  }
  .sl-drag-handle:hover {
    color: var(--color-text);
    background: var(--color-action-hover);
  }
  .sl-drag-handle:active {
    cursor: grabbing;
    background: var(--color-action-hover);
  }
  @media (pointer: coarse) {
    /* Bigger grab target on touch; 44px is Apple's minimum recommended
       touch target. Darker color + solid bg so the affordance reads. */
    .sl-drag-handle {
      width: 40px;
      height: 48px;
      color: var(--color-text);
      background: var(--color-action-hover);
    }
  }

  .sl-checkbox {
    flex-shrink: 0;
    width: 28px;
    height: 28px;
    padding: 0;
    border: 2px solid var(--color-line-strong);
    border-radius: var(--radius-sm);
    background: transparent;
    display: grid;
    place-items: center;
    color: #fff;
    cursor: pointer;
    transition:
      background-color 0.15s,
      border-color 0.15s;
    -webkit-tap-highlight-color: transparent;
    touch-action: manipulation;
  }
  .sl-item-row.checked .sl-checkbox {
    background: var(--color-primary);
    border-color: var(--color-primary);
  }

  .sl-qty {
    display: inline-flex;
    align-items: center;
    gap: 2px;
    flex-shrink: 0;
    /* Sits on the right, after the (left-aligned) name. A divider separates the
       quantity stepper from the avatar / edit / delete cluster to its right. */
    margin-left: 4px;
    padding-right: 8px;
    border-right: 1px solid var(--color-line);
  }
  .sl-qty-btn {
    width: 32px;
    height: 32px;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--color-text-muted);
    border-radius: 50%;
    display: grid;
    place-items: center;
    cursor: pointer;
    transition: background-color 0.15s;
    -webkit-tap-highlight-color: transparent;
    touch-action: manipulation;
  }
  .sl-qty-btn:hover:not(:disabled) {
    background: var(--color-action-hover);
    color: var(--color-text);
  }
  .sl-qty-btn:disabled {
    color: var(--color-action-disabled);
    cursor: default;
  }
  .sl-qty-value {
    font-weight: 600;
    min-width: 20px;
    text-align: center;
    font-size: 0.9375rem;
  }
  .sl-qty-unit {
    color: var(--color-text-muted);
    font-size: 0.875rem;
    margin-right: 4px;
  }

  .sl-body {
    flex: 1;
    min-width: 0;
    padding: 8px 4px;
    background: transparent;
    border: none;
    color: inherit;
    font: inherit;
    text-align: left;
    cursor: pointer;
    display: flex;
    flex-direction: column;
    gap: 2px;
    -webkit-tap-highlight-color: transparent;
    /* pan-y allows vertical scroll through the row, `manipulation` allows
       the click. Neither can start a drag — only the handle can. */
    touch-action: pan-y;
  }
  .sl-name {
    font-size: 1rem;
    line-height: 1.4;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .sl-item-row.checked .sl-name {
    text-decoration: line-through;
    color: var(--color-text-muted);
  }

  .sl-row-actions {
    position: relative;
    display: flex;
    gap: 2px;
    flex-shrink: 0;
    opacity: 0;
    transition: opacity 0.15s;
  }
  .sl-item-row:hover .sl-row-actions,
  .sl-item-row:focus-within .sl-row-actions {
    opacity: 1;
  }
  @media (pointer: coarse) {
    .sl-row-actions {
      opacity: 1;
    }
  }
  .sl-icon-btn {
    width: 36px;
    height: 36px;
    padding: 0;
    border: none;
    background: transparent;
    color: var(--color-text-muted);
    border-radius: 50%;
    display: grid;
    place-items: center;
    cursor: pointer;
    transition:
      background-color 0.15s,
      opacity 0s 0.15s;
    -webkit-tap-highlight-color: transparent;
    touch-action: manipulation;
  }
  .sl-icon-btn:hover {
    background: var(--color-action-hover);
    color: var(--color-text);
  }
  .sl-icon-btn-danger:hover {
    color: var(--color-error);
  }
  .sl-avatar {
    display: inline-flex;
    flex-shrink: 0;
  }

  /* Phone width: one line can't hold the handle, checkbox, stepper, avatar and
     both actions AND a readable name (at 360px the name was squeezed to 0px).
     Two lines instead: the name and the actions on the first, the stepper under
     the name and the avatar under the actions on the second. The handle and
     checkbox span both lines. */
  @media (max-width: 600px) {
    .sl-item-row {
      display: grid;
      grid-template-columns: auto auto minmax(0, 1fr) auto;
      grid-template-areas:
        'handle check body actions'
        'handle check qty qty';
      column-gap: 8px;
      row-gap: 0;
      padding: 6px 8px;
    }
    .sl-drag-handle {
      grid-area: handle;
      align-self: center;
      margin-right: 0;
    }
    .sl-checkbox {
      grid-area: check;
      align-self: center;
    }
    .sl-body {
      grid-area: body;
      padding: 6px 0;
    }
    .sl-qty {
      grid-area: qty;
      justify-self: start;
      min-width: 0;
      /* The stepper may run under the edit button but stops short of the avatar
         (24px + 8px margin + 8px gap), less the 6px the negative margin pulls back. */
      max-width: calc(100% - 34px);
      gap: 0;
      margin: 0 0 2px -6px;
      padding-right: 0;
      border-right: none;
    }
    .sl-qty-btn {
      flex-shrink: 0;
    }
    .sl-qty-unit {
      margin: 0 2px;
      min-width: 0;
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }
    /* Second line, last column: centred under the delete button. */
    .sl-avatar {
      grid-row: 2;
      grid-column: 4;
      justify-self: end;
      align-self: center;
      margin: 0 8px 2px 0;
    }
    .sl-row-actions {
      grid-area: actions;
      align-self: center;
    }
    .sl-icon-btn {
      width: 40px;
      height: 40px;
    }
  }
</style>
