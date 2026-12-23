<script lang="ts">
  // Connected-families section (parity Connections.razor:153-188): list each
  // connected household with its connected-date + a Stop Sharing button (opens the
  // disconnect-confirm dialog), or an empty hint.
  import { connectionsStore as store } from '../connectionsStore.svelte';
  import { formatConnectedDate } from '../dates';
</script>

<section class="page-part main">
  <h2 class="part-head">Your Connected Families</h2>

  {#if store.connected.length === 0}
    <p class="hint">You haven't connected with any families yet. Create an invite code or enter one to get started.</p>
  {:else}
    <ul class="flat-rows">
      {#each store.connected as family (family.householdId)}
        <li class="flat-row">
          <span class="what"><b>{family.householdName}</b><small>Connected {formatConnectedDate(family.connectedAt)}</small></span>
          <button type="button" class="b-text danger" onclick={() => store.askDisconnect(family)}>Stop Sharing</button>
        </li>
      {/each}
    </ul>
  {/if}
</section>
