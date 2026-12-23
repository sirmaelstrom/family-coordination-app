<script lang="ts">
  // The one message line, mounted in the shell and again inside every sheet (a modal covers the page's own). It says
  // the latest thing only, and any failure not yet read: a stack of old news hides what the person is working on.
  import { dismissToast, isNews, sheetOpened, toastsIn, triggerToastAction } from './toast-store.svelte';

  let region = $state<HTMLElement | null>(null);
  const sheet = Symbol();
  const dialog = $derived(region?.closest('dialog') ?? null);
  const shown = $derived(region ? toastsIn(dialog && sheet) : []);

  $effect(() => {
    if (!dialog) return;
    let closed: (() => void) | null = null;
    const follow = (): void => {
      if (dialog.open) closed ??= sheetOpened(sheet);
      else {
        closed?.();
        closed = null;
      }
    };
    follow();
    const watch = new MutationObserver(follow);
    watch.observe(dialog, { attributeFilter: ['open'] });
    return () => {
      watch.disconnect();
      closed?.();
    };
  });
</script>

<!-- A message that was read out in a sheet is not read again when the sheet closes and the page shows it. -->
<section bind:this={region} class="region" role="status" aria-live={shown.length && !shown.some(isNews) ? 'off' : 'polite'}>
  {#each shown as t (t.id)}
    <div class="toast" class:error={t.kind === 'error'}>
      <span>{t.message}</span>
      {#if t.action}
        <button type="button" class="act" onclick={() => triggerToastAction(t.id)}>{t.action.label}</button>
      {/if}
      <button type="button" class="close" aria-label="Dismiss" onclick={() => dismissToast(t.id)}>
        <svg viewBox="0 0 20 20" aria-hidden="true"><path d="m5 5 10 10M15 5 5 15" /></svg>
      </button>
    </div>
  {/each}
</section>

<style>
  .region {
    position: fixed;
    left: 50%;
    bottom: calc(20px + var(--lift, 0px) + env(safe-area-inset-bottom, 0px));
    transform: translateX(-50%);
    z-index: 1100;
    display: grid;
    gap: 6px;
    width: max-content;
    max-width: min(560px, calc(100vw - 20px));
    pointer-events: none;
  }
  .toast {
    display: flex;
    align-items: center;
    min-height: 52px;
    padding: 0 4px 0 18px;
    border-radius: 8px;
    background: var(--now-raised);
    color: var(--on-now);
    box-shadow: var(--shade);
    font: 500 1rem/1.3 var(--ui);
    pointer-events: auto;
    animation: in var(--glide);
  }
  .error {
    background: #7d2917;
    color: #fff;
  }
  span {
    flex: 1;
    min-width: 0;
    padding: 9px 8px 9px 0;
  }
  button {
    display: grid;
    place-items: center;
    align-self: stretch;
    min-width: 44px;
    border: 0;
    background: none;
    color: inherit;
    font: inherit;
    cursor: pointer;
  }
  .act {
    padding: 0 10px;
    font-weight: 700;
    text-decoration: underline;
    text-underline-offset: 3px;
  }
  svg {
    width: 16px;
    height: 16px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.2;
    stroke-linecap: round;
  }
  @keyframes in {
    from {
      transform: translateY(14px);
      opacity: 0;
    }
  }
  @media (max-width: 959.98px) {
    .region {
      bottom: calc(10px + var(--dock) + var(--lift, 0px) + env(safe-area-inset-bottom, 0px));
      width: calc(100vw - 20px);
    }
    /* Over a sheet that starts part way down, the message goes above it, clear of what is being typed. */
    :global(dialog:not(.full)) .region {
      inset: calc(10px + env(safe-area-inset-top, 0px)) auto auto 50%;
    }
  }
</style>
