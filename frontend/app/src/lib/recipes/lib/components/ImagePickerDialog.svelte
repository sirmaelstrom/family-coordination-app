<script lang="ts">
  // Household image picker (mirrors ImagePickerDialog.razor): a grid of the
  // household's uploaded images (GET /images), click to select, confirm to apply.
  import Icon from '#lib/shell/Icon.svelte';
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import { smallPhoto } from '#lib/shared/smallPhoto.ts';
  import { listImages, ApiError } from '../api';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    currentImage: string | null;
    onClose: () => void;
    onSelect: (path: string) => void;
  }

  let { open, currentImage, onClose, onSelect }: Props = $props();

  let dialogEl: HTMLDialogElement | null = $state(null);
  let images = $state<string[]>([]);
  let loading = $state(false);
  let error = $state<string | null>(null);
  let selected = $state<string | null>(null);
  // Re-fetch once per open (the grid can change between opens).
  let loadedWhileOpen = false;

  backCloses('image-picker', () => open, () => onClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      dialogEl.showModal();
      if (!loadedWhileOpen) {
        loadedWhileOpen = true;
        selected = currentImage;
        void load();
      }
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
    if (!open) loadedWhileOpen = false;
  });

  async function load(): Promise<void> {
    loading = true;
    error = null;
    try {
      images = await listImages();
    } catch (e) {
      if (e instanceof ApiError) {
        console.warn(`Failed to load household images (HTTP ${e.status}):`, e.message);
      }
      error = "Couldn't load images right now.";
    } finally {
      loading = false;
    }
  }

  function toggle(image: string): void {
    selected = selected === image ? null : image;
  }

  function confirm(): void {
    if (selected) {
      onSelect(selected);
      onClose();
    }
  }
</script>

<dialog bind:this={dialogEl} onclose={onClose} class="form-sheet wide">
  {#if open}
    <div>
      <header><h2>Select Image</h2></header>

      <div class="body">
        {#if loading}
          <p class="waiting">Loading images…</p>
        {:else if error}
          <p class="problem" role="alert">{error}</p>
        {:else if images.length === 0}
          <p class="hint">No images found. Upload an image first using the file picker.</p>
        {:else}
          <p class="hint">Previously uploaded household photos.</p>
          <div class="photos">
            {#each images as image (image)}
              <button
                type="button"
                onclick={() => toggle(image)}
                aria-pressed={selected === image}
              >
                <img src={smallPhoto(image)} alt="Recipe option" loading="lazy" decoding="async" />
                {#if selected === image}
                  <span aria-hidden="true"><Icon name="check" size={26} weight={2.6} /></span>
                {/if}
              </button>
            {/each}
          </div>
        {/if}
      </div>

      <footer>
        <button type="button" class="b-plain" onclick={onClose}>Cancel</button>
        <button type="button" class="b-now" onclick={confirm} disabled={!selected}>Select Image</button>
      </footer>
    </div>
  {/if}
  <Toasts />
</dialog>

<style>
  .photos {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(104px, 1fr));
    gap: 3px;
  }
  .photos button {
    position: relative;
    aspect-ratio: 1;
    padding: 0;
    border: 0;
    background: var(--recess);
    cursor: pointer;
  }
  img {
    display: block;
    width: 100%;
    height: 100%;
    object-fit: cover;
    filter: var(--choice);
  }
  button[aria-pressed='true'] img {
    filter: var(--lit);
  }
  button[aria-pressed='true'] {
    outline: 3px solid var(--brass);
    outline-offset: -3px;
    z-index: 1;
  }
  .photos button:focus-visible {
    outline: 3px solid var(--focus);
    outline-offset: 2px;
    z-index: 2;
  }
  button[aria-pressed='true'] img {
    border: 3px solid var(--brass);
  }
  .photos span {
    position: absolute;
    right: 3px;
    bottom: 3px;
    display: grid;
    place-items: center;
    width: 36px;
    height: 36px;
    background: var(--brass);
    color: var(--on-brass);
  }
</style>
