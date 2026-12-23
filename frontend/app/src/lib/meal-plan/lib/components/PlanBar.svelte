<script lang="ts">
  import { mondayOf, weekRangeLabel } from '../dates';
  import { shortRange } from '../dinner';
  import type { PlanView } from '../view';

  // Which week this is, the way to the others, and on a phone the day or the whole week.

  interface Props {
    view: PlanView;
    date: string;
    today: string;
    /** A phone shows a day or the week. A desktop shows both at once. */
    phone: boolean;
    /** A list is being made. */
    listing?: boolean;
    onStep: (dir: -1 | 1) => void;
    onToday: () => void;
    onViewChange: (view: PlanView) => void;
    onMakeList: () => void;
  }

  let { view, date, today, phone, listing = false, onStep, onToday, onViewChange, onMakeList }: Props = $props();
  const monday = $derived(mondayOf(date));
  const away = $derived(phone && view === 'day' ? date !== today : monday !== mondayOf(today));
</script>

<header>
  <div class="week">
    <h1>
      <span aria-hidden="true">{shortRange(monday)}</span>
      <span class="sr-only">{weekRangeLabel(monday)}</span>
    </h1>
    <button type="button" class="step" aria-label="Previous week" onclick={() => onStep(-1)}>
      <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M12.5 4 6.5 10l6 6" /></svg>
    </button>
    <button type="button" class="step" aria-label="Next week" onclick={() => onStep(1)}>
      <svg viewBox="0 0 20 20" aria-hidden="true"><path d="m7.5 4 6 6-6 6" /></svg>
    </button>
  </div>
  {#if away}<button type="button" class="b-text" onclick={onToday}>Today</button>{/if}
  {#if phone}
    <button type="button" class="b-plain other" onclick={() => onViewChange(view === 'day' ? 'week' : 'day')}>
      {view === 'day' ? 'Week' : 'Day'}
    </button>
  {:else}
    <button type="button" class="b-plain list" disabled={listing} onclick={onMakeList}>Make shopping list</button>
  {/if}
</header>

<style>
  header {
    display: flex;
    align-items: center;
    gap: 4px;
    min-height: 52px;
    padding: 0 16px;
  }
  .week {
    display: flex;
    align-items: center;
    margin-right: auto;
  }
  h1 {
    margin: 0 6px 0 0;
    font: 650 1.1875rem/1.2 var(--dish);
    letter-spacing: -0.01em;
    white-space: nowrap;
  }
  .step {
    display: grid;
    place-items: center;
    width: 44px;
    height: 48px;
    border: 0;
    background: none;
    color: inherit;
    cursor: pointer;
    touch-action: manipulation;
  }
  .step svg {
    width: 20px;
    height: 20px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.2;
    stroke-linecap: round;
    stroke-linejoin: round;
  }
  .other {
    min-height: 44px;
    padding: 0 14px;
  }
  .b-text {
    padding: 0 6px;
  }
  @media (max-width: 369px) {
    .b-text {
      display: none;
    }
  }
  @media (min-width: 960px) {
    header {
      gap: 12px;
      padding: 0;
    }
    h1 {
      margin-right: 10px;
      font-size: 1.875rem;
      letter-spacing: -0.02em;
    }
    .list {
      min-height: 44px;
    }
  }
</style>
