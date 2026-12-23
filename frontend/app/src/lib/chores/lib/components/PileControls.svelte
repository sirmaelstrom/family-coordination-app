<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Up-for-grabs pile controls (Phase 15 R4′ — the "capacity-fit" affordances).
  // Rendered ONLY on the up-for-grabs lens (App.svelte gates it) — pull-only:
  // every pixel here exists because the viewer opened that lens (M3).
  //
  // Two controls, both up-for-grabs-only + pull-only:
  //   "Quick first" (WP-01) — a symmetric PRESENTATION sort (effort-ascending). It
  //   reads only the chore's declared weight; identical for every member (M6).
  //   "Fits me" (WP-03) — a SELF-ONLY filter to the tiers that fit the viewer's own
  //   capacity. It renders ONLY for a Reduced/Minimal caller (the store owns the
  //   whitelist gate via `showFitsMe`); a Full/unset viewer never sees it. The
  //   filter's subject is the chore's weight × the viewer's OWN tier — never a
  //   per-person share/history (M1/M6/MN1).
  // ───────────────────────────────────────────────────────────────────────

  interface Props {
    /** Is "Quick first" ordering on? (store.pileQuickFirst) */
    quickFirst: boolean;
    /** Toggle "Quick first" — the store flips its session-only field. */
    onToggleQuickFirst: () => void;
    /** Is "Fits me" filtering on? (store.pileFitsMe) */
    fitsMe: boolean;
    /** Render the "Fits me" switch at all? WHITELIST gate — Reduced/Minimal callers only (store.showFitsMeChip). */
    showFitsMe: boolean;
    /** Toggle "Fits me" — the store flips its session-only field. */
    onToggleFitsMe: () => void;
  }

  let { quickFirst, onToggleQuickFirst, fitsMe, showFitsMe, onToggleFitsMe }: Props = $props();
</script>

<div class="pile" role="group" aria-label="Pile controls">
  <label title="Show quicker chores first">
    Quick first <input type="checkbox" role="switch" checked={quickFirst} onchange={onToggleQuickFirst} />
  </label>
  {#if showFitsMe}
    <!--
      Self-only "Fits me" filter. Shown ONLY for a Reduced/Minimal caller — a
      Full/unset viewer never renders this switch, so the pile stays identical for
      them (the founding-case guarantee). It matches the chore's weight to the
      viewer's OWN capacity setting; never to anyone's share or history.
    -->
    <label title="Show chores that fit your capacity setting">
      Fits me <input type="checkbox" role="switch" checked={fitsMe} onchange={onToggleFitsMe} />
    </label>
  {/if}
</div>

<style>
  .pile {
    display: flex;
    flex-wrap: wrap;
    justify-content: flex-end;
    column-gap: 22px;
  }
  label {
    display: flex;
    align-items: center;
    gap: 10px;
    min-height: 46px;
    font-weight: 550;
    white-space: nowrap;
    cursor: pointer;
  }
  /* Two of them take a line of their own there: App.svelte. */
  @media (max-width: 959.98px) {
    .pile {
      justify-content: flex-start;
    }
  }
</style>
