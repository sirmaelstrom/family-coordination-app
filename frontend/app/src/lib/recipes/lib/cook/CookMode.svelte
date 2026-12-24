<script lang="ts">
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import { Deck, edgeTapped } from '#lib/tonight/motion.ts';
  import { fitText } from '#lib/tonight/type.ts';
  import type { RecipeIngredientFullDto } from '../types';
  import Ingredients from './Ingredients.svelte';
  import type { CookSession } from './session.svelte.ts';
  import type { Run } from './steps.ts';
  import StepText from './StepText.svelte';

  // Cooking: one step at a time, big enough to read from the other side of the counter, with everything the step
  // needs written into it. The last and next steps show at the edges. The screen stays on.

  interface Props {
    open: boolean;
    name: string;
    steps: Run[][];
    ingredients: RecipeIngredientFullDto[];
    factor: number;
    session: CookSession;
    onExit: () => void;
  }

  let { open, name, steps, ingredients, factor, session, onExit }: Props = $props();

  let dialogEl = $state<HTMLDialogElement | null>(null);
  let listing = $state(false);
  let width = $state(0);
  let height = $state(0);

  backCloses('cook', () => open, () => onExit());

  const step = $derived(Math.min(session.step, steps.length - 1));
  const last = $derived(step === steps.length - 1);

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      dialogEl.showModal();
      listing = false;
    } else if (!open && dialogEl.open) dialogEl.close();
  });

  const deck = new Deck((i) => session.goTo(i));
  $effect(() => {
    if (open && width) deck.show(step);
  });

  $effect(() => {
    if (!open) return;
    let lock: WakeLockSentinel | undefined;
    const hold = (): void => {
      if (document.visibilityState === 'visible') {
        navigator.wakeLock?.request('screen').then(
          (l) => (lock = l),
          () => {}, // refused on low battery: the phone dims as it always does
        );
      }
    };
    hold();
    document.addEventListener('visibilitychange', hold);
    return () => {
      document.removeEventListener('visibilitychange', hold);
      void lock?.release();
    };
  });

  function next(): void {
    if (last) {
      session.finish();
      onExit();
    } else session.goTo(step + 1);
  }

  function tapEdge(e: MouseEvent): void {
    const to = step + edgeTapped(e);
    if (to !== step && to >= 0 && to < steps.length) session.goTo(to);
  }

  function onKey(e: KeyboardEvent): void {
    if (e.key === 'ArrowRight' && !last) session.goTo(step + 1);
    else if (e.key === 'ArrowLeft' && step > 0) session.goTo(step - 1);
    else return;
    e.preventDefault();
  }

  const wide = $derived(width > 700);

  /** Each step is set as large as its card allows: a short one is read from across the kitchen. */
  function sizeOf(runs: Run[]): number {
    const pad = wide ? 0.78 : 0.86;
    // An amount is never split over two lines, so it counts as one word.
    const tokens = runs.flatMap((r) => (r.kind === 'text' ? r.text.trim().split(/\s+/) : [r.text]));
    const card = wide ? width - 96 - 112 : width - 108;
    return fitText(tokens, card, height * pad - 40, 20, wide ? 60 : 42);
  }
</script>

