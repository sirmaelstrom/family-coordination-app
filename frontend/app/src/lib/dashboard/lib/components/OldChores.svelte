<script lang="ts">
  // One-off chores nobody has done in a long time, a few at a time. Each stays on the board until someone answers.
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import { dayTitle } from '#lib/meal-plan/lib/dates.ts';
  import type { OldChoreDto } from '../types';

  interface Props {
    chores: OldChoreDto[];
    today: string;
    /** Both answer true when the server took it. */
    onKeep: (chore: OldChoreDto) => Promise<boolean>;
    onDelete: (chore: OldChoreDto) => Promise<boolean>;
  }
  let { chores, today, onKeep, onDelete }: Props = $props();

  const SHOWN = 3;
  let deleting = $state<OldChoreDto | null>(null);

  /** "March 17", with the year when it isn't this one. */
  const day = (date: string): string => dayTitle(date).replace(/^\w+, /, '').replace(`, ${today.slice(0, 4)}`, '');

  async function keep(chore: OldChoreDto): Promise<void> {
    if (await onKeep(chore)) showToast({ message: `Kept “${chore.name}”.`, kind: 'success' });
  }
  async function remove(): Promise<void> {
    const chore = deleting;
    deleting = null;
    if (chore && (await onDelete(chore))) showToast({ message: `Deleted “${chore.name}”.`, kind: 'success' });
  }
</script>

{#if chores.length}
  <div class="ask">
    <h3>{chores.length === 1 ? 'Still need this?' : 'Still need these?'}</h3>
    <ul>
      {#each chores.slice(0, SHOWN) as c (c.id)}
        <li>
          <span class="icon" aria-hidden="true">{c.icon || '•'}</span>
          <span class="what">
            <b>{c.name}</b>
            <small>{c.dueOn ? `Due ${day(c.dueOn)}` : `Added ${day(c.addedOn)}`}</small>
          </span>
          <span class="answers">
            <button type="button" class="b-plain" aria-label="Keep {c.name}" onclick={() => void keep(c)}>Keep</button>
            <button type="button" class="b-text danger" aria-label="Delete {c.name}" onclick={() => (deleting = c)}>Delete</button>
          </span>
        </li>
      {/each}
    </ul>
    {#if chores.length > SHOWN}<p>{chores.length - SHOWN} more after these.</p>{/if}
  </div>
{/if}

<ConfirmDialog
  open={deleting !== null}
  title="Delete this chore?"
  message={deleting ? `“${deleting.name}” will be deleted for everyone. This can’t be undone.` : ''}
  confirmLabel="Delete"
  danger
  onCancel={() => (deleting = null)}
  onConfirm={() => void remove()}
/>

<style>
  .ask {
    margin-top: 14px;
    padding-top: 12px;
    border-top: 1px solid var(--line);
  }
  h3 {
    margin: 0 0 4px;
    font: 600 1.0625rem/1.3 var(--ui);
  }
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  li {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 4px 12px;
    padding: 8px 0;
  }
  .icon {
    width: 26px;
    text-align: center;
    font-size: 1.25rem;
    line-height: 1;
  }
  .what {
    flex: 1 1 140px;
    min-width: 0;
    display: grid;
    gap: 2px;
  }
  .what b {
    font: 500 1.0625rem/1.25 var(--ui);
    overflow-wrap: anywhere;
  }
  small,
  p {
    margin: 0;
    font: 500 0.9375rem/1.2 var(--ui);
    color: var(--text-soft);
  }
  .answers {
    display: flex;
    gap: 4px;
    margin-left: auto;
  }
  p {
    padding: 6px 0;
  }
</style>
