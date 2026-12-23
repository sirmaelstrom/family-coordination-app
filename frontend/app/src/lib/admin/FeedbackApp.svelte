<script lang="ts">
  // Feedback view (#admin-feedback-root). Parity with FeedbackAdmin.razor: DUAL-MODE
  // (the server scopes the list — admin sees all, a regular user sees own household, R-C1),
  // an all/unread/open filter, type chip + New/Resolved chips + author line, and per-item
  // mark-read / resolve / reopen. Polls at 15s while visible (R-C9).
  // Also launches the shared send-feedback dialog — this inbox is where people come looking.
  import PageHead from '#lib/shell/PageHead.svelte';
  import { onMount } from 'svelte';
  import type { ShellContext, FeedbackDto, FeedbackType } from './lib/types';
  import { feedbackStore } from './lib/feedbackStore.svelte';
  import { formatDateTime } from './lib/dates';
  import { startLiveness } from '#lib/liveness.ts';
  import { feedbackSubmitCount, openFeedback } from '#lib/shared/feedback-store.svelte.ts';

  let { ctx }: { ctx: ShellContext } = $props();
  const store = feedbackStore;

  // The enum is camelCase on the wire; the row shows a friendly label (R-C10).
  const TYPE_LABEL: Record<FeedbackType, string> = { bug: 'Bug', featureRequest: 'Feature Request', general: 'General' };

  let filter = $state<'all' | 'unread' | 'open'>('all');
  const filtered = $derived(
    filter === 'unread'
      ? store.items.filter((i) => !i.isRead)
      : filter === 'open'
        ? store.items.filter((i) => !i.isResolved)
        : store.items,
  );

  onMount(() => {
    void ctx;
    void store.load();
    const handle = startLiveness(() => store.load(), 15_000);
    return () => handle.stop();
  });

  // Refetch on submit instead of waiting out the 15s poll. Reads only the counter (never what load() writes),
  // so it cannot loop; the 0 guard skips the mount run, where onMount's load() is already in flight.
  $effect(() => {
    if (feedbackSubmitCount() > 0) void store.load();
  });

  /** Author suffix (R-C6): live user → name; deleted → "Deleted user"; anonymous → nothing. */
  function authorSuffix(item: FeedbackDto): string {
    if (item.authorName) return ` — ${item.authorName}`;
    if (item.authorDeleted) return ' — Deleted user';
    return '';
  }
</script>

<PageHead title="Feedback & Requests" />

<div class="tools">
  <div class="choices" role="group" aria-label="Filter feedback">
    <button type="button" aria-pressed={filter === 'all'} onclick={() => (filter = 'all')}>All</button>
    <button type="button" aria-pressed={filter === 'unread'} onclick={() => (filter = 'unread')}>Unread</button>
    <button type="button" aria-pressed={filter === 'open'} onclick={() => (filter = 'open')}>Open</button>
  </div>
  <button type="button" class="b-now" onclick={() => openFeedback()}>Send feedback</button>
</div>

{#if store.loading}
  <p class="waiting">Loading…</p>
{:else if store.error}
  <p class="problem" role="alert">{store.error}</p>
{:else if filtered.length === 0}
  <p class="hint">No feedback yet.</p>
{:else}
  <ul class="flat-rows">
    {#each filtered as item (item.id)}
      <li class="flat-row" class:new={!item.isRead}>
        <span class="what">
          <b>{TYPE_LABEL[item.type] ?? item.type}</b>
          {#if !item.isRead}<span class="row-tag">New</span>{/if}
          {#if item.isResolved}<span class="row-tag">Resolved</span>{/if}
          <small>{formatDateTime(item.createdAt)}{authorSuffix(item)}</small>
        </span>
        <span class="acts">
          {#if !item.isRead}
            <button type="button" class="b-text" onclick={() => store.markRead(item.id)}>Mark read</button>
          {/if}
          {#if !item.isResolved}
            <button type="button" class="b-text" onclick={() => store.markResolved(item.id)}>Resolve</button>
          {:else}
            <button type="button" class="b-text" onclick={() => store.reopen(item.id)}>Reopen</button>
          {/if}
        </span>
        <p>{item.message}</p>
        {#if item.currentPage}<small class="from">{item.currentPage}</small>{/if}
      </li>
    {/each}
  </ul>
{/if}

<style>
  .tools {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 8px 20px;
    margin: 4px 0 16px;
  }
  .flat-row > :is(p, .from) {
    grid-column: 1 / -1;
  }
  .flat-row p {
    margin: 0;
    padding: 0 10px 8px 0;
    line-height: 1.45;
    white-space: pre-wrap;
    overflow-wrap: anywhere;
  }
  .from {
    padding-bottom: 8px;
  }
  .new b {
    color: var(--brass);
  }
  @media (max-width: 599.98px) {
    .flat-row {
      grid-template-columns: minmax(0, 1fr);
    }
    .acts {
      order: 1;
      margin-left: -10px;
    }
  }
</style>
