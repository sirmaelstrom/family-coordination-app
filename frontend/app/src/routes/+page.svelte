<script lang="ts">
  // The front door is tonight's dinner. A client-side goto in onMount, NOT a +page.ts SSR `redirect`, because the
  // app runs ssr=false (+layout.ts); `replace` keeps this index out of the history stack.
  import { onMount } from 'svelte';
  import { resolve } from '$app/paths';
  import { goto } from '$app/navigation';

  onMount(() => {
    void goto(resolve('/meal-plan'), { replace: true });
  });
</script>

<div class="index-loading">
  <p>Loading…</p>
</div>

<style>
  .index-loading {
    padding: 48px 16px;
    text-align: center;
    color: var(--color-text-muted, #666);
  }
</style>
