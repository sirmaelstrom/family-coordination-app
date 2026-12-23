<script lang="ts">
  // Root of the connections island (#connections-root). Reads the ShellContext from
  // the root data-attrs (passed by main.ts), loads the active invite + connected
  // list ONCE, then drives the invite state machine via the shared store. No writes
  // happen on load; no liveness/poll (parity — Connections.razor doesn't poll).
  import PageHead from '#lib/shell/PageHead.svelte';
  import { untrack } from 'svelte';
  import type { ShellContext } from './lib/types';
  import { connectionsStore as store } from './lib/connectionsStore.svelte';
  import InviteShare from './lib/components/InviteShare.svelte';
  import CodeEntry from './lib/components/CodeEntry.svelte';
  import ConnectedList from './lib/components/ConnectedList.svelte';
  import DisconnectDialog from './lib/components/DisconnectDialog.svelte';

  let { ctx }: { ctx: ShellContext } = $props();

  async function load(): Promise<void> {
    await store.load();
  }

  // ⚠ Loop safety (memory svelte5-setup-effect-async-loader-loop): the one-time
  // setup effect calls load(), whose sync prefix reads THEN writes store state.
  // Wrapping the whole body in untrack() gives the effect zero reactive deps so it
  // runs exactly once. There is no liveness here (parity — the page doesn't poll).
  $effect(() => {
    untrack(() => {
      void ctx; // shell context available; the store calls /api directly (household resolved server-side)
      void load();
    });
  });
</script>

<PageHead title="Family Connections" />

{#if !store.loaded && store.loading}
  <p class="waiting">Loading…</p>
{:else if !store.loaded && store.error}
  <div class="problem" role="alert">
    {store.error}
    <button type="button" class="b-text" onclick={() => void load()}>Retry</button>
  </div>
{:else}
  <div class="page-two">
    <InviteShare />
    <ConnectedList />
    <CodeEntry />
  </div>
{/if}

<DisconnectDialog />
