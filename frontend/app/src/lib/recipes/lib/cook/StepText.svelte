<script lang="ts">
  import { byLink, type Run } from './steps.ts';

  // A step's sentence with each amount written where it is needed. No whitespace between the runs: it would show.

  let { runs }: { runs: Run[] } = $props();
</script>

{#snippet words(some: Run[])}{#each some as run, i (i)}{#if run.kind === 'text'}{run.text}{:else if run.kind === 'ingredient'}<b>{run.text}</b>{:else}{run.kind === 'amount' ? ' ' : ''}<span>{run.text}</span>{/if}{/each}{/snippet}

{#each byLink(runs) as part, i (i)}{#if part.href}<a href={part.href} target="_blank" rel="noopener noreferrer">{@render words(part.runs)}</a>{:else}{@render words(part.runs)}{/if}{/each}

<style>
  a {
    color: inherit;
    text-decoration: underline 1px;
    text-underline-offset: 0.18em;
    overflow-wrap: anywhere;
  }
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
