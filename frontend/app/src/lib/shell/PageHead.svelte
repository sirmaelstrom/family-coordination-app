<script lang="ts">
  // The title row every page starts with.
  import type { Snippet } from 'svelte';

  interface Props {
    title: string;
    /** A few words about the page's state, beside the title or under it on a phone. */
    note?: string;
    /** Sits right after the title, e.g. previous and next. */
    beside?: Snippet;
    /** Right-hand side, e.g. the page's main action. */
    actions?: Snippet;
  }

  let { title, note = '', beside, actions }: Props = $props();
</script>

<svelte:head><title>{title}</title></svelte:head>

<header class="ph">
  <div class="ph-words">
    <h1>{title}</h1>
    {#if note}<p>{note}</p>{/if}
  </div>
  {@render beside?.()}
  <div class="ph-end">
    {@render actions?.()}
  </div>
</header>

<style>
  .ph {
    display: flex;
    align-items: center;
    gap: 12px;
    min-height: 60px;
  }
  .ph-words {
    display: flex;
    align-items: baseline;
    gap: 14px;
    min-width: 0;
  }
  h1 {
    margin: 0;
    font: 650 1.875rem/1.1 var(--dish);
    letter-spacing: -0.02em;
    overflow-wrap: anywhere;
  }
  p {
    margin: 0;
    color: var(--text-soft);
    font: 500 1.0625rem/1.2 var(--ui);
    white-space: nowrap;
  }
  .ph-end {
    display: flex;
    align-items: center;
    gap: 8px;
    margin-left: auto;
  }
  /* Words with no button around them end where the page does. */
  .ph-end > :global(.b-text:last-child) {
    margin-right: -10px;
  }
  @media (max-width: 959.98px) {
    .ph {
      gap: 6px;
      min-height: 52px;
    }
    h1 {
      display: -webkit-box;
      overflow: hidden;
      -webkit-box-orient: vertical;
      -webkit-line-clamp: 2;
      line-clamp: 2;
      padding-bottom: 0.15em;
      font-size: 1.375rem;
      letter-spacing: -0.01em;
    }
    p {
      font-size: 0.9375rem;
    }
  }
</style>
