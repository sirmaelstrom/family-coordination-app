<script lang="ts">
  import type { Snippet } from 'svelte';
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import Toasts from '#lib/shared/Toasts.svelte';

  // The one panel that slides over a screen: from the bottom on a phone, in the middle on a desktop. Back, Escape,
  // the button and a tap outside all close it.

  interface Props {
    open: boolean;
    /** Names this sheet's history step (see back-closes). */
    name: string;
    title: string;
    doneLabel?: string;
    /** Fill the screen on a phone, and most of it on a desktop. */
    full?: boolean;
    onClose: () => void;
    children: Snippet;
    footer?: Snippet;
  }

  let { open, name, title, doneLabel = 'Done', full = false, onClose, children, footer }: Props = $props();

  let dialogEl = $state<HTMLDialogElement | null>(null);

  // svelte-ignore state_referenced_locally
  backCloses(name, () => open, () => onClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) dialogEl.showModal();
    else if (!open && dialogEl.open) dialogEl.close();
  });

  function onBackdrop(e: MouseEvent): void {
    if (e.target === dialogEl) onClose();
  }
</script>

<!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_noninteractive_element_interactions -->
<dialog bind:this={dialogEl} class:full aria-label={title} onclose={() => open && onClose()} onclick={onBackdrop}>
  {#if open}
    <div class="panel">
      <header>
        <h2>{title}</h2>
        <button type="button" class="b-text" onclick={onClose}>{doneLabel}</button>
      </header>
      <div class="body">{@render children()}</div>
      {#if footer}<div class="foot">{@render footer()}</div>{/if}
    </div>
    <Toasts />
  {/if}
</dialog>

<style>
  dialog {
    width: 100%;
    max-width: 100%;
    max-height: 88dvh;
    margin: auto 0 0;
    padding: 0;
    border: 0;
    border-radius: 14px 14px 0 0;
    background: var(--sheet);
    color: var(--text);
    box-shadow: var(--shade);
    overflow: hidden;
    transition: transform var(--glide);
  }
  dialog.full {
    height: var(--screen, 100dvh);
    max-height: var(--screen, 100dvh);
    margin: 0;
    border-radius: 0;
  }
  @starting-style {
    dialog[open] {
      transform: translateY(40px);
    }
  }
  dialog::backdrop {
    background: var(--scrim);
  }
  .panel {
    display: flex;
    flex-direction: column;
    max-height: inherit;
    height: 100%;
  }
  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    padding: 12px 10px 4px 20px;
  }
  h2 {
    margin: 0;
    min-width: 0;
    font: 650 1.5rem/1.15 var(--dish);
    letter-spacing: -0.01em;
    overflow-wrap: anywhere;
  }
  .body {
    flex: 1;
    min-height: 0;
    overflow-y: auto;
    overscroll-behavior: contain;
    padding: 4px 20px calc(20px + env(safe-area-inset-bottom, 0px));
  }
  .full .body {
    padding: 0;
  }
  .full header {
    padding-left: 16px;
  }
  .foot {
    padding: 10px 16px calc(12px + env(safe-area-inset-bottom, 0px));
  }
  @media (min-width: 960px) {
    dialog {
      width: 520px;
      margin: auto;
      border-radius: 14px;
    }
    dialog.full {
      width: min(1240px, calc(100vw - 80px));
      height: min(820px, calc(100dvh - 64px));
      margin: auto;
      border-radius: 14px;
    }
    header,
    .full header {
      padding: 16px 14px 6px 24px;
    }
    .body {
      padding: 4px 24px 24px;
    }
    .full .foot {
      position: absolute;
      top: 62px;
      right: 24px;
      display: flex;
      flex-direction: column-reverse;
      width: calc(100% - 660px);
      padding: 0;
    }
  }
</style>
