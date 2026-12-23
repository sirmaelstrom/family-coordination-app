<script lang="ts">
  // Household Requests view (#admin-households-root). Parity with HouseholdAdmin.razor:
  // SITE-ADMIN ONLY (a 403 on load → "Access denied", R-C4), a pending/all filter, request
  // cards with approve (confirm) / reject (reason dialog), and an existing-households table.
  // The approve transaction / already-reviewed 409 / member counts are SERVER-side (R-C2/3/8);
  // this view just renders + drives them. Polls at 30s while visible (R-C9).
  import PageHead from '#lib/shell/PageHead.svelte';
  import { onMount } from 'svelte';
  import type { ShellContext, HouseholdRequestDto } from './lib/types';
  import { householdRequestsStore } from './lib/householdRequestsStore.svelte';
  import { formatDateTime, formatDate } from './lib/dates';
  import { startLiveness, type LivenessHandle } from '#lib/liveness.ts';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';
  import RejectReasonDialog from './lib/components/RejectReasonDialog.svelte';

  let { ctx }: { ctx: ShellContext } = $props();
  const store = householdRequestsStore;

  let filter = $state<'pending' | 'all'>('pending');
  const filtered = $derived(
    filter === 'pending' ? store.requests.filter((r) => r.status === 'pending') : store.requests,
  );

  onMount(() => {
    void ctx; // host context available; not needed by the store
    let handle: LivenessHandle | null = null;
    void (async () => {
      await store.load();
      // Only poll once we know the caller is a site admin (parity: the timer started inside the
      // _isSiteAdmin branch). A non-admin's 403 view stays static.
      if (!store.accessDenied) {
        handle = startLiveness(() => store.load(), 30_000);
      }
    })();
    return () => handle?.stop();
  });

  function statusLabel(status: HouseholdRequestDto['status']): string {
    return status === 'approved' ? 'Approved' : status === 'rejected' ? 'Rejected' : 'Pending';
  }

  // Approve confirm.
  let confirmRequest = $state<HouseholdRequestDto | null>(null);
  const approveMessage = $derived(
    confirmRequest ? `Create household “${confirmRequest.householdName}” for ${confirmRequest.displayName}?` : '',
  );
  async function confirmApprove() {
    const r = confirmRequest;
    confirmRequest = null;
    if (r) await store.approve(r.id, r.householdName);
  }

  // Reject reason dialog.
  let rejectTarget = $state<HouseholdRequestDto | null>(null);
  async function confirmReject(reason: string) {
    const r = rejectTarget;
    rejectTarget = null;
    if (r) await store.reject(r.id, reason, r.displayName);
  }

  // Invite a household (admin "push" — create the household + owner directly).
  let inviteName = $state('');
  let inviteEmail = $state('');
  let inviteDisplayName = $state('');
  const canInvite = $derived(
    inviteName.trim().length > 0 && inviteEmail.trim().length > 0 && !store.creating,
  );
  async function submitInvite(e: SubmitEvent) {
    e.preventDefault();
    if (!canInvite) return;
    const ok = await store.createHousehold(inviteName.trim(), inviteEmail.trim(), inviteDisplayName);
    if (ok) {
      inviteName = '';
      inviteEmail = '';
      inviteDisplayName = '';
    }
  }
</script>

<PageHead title="Household Requests" />

