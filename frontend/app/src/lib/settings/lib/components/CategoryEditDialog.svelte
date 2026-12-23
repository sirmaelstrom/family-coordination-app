<script lang="ts">
  // In-island edit dialog — replaces the Blazor CategoryEditDialog MudDialog.
  // Parity: plain freeform name + emoji text fields + a color input (the emoji is
  // freeform text today, e.g. "meat_on_bone"; no emoji picker — that'd be new UX).
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { CategoryDto, CategoryWriteRequest } from '../types';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    category: CategoryDto | null;
    onCancel: () => void;
    onSave: (body: CategoryWriteRequest) => void;
  }

  let { open, category, onCancel, onSave }: Props = $props();

  let dialogEl = $state<HTMLDialogElement | null>(null);
  let name = $state('');
  let iconEmoji = $state('');
  let color = $state('#808080');

  // Seed the form from the category when the dialog opens. Reads open/category
  // (props) and writes the form $state — it does NOT read the form fields, so
  // there's no self-triggering loop.
  $effect(() => {
    if (open && category) {
      name = category.name;
      iconEmoji = category.iconEmoji ?? '';
      color = category.color || '#808080';
    }
  });

  backCloses('edit-category', () => open, () => onCancel());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) dialogEl.showModal();
    else if (!open && dialogEl.open) dialogEl.close();
  });

  function save() {
    if (!name.trim()) return;
    onSave({ name: name.trim(), iconEmoji: iconEmoji.trim() || null, color });
  }
</script>

<dialog bind:this={dialogEl} onclose={onCancel} class="sh-dialog">
  {#if open}
    <form
      onsubmit={(e) => {
        e.preventDefault();
        save();
      }}
    >
      <h2>Edit Category</h2>
      <label class="field">
        <span>Name</span>
        <input type="text" bind:value={name} />
      </label>
      <label class="field">
        <span>Emoji</span>
        <input type="text" bind:value={iconEmoji} placeholder="e.g., 🥩" />
      </label>
      <label class="field">
        <span>Color</span>
        <input class="color-well" type="color" bind:value={color} />
      </label>
      <div class="ends">
        <button type="button" class="b-plain" onclick={onCancel}>Cancel</button>
        <button type="submit" class="b-now" disabled={!name.trim()}>Save</button>
      </div>
    </form>
  {/if}
  <Toasts />
</dialog>
