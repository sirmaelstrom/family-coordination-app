<script lang="ts">
  import { backCloses } from './back-closes.svelte.ts';
  import Toasts from './Toasts.svelte';
  // Canonical confirm dialog — the ONE copy every island route imports.
  //
  // Props are the UNION of all callers:
  //   • shopping-list passes `danger` (boolean) → red confirm button
  //   • admin passes `tone: 'primary' | 'danger'` → green / red confirm button
  //   • settings / recipes / meal-plan pass `cancelLabel` and rely on the confirm colour
  //
  // Colour resolution (so every caller can reproduce its look):
  //   tone === 'primary'          → green (primary)
  //   tone === 'danger' | danger  → red   (error)
  //   otherwise                   → green (primary)  [shopping-list default]
  //
  // NOTE for migration: callers whose OLD dialog defaulted to a red button with
  // no explicit prop (settings/recipes ConfirmDialog defaulted to danger) must
  // pass `tone="danger"` (or `danger`) when they switch to this component, else
  // the confirm button turns green. Their confirms are destructive deletes, so
  // `danger`/`tone="danger"` is the correct, self-documenting call anyway.
  interface Props {
    open: boolean;
    title: string;
    message: string;
    confirmLabel?: string;
    cancelLabel?: string;
    /** shopping-list convention: red confirm button. */
    danger?: boolean;
    /** admin convention: explicit confirm colour (wins over `danger`). */
    tone?: 'danger' | 'primary';
    onCancel: () => void;
    onConfirm: () => void;
  }

  let {
    open,
    title,
    message,
    confirmLabel = 'Confirm',
    cancelLabel = 'Cancel',
    danger = false,
    tone,
    onCancel,
    onConfirm,
  }: Props = $props();

  let dialogEl: HTMLDialogElement | null = $state(null);

  const id = $props.id();
  backCloses(`confirm-${id}`, () => open, () => onCancel()); // a page has several of these

  const isDanger = $derived(tone === 'danger' || (tone === undefined && danger));

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) dialogEl.showModal();
    else if (!open && dialogEl.open) dialogEl.close();
  });
</script>

<dialog bind:this={dialogEl} onclose={onCancel} class="sh-dialog">
  <div>
    <h2>{title}</h2>
    <p>{message}</p>
    <div class="ends">
      <button type="button" class="b-text" onclick={onCancel}>{cancelLabel}</button>
      <button type="button" class={isDanger ? 'b-danger' : 'b-now'} onclick={onConfirm}>{confirmLabel}</button>
    </div>
  </div>
  <Toasts />
</dialog>