{#if store.accessDenied}
  <p class="problem">Access denied. Only site administrators can manage household requests.</p>
{:else}
  <div class="choices" role="group" aria-label="Filter requests">
    <button type="button" aria-pressed={filter === 'pending'} onclick={() => (filter = 'pending')}>Pending</button>
    <button type="button" aria-pressed={filter === 'all'} onclick={() => (filter = 'all')}>All</button>
  </div>

  {#if store.loading}
    <p class="waiting">Loading…</p>
  {:else if store.error}
    <p class="problem" role="alert">{store.error}</p>
  {:else}
    {#if filtered.length === 0}
      <p class="hint">{filter === 'pending' ? 'No pending household requests.' : 'No household requests yet.'}</p>
    {:else}
      <ul class="flat-rows">
        {#each filtered as r (r.id)}
          <li class="flat-row">
            <span class="what">
              <b>{r.householdName}</b> <span class="row-tag">{statusLabel(r.status)}</span>
              <small>{r.displayName} ({r.email})</small>
              <small>Requested: {formatDateTime(r.requestedAt)}</small>
              {#if r.reviewedAt}<small>Reviewed: {formatDate(r.reviewedAt)}{#if r.reviewedBy} by {r.reviewedBy}{/if}</small>{/if}
              {#if r.status === 'rejected' && r.rejectionReason}<small>Rejection reason: {r.rejectionReason}</small>{/if}
            </span>
            {#if r.status === 'pending'}
              <span class="acts">
                <button type="button" class="b-text" onclick={() => (confirmRequest = r)}>Approve</button>
                <button type="button" class="b-text danger" onclick={() => (rejectTarget = r)}>Reject</button>
              </span>
            {/if}
          </li>
        {/each}
      </ul>
    {/if}

    <div class="page-two">
      <section class="page-part">
        <h2 class="part-head">Invite a Household</h2>
        <p class="hint">
          Create a new household and its owner. They can sign in with Google straight away — no request to approve.
        </p>
        <form onsubmit={submitInvite}>
          <label class="field">
            <span>Household name</span>
            <input type="text" bind:value={inviteName} maxlength="200" placeholder="The Smiths" required />
          </label>
          <label class="field">
            <span>Owner email</span>
            <input type="email" bind:value={inviteEmail} maxlength="256" placeholder="owner@example.com" required />
          </label>
          <label class="field">
            <span>Owner name (optional)</span>
            <input type="text" bind:value={inviteDisplayName} maxlength="200" placeholder="Jane Smith" />
          </label>
          <button type="submit" class="b-now" disabled={!canInvite}>{store.creating ? 'Creating…' : 'Create household'}</button>
        </form>
      </section>

      <section class="page-part main">
        <h2 class="part-head">Existing Households</h2>
        {#if store.households.length === 0}
          <p class="hint">No households exist yet.</p>
        {:else}
          <table>
            <thead>
              <tr><th>Household</th><th>Members</th><th>Created</th></tr>
            </thead>
            <tbody>
              {#each store.households as h (h.householdId)}
                <tr>
                  <td>{h.name}</td>
                  <td>{h.memberCount}</td>
                  <td>{formatDate(h.createdAt)}</td>
                </tr>
              {/each}
            </tbody>
          </table>
        {/if}
      </section>
    </div>
  {/if}
{/if}

<ConfirmDialog
  open={confirmRequest != null}
  title="Approve Request"
  message={approveMessage}
  confirmLabel="Approve"
  tone="primary"
  onCancel={() => (confirmRequest = null)}
  onConfirm={confirmApprove}
/>
<RejectReasonDialog
  open={rejectTarget != null}
  requestorName={rejectTarget?.displayName ?? ''}
  householdName={rejectTarget?.householdName ?? ''}
  onCancel={() => (rejectTarget = null)}
  onConfirm={confirmReject}
/>

<style>
  .choices {
    margin: 4px 0 16px;
  }
  .page-two {
    margin-top: 34px;
  }
  form {
    display: grid;
    gap: 14px;
  }
  form button {
    justify-self: start;
  }
  table {
    width: 100%;
    border-collapse: separate;
    border-spacing: 0 3px;
    margin-top: -3px;
  }
  th,
  td {
    padding: 0 14px;
    text-align: left;
  }
  th {
    color: var(--text-soft);
    font-size: 0.9375rem;
    font-weight: 500;
  }
  td {
    height: 48px;
    background: var(--paper);
    overflow-wrap: anywhere;
  }
  td:first-child {
    font-weight: 600;
  }
  td:last-child {
    white-space: nowrap;
  }
  @media (max-width: 599.98px) {
    .flat-row {
      grid-template-columns: minmax(0, 1fr);
    }
    .flat-row .acts {
      justify-content: flex-end;
    }
  }
</style>