<!-- svelte-ignore a11y_no_noninteractive_element_interactions -->
<dialog bind:this={dialogEl} aria-label={name} onclose={() => open && onExit()} onkeydown={onKey}>
  {#if open}
    <div class="cook">
      <header>
        <button type="button" class="b-text" onclick={onExit}>Exit</button>
        <p aria-live="polite">Step {step + 1} of {steps.length}</p>
        <button type="button" class="b-text list" aria-expanded={listing} onclick={() => (listing = !listing)}>
          {listing ? 'Done' : 'Ingredients'}
        </button>
      </header>
      <div class="progress" aria-hidden="true">
        {#each steps as _, i (i)}<i class:done={i <= step}></i>{/each}
      </div>

      <div class="middle">
        <aside class:listing>
          <h2>{name}</h2>
          <Ingredients {ingredients} {factor} {session} />
        </aside>
        <!-- Back and Next step do the same from a keyboard. -->
        <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_noninteractive_tabindex, a11y_no_noninteractive_element_interactions -->
        <div
          class="deck"
          role="group"
          aria-label="Instructions"
          tabindex="0"
          bind:clientWidth={width}
          bind:clientHeight={height}
          {@attach deck.attach}
          onclick={tapEdge}
        >
          {#each steps as runs, i (i)}
            <section class="step" class:on={i === step} style:font-size="{sizeOf(runs)}px" class:on-now={i === step} inert={i !== step}>
              <p><StepText {runs} /></p>
            </section>
          {/each}
        </div>
      </div>

      <footer>
        <button type="button" class="b-plain" disabled={step === 0} onclick={() => session.goTo(step - 1)}>Back</button>
        <button type="button" class="b-now" onclick={next}>{last ? 'Finish' : 'Next step'}</button>
      </footer>
    </div>
  {/if}
</dialog>

<style>
  dialog {
    width: 100%;
    max-width: 100%;
    height: 100dvh;
    max-height: 100dvh;
    margin: 0;
    padding: 0;
    border: 0;
    background: var(--ground);
    color: var(--text);
    transition: transform var(--glide);
  }
  @starting-style {
    dialog[open] {
      transform: translateY(48px);
    }
  }
  .cook {
    display: flex;
    flex-direction: column;
    height: 100%;
  }
  header {
    display: grid;
    grid-template-columns: 1fr auto 1fr;
    align-items: center;
    padding: 4px 6px 2px;
  }
  header p {
    margin: 0;
    font: 600 1rem/1.2 var(--ui);
  }
  header .b-text:first-child {
    justify-self: start;
  }
  header .list {
    justify-self: end;
  }
  .progress {
    display: flex;
    gap: 4px;
    padding: 0 16px 12px;
  }
  .progress i {
    flex: 1;
    height: 5px;
    background: var(--line);
    transition: background-color var(--quick);
  }
  .progress .done {
    background: var(--text);
  }
  .middle {
    position: relative;
    flex: 1;
    min-height: 0;
  }
  .deck {
    position: relative;
    display: flex;
    gap: 8px;
    height: 100%;
    padding: 0 30px;
    overflow-x: auto;
    overflow-y: hidden;
    overscroll-behavior-x: contain;
    scroll-snap-type: x mandatory;
    scrollbar-width: none;
  }
  .deck:focus-visible {
    outline-offset: -3px;
  }
  .step {
    flex: none;
    display: flex;
    width: 100%;
    padding: 26px 24px;
    --amount: currentColor;
    background: var(--paper);
    color: var(--text-soft);
    scroll-snap-align: center;
    scroll-snap-stop: always;
    overflow-y: auto;
    transition:
      background-color var(--glide),
      color var(--glide);
  }
  .step.on {
    --amount: #c9d6a4;
    background: var(--now);
    color: var(--on-now);
  }
  .step p {
    margin: auto 0;
    font: 500 1em/1.3 var(--dish);
    letter-spacing: -0.008em;
    text-wrap: pretty;
    overflow-wrap: anywhere;
  }
  aside {
    position: absolute;
    inset: 0;
    z-index: 2;
    visibility: hidden;
    transform: translateY(20px);
    opacity: 0;
    padding: 0 20px 20px;
    overflow-y: auto;
    background: var(--ground);
    transition:
      transform var(--glide),
      opacity var(--quick);
  }
  aside.listing {
    visibility: visible;
    transform: none;
    opacity: 1;
  }
  h2 {
    margin: 6px 0 8px;
    font: 650 1.5rem/1.15 var(--dish);
    letter-spacing: -0.01em;
  }
  footer {
    display: grid;
    grid-template-columns: 1fr 2fr;
    gap: 8px;
    padding: 12px 16px calc(14px + env(safe-area-inset-bottom, 0px));
  }
  footer button {
    min-height: 68px;
    font-size: 1.1875rem;
  }

  @media (min-width: 960px) {
    header {
      padding: 12px 22px 6px;
    }
    header .list {
      display: none;
    }
    header p {
      grid-column: 2;
      font-size: 1.125rem;
    }
    .progress {
      padding: 0 32px 20px;
    }
    .middle {
      display: grid;
      grid-template-columns: minmax(300px, 24rem) minmax(0, 1fr);
      column-gap: 24px;
    }
    aside {
      position: static;
      visibility: visible;
      transform: none;
      opacity: 1;
      padding: 0 12px 20px 32px;
    }
    .deck {
      padding: 0 48px;
    }
    .step {
      padding: 40px 56px;
    }
    footer {
      width: 560px;
      margin: 0 0 0 calc(24rem + (100% - 24rem) / 2);
      transform: translateX(-50%);
      padding-bottom: 24px;
    }
  }
</style>
