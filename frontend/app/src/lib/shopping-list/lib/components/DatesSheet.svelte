<script lang="ts">
  import { addDays, mondayOf, todayStr } from '#lib/meal-plan/lib/dates.ts';
  import Sheet from '#lib/tonight/Sheet.svelte';
  import { crossWeek } from '../weekRange.ts';

  // Which days of the plan to make a list from. It opens on what is left of this week.

  interface Props {
    open: boolean;
    submitting: boolean;
    onClose: () => void;
    onSubmit: (range: { startDate: string; endDate: string }) => void;
  }

  let { open, submitting, onClose, onSubmit }: Props = $props();

  let startDate = $state('');
  let endDate = $state('');
  $effect.pre(() => {
    if (!open) return;
    const today = todayStr();
    startDate = today;
    endDate = addDays(mondayOf(today), 6);
  });
  /** A list covers one Monday to Sunday week. */
  const split = $derived(crossWeek(startDate, endDate));

  function submit(e: SubmitEvent): void {
    e.preventDefault();
    if (submitting || !startDate || endDate < startDate || split) return;
    onSubmit({ startDate, endDate });
  }
</script>

<Sheet {open} name="dates" title="Make shopping list" doneLabel="Cancel" {onClose}>
  <form onsubmit={submit}>
    <p>Pick the date range to pull ingredients from.</p>
    <div>
      <label>
        <span>From</span>
        <input type="date" bind:value={startDate} required />
      </label>
      <label>
        <span>To</span>
        <input type="date" bind:value={endDate} min={startDate} required />
      </label>
    </div>
    {#if split}
      <p class="problem" role="alert">
        {split.message}
        <button type="button" class="b-text" onclick={() => (endDate = split.firstEnd)}>End on {split.firstEnd}</button>
      </p>
    {/if}
    <button type="submit" class="b-now" disabled={submitting || !startDate || !endDate || endDate < startDate || split != null}>
      {submitting ? 'Generating…' : 'Generate'}
    </button>
  </form>
</Sheet>

<style>
  form {
    display: grid;
    gap: 16px;
  }
  form > div {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 12px;
  }
  p {
    margin: 0;
    line-height: 1.45;
    color: var(--text-soft);
  }
  .problem {
    flex-wrap: wrap;
    padding: 12px 8px 4px 16px;
    color: var(--danger);
  }
  label {
    display: grid;
    gap: 5px;
    min-width: 0;
    font-size: 0.9375rem;
    color: var(--text-soft);
  }
  input {
    width: 100%;
    min-width: 0;
    height: 50px;
    padding: 0 12px;
    border: 1.5px solid var(--color-line-strong);
    border-radius: 8px;
    background: var(--paper);
    color: var(--text);
    font: 500 1.0625rem/1 var(--ui);
  }
</style>
