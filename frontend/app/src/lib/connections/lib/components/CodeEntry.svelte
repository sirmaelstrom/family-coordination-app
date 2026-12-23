<script lang="ts">
  // Enter-a-code section (parity Connections.razor:84-151): input (uppercase/strip/
  // max-6) + Submit → validate; on valid, a pre-connection confirm → Connect/Cancel.
  // On accept failure the store returns here with codeError (review R-B3).
  import { connectionsStore as store } from '../connectionsStore.svelte';

  function onInput(e: Event) {
    store.setCode((e.currentTarget as HTMLInputElement).value);
  }
  function onKeydown(e: KeyboardEvent) {
    if (e.key === 'Enter' && store.canSubmit) void store.validate();
  }
</script>

<section class="page-part">
  <h2 class="part-head">Enter a Code</h2>
  <p class="hint">Got a code from someone? Enter it below.</p>

  {#if !store.showConfirm}
    <div class="entry-line">
      <input
        class="entry"
        type="text"
        autocomplete="off"
        autocapitalize="characters"
        spellcheck="false"
        maxlength="6"
        aria-label="Invite Code"
        placeholder="ABC123"
        value={store.enteredCode}
        oninput={onInput}
        onkeydown={onKeydown}
        disabled={store.validating}
      />
      <button type="button" class="b-plain" onclick={() => store.validate()} disabled={!store.canSubmit}>
        {#if store.validating}<span class="spin"></span>{/if}
        Submit
      </button>
    </div>

    {#if store.codeError}
      <p class="problem" role="alert">{store.codeError}</p>
    {/if}
  {:else}
    <div class="inset-form">
      <p>
        Connecting with <strong>{store.pendingHouseholdName}</strong> lets both families browse each other's recipes.
        They can see your recipes but can't change them. You can disconnect anytime.
      </p>
      <div>
        <button type="button" class="b-plain" onclick={() => store.cancelConfirm()} disabled={store.accepting}>Cancel</button>
        <button type="button" class="b-now" onclick={() => store.accept()} disabled={store.accepting}>
          {#if store.accepting}<span class="spin"></span>{/if}
          Connect
        </button>
      </div>
    </div>
  {/if}
</section>

<style>
  .entry {
    letter-spacing: 0.12em;
  }
  .inset-form p {
    margin: 0;
    line-height: 1.45;
  }
  .inset-form > div {
    display: flex;
    gap: 6px;
  }
</style>
