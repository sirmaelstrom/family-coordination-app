<script lang="ts">
  // Disconnect-confirm dialog (parity Connections.razor:192-220): the household name
  // + 3 consequence bullets + a Stop Sharing (danger) action with a busy spinner.
  // Driven by store.disconnectTarget (a native <dialog> showModal/close).
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import Icon from '#lib/shell/Icon.svelte';
  import { connectionsStore as store } from '../connectionsStore.svelte';
  import Toasts from '#lib/shared/Toasts.svelte';

  let dialogEl: HTMLDialogElement | null = $state(null);
  const open = $derived(store.disconnectTarget !== null);

  backCloses('disconnect', () => open, () => store.cancelDisconnect());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      dialogEl.showModal();
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });
</script>

<dialog bind:this={dialogEl} onclose={() => store.cancelDisconnect()} class="sh-dialog">
  {#if store.disconnectTarget}
    <div>
      <h2>Stop sharing with {store.disconnectTarget.householdName}?</h2>
      <ul>
        <li><Icon name="close" size={18} /> You'll no longer be able to browse their recipes</li>
        <li><Icon name="close" size={18} /> They'll no longer be able to browse yours</li>
        <li><Icon name="check" size={18} /> Recipes you've already copied will stay in your collection</li>
      </ul>
      <div class="ends">
        <button type="button" class="b-plain" onclick={() => store.cancelDisconnect()} disabled={store.disconnecting}>Cancel</button>
        <button type="button" class="b-danger" onclick={() => store.confirmDisconnect()} disabled={store.disconnecting}>
          {#if store.disconnecting}<span class="spin"></span>{/if}
          Stop Sharing
        </button>
      </div>
    </div>
  {/if}
  <Toasts />
</dialog>

<style>
  ul {
    display: grid;
    gap: 9px;
    margin: 0;
    padding: 0;
    list-style: none;
    color: var(--text-soft);
    line-height: 1.35;
  }
  li {
    display: grid;
    grid-template-columns: 18px minmax(0, 1fr);
    gap: 10px;
  }
</style>
