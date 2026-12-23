<script lang="ts">
  import type { Run } from './steps.ts';

  // A step's sentence with each amount written where it is needed. No whitespace between the runs: it would show.

  let { runs }: { runs: Run[] } = $props();
</script>

{#each runs as run, i (i)}{#if run.kind === 'text'}{run.text}{:else if run.kind === 'ingredient'}<b>{run.text}</b>{:else}{run.kind === 'amount' ? ' ' : ''}<span>{run.text}</span>{/if}{/each}

<style>
  b {
    font-weight: 650;
  }
  span {
    font-family: var(--ui);
    font-size: 0.86em;
    font-weight: 650;
    letter-spacing: 0;
    color: var(--amount);
    white-space: nowrap;
  }
</style>
