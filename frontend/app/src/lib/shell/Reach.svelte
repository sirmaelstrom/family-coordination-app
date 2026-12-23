<script lang="ts">
  // What a hand does most on this page, kept above the phone's bar where the thumb is. Moves up with the keyboard.
  import type { Snippet } from 'svelte';
  let { children }: { children: Snippet } = $props();
</script>

<div class="reach">{@render children()}</div>

<style>
  .reach {
    position: fixed;
    inset: auto 0 var(--dock-now, 0px);
    z-index: 80;
    padding: 8px 16px 10px;
    background: var(--ground);
  }
  :global(html[data-typing]) .reach {
    bottom: calc(100dvh - var(--screen, 100dvh));
  }
</style>
