<script lang="ts">
  import { ANNOUNCE_SETTLE_MS, nextAnnouncement, waitingRows } from '../waitingCue.svelte.ts';

  let text = $state('');
  let said: ReadonlySet<number> = new Set();

  $effect(() => {
    const rows = new Map(waitingRows);
    const t = setTimeout(() => {
      const next = nextAnnouncement(said, rows);
      said = next.said;
      if (next.text !== null) text = next.text;
    }, ANNOUNCE_SETTLE_MS);
    return () => clearTimeout(t);
  });
</script>

<div class="sl-wait-status" role="status" aria-live="polite">{text}</div>

<style>
  .sl-wait-status {
    position: absolute;
    width: 1px;
    height: 1px;
    margin: -1px;
    padding: 0;
    overflow: hidden;
    clip-path: inset(50%);
    white-space: nowrap;
    border: 0;
  }
</style>
