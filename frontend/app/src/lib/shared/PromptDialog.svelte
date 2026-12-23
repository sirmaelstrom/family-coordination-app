<script lang="ts">
  import { backCloses } from './back-closes.svelte.ts';
  import Toasts from './Toasts.svelte';
  // Canonical single-field prompt dialog — the ONE copy island routes import.
  // Props ported from the sole caller (shopping-list: rename / create list).
  interface Props {
    open: boolean;
    title: string;
    label: string;
    initial?: string;
    confirmLabel?: string;
    submitting?: boolean;
    /**
     * Allow submitting an empty value. Off by default — every other caller uses this dialog to NAME
     * something. Opt in when empty is a meaningful answer rather than an abandoned one (clearing a
     * servings override back to "as the recipe is written").
     */
    allowEmpty?: boolean;
    onClose: () => void;
    onSubmit: (value: string) => Promise<void> | void;
  }

  let {
    open,
    title,
    label,
    initial = '',
    confirmLabel = 'Save',
    submitting = false,
    allowEmpty = false,
    onClose,
    onSubmit,
  }: Props = $props();

  let value = $state('');
  let dialogEl: HTMLDialogElement | null = $state(null);
  let inputEl: HTMLInputElement | null = $state(null);

  const id = $props.id();
  backCloses(`prompt-${id}`, () => open, () => onClose()); // a page has several of these

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      value = initial;
      dialogEl.showModal();
      queueMicrotask(() => inputEl?.select());
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  async function handleSubmit(e: SubmitEvent) {
    e.preventDefault();
    const v = value.trim();
    if (submitting) return;
    // Empty is an abandoned answer for every caller that names something, and a MEANINGFUL one for a
    // caller clearing a value. Only the latter opts in.
    if (!v && !allowEmpty) return;
    await onSubmit(v);
  }
</script>

<dialog bind:this={dialogEl} onclose={onClose} class="sh-dialog">
  <form method="dialog" onsubmit={handleSubmit}>
    <h2>{title}</h2>
    <label class="field">
      <span>{label}</span>
      <input bind:this={inputEl} type="text" bind:value required={!allowEmpty} autocomplete="off" />
    </label>
    <div class="ends">
      <button type="button" class="b-text" onclick={onClose} disabled={submitting}>Cancel</button>
      <button type="submit" class="b-now" disabled={submitting || (!allowEmpty && !value.trim())}>
        {submitting ? 'Saving…' : confirmLabel}
      </button>
    </div>
  </form>
  <Toasts />
</dialog>
