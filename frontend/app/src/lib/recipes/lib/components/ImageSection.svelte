<script lang="ts">
  // Image form section (mirrors RecipeEdit.razor:133-177): preview + remove,
  // file upload (multipart via the store), and "Choose Existing" (opens the
  // household image picker, hosted by EditApp).
  import Icon from '#lib/shell/Icon.svelte';
  import { recipeEditStore } from '../recipeEditStore.svelte';

  interface Props {
    onChooseExisting: () => void;
  }

  let { onChooseExisting }: Props = $props();

  const store = recipeEditStore;

  let fileInput: HTMLInputElement | null = $state(null);

  async function onFileChange(e: Event): Promise<void> {
    const input = e.currentTarget as HTMLInputElement;
    const file = input.files?.[0];
    if (file) await store.uploadImage(file);
    input.value = ''; // allow re-selecting the same file
  }
</script>

<section>
  <h2 class="part-head">Image</h2>

  {#if store.form.imagePath}
    <div class="shot">
      <img src={store.form.imagePath} alt="Recipe" />
      <button type="button" class="off" aria-label="Remove image" onclick={() => store.removeImage()}>
        <Icon name="close" size={20} />
      </button>
    </div>
  {/if}

  <div class="acts">
    <button type="button" class="b-plain" onclick={() => fileInput?.click()}>
      {store.form.imagePath ? 'Change Image' : 'Upload Image'}
    </button>
    <button type="button" class="b-plain" onclick={onChooseExisting}>
      Choose Existing
    </button>
    <input
      bind:this={fileInput}
      type="file"
      accept="image/*"
      hidden
      onchange={onFileChange}
    />
  </div>
  <p class="hint">Max 10 MB. Supported: JPG, PNG, GIF, WebP</p>
</section>

<style>
  .shot {
    position: relative;
  }
  .shot img {
    display: block;
    width: 100%;
    aspect-ratio: 16 / 9;
    object-fit: cover;
    border-radius: 6px;
  }
  .off {
    position: absolute;
    top: 8px;
    right: 8px;
    display: grid;
    place-items: center;
    width: 44px;
    height: 44px;
    padding: 0;
    border: 0;
    border-radius: 8px;
    background: rgba(8, 16, 12, 0.72);
    color: #f3f7f0;
    cursor: pointer;
  }
  .off:hover {
    background: rgba(8, 16, 12, 0.9);
  }
  .acts {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }
</style>
