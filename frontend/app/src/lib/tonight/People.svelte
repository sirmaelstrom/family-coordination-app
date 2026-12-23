<script lang="ts">
  import { glide } from './motion.ts';

  // How many people. A strip of numbers with the current one in the middle: the number you want is usually on
  // screen, so one tap picks it. The minus and plus at the ends do what they always did.

  interface Props {
    value: number;
    max?: number;
    /** Sits on ink. */
    now?: boolean;
    onPick: (n: number) => void;
  }

  let { value, max = 60, now = false, onPick }: Props = $props();

  let strip = $state<HTMLElement | null>(null);
  const numbers = $derived(Array.from({ length: Math.max(max, value + 6) }, (_, i) => i + 1));

  // In a sheet it is mounted before the sheet has a size, so it waits for one.
  let width = $state(0);
  /** An odd count of whole numbers, so the chosen one stands in the middle and none is cut at the ends. */
  const each = $derived(width ? width / Math.max(3, Math.floor((width / 44 - 1) / 2) * 2 + 1) : 44);
  let placed = false;
  $effect(() => {
    if (!strip || !width) return;
    strip.scrollTo({ left: (value - 0.5) * each - width / 2, behavior: placed ? glide() : 'instant' });
    placed = true;
  });

  function onKey(e: KeyboardEvent): void {
    const step = { ArrowRight: 1, ArrowUp: 1, ArrowLeft: -1, ArrowDown: -1 }[e.key];
    if (!step) return;
    e.preventDefault();
    const next = Math.max(1, value + step);
    onPick(next);
    queueMicrotask(() => (strip?.children[next - 1] as HTMLElement | undefined)?.focus({ preventScroll: true }));
  }
</script>

<div class="people" class:now style:--each="{each}px">
  <button type="button" class="step" aria-label="Fewer servings" disabled={value <= 1} onclick={() => onPick(value - 1)}>
    <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12" /></svg>
  </button>
  <div class="strip" role="radiogroup" aria-label="Cooking for {value}" tabindex="-1" bind:this={strip} bind:clientWidth={width} onkeydown={onKey}>
    {#each numbers as n (n)}
      <button
        type="button"
        role="radio"
        aria-checked={n === value}
        tabindex={n === value ? 0 : -1}
        class:on={n === value}
        onclick={() => onPick(n)}>{n}</button
      >
    {/each}
  </div>
  <button type="button" class="step" aria-label="More servings" onclick={() => onPick(value + 1)}>
    <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12M10 4v12" /></svg>
  </button>
</div>

<style>
  .people {
    --edge: var(--recess);
    display: flex;
    align-items: center;
    border-radius: 10px;
    background: var(--edge);
    color: var(--text);
  }
  .people.now {
    --edge: var(--now-raised);
    color: var(--on-now);
  }
  .step {
    flex: none;
    width: 48px;
    height: 52px;
    border: 0;
    border-radius: 10px;
    background: none;
    color: inherit;
    cursor: pointer;
    touch-action: manipulation;
  }
  .step:disabled {
    opacity: 0.35;
  }
  svg {
    width: 20px;
    height: 20px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.2;
    stroke-linecap: round;
    vertical-align: middle;
  }
  .strip {
    position: relative;
    flex: 1;
    min-width: 0;
    display: flex;
    overflow-x: auto;
    overscroll-behavior-x: contain;
    scrollbar-width: none;
    outline: none;
  }
  .strip button {
    flex: none;
    width: var(--each);
    height: 52px;
    padding: 0;
    border: 0;
    border-radius: 8px;
    background: none;
    color: inherit;
    font: 500 1.125rem/1 var(--ui);
    font-variant-numeric: tabular-nums;
    cursor: pointer;
    opacity: 0.8;
    touch-action: manipulation;
  }
  .strip button.on {
    background: var(--now);
    color: var(--on-now);
    font-size: 1.375rem;
    font-weight: 700;
    opacity: 1;
  }
  .now .strip button.on {
    background: var(--pick);
    color: var(--on-pick);
  }
</style>
