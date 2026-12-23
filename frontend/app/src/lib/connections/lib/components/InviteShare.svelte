<script lang="ts">
  // Share section (parity Connections.razor:32-82): generate a code, show it with
  // expiry + copy + cancel, or the "Create Invite Code" button when there's none.
  import { connectionsStore as store } from '../connectionsStore.svelte';
  import { formatExpiry } from '../dates';
</script>

<section class="page-part">
  <h2 class="part-head">Share Your Recipes</h2>
  <p class="hint">
    Share this code with your family or friends — they'll enter it in their app to start sharing recipes together.
  </p>

  {#if store.generating}
    <span class="spin" role="img" aria-label="Creating invite"></span>
  {:else if store.activeInvite}
    <div class="inset-form">
      <b>{store.activeInvite.code}</b>
      <p class="hint">Expires {formatExpiry(store.activeInvite.expiresAt)}</p>
      <div>
        <button type="button" class="b-now" onclick={() => store.copyCode()}>Copy Code</button>
        <button type="button" class="b-text danger" onclick={() => store.cancelActiveInvite()}>Cancel Invite</button>
      </div>
    </div>
  {:else}
    <button type="button" class="b-now" onclick={() => store.generate()}>Create Invite Code</button>
  {/if}
</section>

<style>
  .b-now {
    justify-self: start;
  }
  b {
    font: 650 2.25rem/1.1 var(--ui);
    letter-spacing: 0.22em;
  }
  div > div {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }
</style>
