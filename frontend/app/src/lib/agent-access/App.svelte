<script lang="ts">
  // Settings → Agent access (quest 8bfa42cf): the member mints, lists and revokes their OWN personal access tokens
  // for agent clients (Claude Code, Codex) that call the app's /mcp endpoint. Fronts /api/agent-tokens.
  // The secret is shown once, right after minting; the list never carries it. No polling (a settings surface).
  import PageHead from '#lib/shell/PageHead.svelte';
  import { untrack } from 'svelte';
  import type { AgentAccess, AgentTokenDto, ShellContext } from './lib/types';
  import { ApiError, listAgentTokens, mintAgentToken, revokeAgentToken } from './lib/api';
  import {
    DEFAULT_EXPIRY_DAYS,
    accessLabel,
    clientSetup,
    describeToken,
    formatDate,
    mintBody,
    reauthUrl,
    type ExpiryChoice,
  } from './lib/ops';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';

  let { ctx }: { ctx: ShellContext } = $props();

  let loading = $state(true);
  let loadError = $state<string | null>(null);
  let tokens = $state<AgentTokenDto[]>([]);
  let householdName = $state<string | null>(null);
  let presets = $state<number[]>([30, 90, 365]);
  let maxLifetimeDays = $state(365);

  let label = $state('');
  let access = $state<AgentAccess>('readWrite');
  let expiryMode = $state<string>(String(DEFAULT_EXPIRY_DAYS)); // a preset's days, or 'custom'
  let customDate = $state('');
  let formError = $state<string | null>(null);
  let needsReauth = $state(false);
  let busy = $state(false);

  /** The just-minted secret. Forgotten on dismiss, reload, or the next mint. */
  let revealed = $state<{ token: string; label: string; expiresAt: string } | null>(null);
  let confirmRevoke = $state<AgentTokenDto | null>(null);

  const origin = typeof window === 'undefined' ? '' : window.location.origin;
  const setup = clientSetup(origin);

  function localDate(offsetDays: number): string {
    const d = new Date();
    d.setDate(d.getDate() + offsetDays);
    const mm = String(d.getMonth() + 1).padStart(2, '0');
    const dd = String(d.getDate()).padStart(2, '0');
    return `${d.getFullYear()}-${mm}-${dd}`;
  }
  const minDate = localDate(1);
  const maxDate = $derived(localDate(maxLifetimeDays));

  const activeTokens = $derived(tokens.filter((t) => t.status === 'active'));
  const pastTokens = $derived(tokens.filter((t) => t.status !== 'active'));

  async function load(): Promise<void> {
    loading = true;
    loadError = null;
    try {
      const list = await listAgentTokens();
      tokens = list.tokens;
      householdName = list.householdName;
      presets = list.expiryPresetDays;
      maxLifetimeDays = list.maxLifetimeDays;
    } catch (e) {
      loadError = e instanceof ApiError ? e.message : 'Could not load your agent tokens.';
    } finally {
      loading = false;
    }
  }

  $effect(() => {
    untrack(() => {
      void ctx; // household + member resolved server-side from the cookie
      void load();
    });
  });

  async function mint(event: SubmitEvent): Promise<void> {
    event.preventDefault();
    formError = null;
    needsReauth = false;
    const expiry: ExpiryChoice =
      expiryMode === 'custom' ? { kind: 'date', date: customDate } : { kind: 'days', days: Number(expiryMode) };
    const built = mintBody(label, access, expiry);
    if ('error' in built) {
      formError = built.error;
      return;
    }
    busy = true;
    revealed = null;
    try {
      const minted = await mintAgentToken(built.body);
      revealed = { token: minted.token, label: minted.label, expiresAt: minted.expiresAt };
      label = '';
      await load();
    } catch (e) {
      if (e instanceof ApiError && e.status === 403) {
        needsReauth = true;
      } else {
        formError = e instanceof ApiError ? e.message : 'The token was not created. Try again.';
      }
    } finally {
      busy = false;
    }
  }

  async function copySecret(): Promise<void> {
    if (!revealed) return;
    try {
      await navigator.clipboard.writeText(revealed.token);
      showToast({ message: 'Token copied. Paste it where your agent reads FAMILYAPP_TOKEN.', kind: 'success' });
    } catch {
      showToast({ message: 'Unable to copy — select the token and copy it manually', kind: 'error' });
    }
  }

  async function revoke(token: AgentTokenDto): Promise<void> {
    confirmRevoke = null;
    busy = true;
    try {
      await revokeAgentToken(token.id);
      showToast({ message: `“${token.label}” revoked. Its next call will be refused.`, kind: 'success' });
    } catch (e) {
      showToast({ message: e instanceof ApiError ? e.message : 'The token was not revoked. Try again.', kind: 'error' });
    } finally {
      busy = false;
      await load();
    }
  }
</script>

<PageHead title="Agent access" />

<div class="page-two">
  <section class="page-part">
    <h2 class="part-head">Create a token</h2>
    <p class="hint">
      A token lets an AI agent such as Claude Code or Codex read and plan the recipes, meal plan and shopping lists of
      {householdName ?? 'your household'} as you. It cannot delete anything, change members or settings, or create tokens. Make one per client so you can
      revoke them separately.
    </p>

    <form class="form" onsubmit={mint}>
      <label class="field">
        <span>Name</span>
        <input type="text" maxlength="100" placeholder="e.g. Claude Code on my laptop" bind:value={label} data-testid="aa-label" />
      </label>

      <fieldset class="field">
        <legend>Access</legend>
        <label class="pick"><input type="radio" name="aa-access" value="readWrite" bind:group={access} /> Read and write — add recipes, plan meals, build lists</label>
        <label class="pick"><input type="radio" name="aa-access" value="read" bind:group={access} /> Read only</label>
      </fieldset>

      <label class="field">
        <span>Expires</span>
        <select bind:value={expiryMode} data-testid="aa-expiry">
          {#each presets as days (days)}
            <option value={String(days)}>In {days} days</option>
          {/each}
          <option value="custom">On a date…</option>
        </select>
      </label>
      {#if expiryMode === 'custom'}
        <label class="field">
          <span>Expiry date</span>
          <input type="date" min={minDate} max={maxDate} bind:value={customDate} />
        </label>
      {/if}

      {#if formError}<p class="problem" role="alert">{formError}</p>{/if}
      {#if needsReauth}
        <p class="problem" role="alert">
          For your security, sign in again before creating a token.
          <a class="b-text" href={reauthUrl()}>Sign in again</a>
        </p>
      {/if}

      <button type="submit" class={revealed ? 'b-plain' : 'b-now'} disabled={busy} data-testid="aa-create">Create token</button>
    </form>

    {#if revealed}
      <div class="inset-form" data-testid="aa-reveal">
        <p>
          <strong>Copy “{revealed.label}” now.</strong> It is shown only once; the app keeps only a fingerprint of it. It
          expires {formatDate(revealed.expiresAt)}.
        </p>
        <div class="entry-line">
          <input class="entry" type="text" readonly value={revealed.token} aria-label="New agent token" onfocus={(e) => (e.currentTarget as HTMLInputElement).select()} />
          <button type="button" class="b-now" onclick={() => void copySecret()}>Copy</button>
          <button type="button" class="b-plain" onclick={() => (revealed = null)}>Done</button>
        </div>
        <p class="hint">Store it in the <code>FAMILYAPP_TOKEN</code> environment variable on the machine that runs the agent, then:</p>
        {#each setup as row (row.client)}
          <p><strong>{row.client}</strong></p>
          <pre>{row.text}</pre>
        {/each}
      </div>
    {/if}
  </section>

  <section class="page-part main" data-testid="aa-tokens">
    <h2 class="part-head">Your tokens</h2>
    {#if loading && tokens.length === 0}
      <p class="waiting">Loading…</p>
    {:else if loadError}
      <div class="problem" role="alert">
        {loadError}
        <button type="button" class="b-text" onclick={() => void load()}>Retry</button>
      </div>
    {:else if activeTokens.length === 0 && pastTokens.length === 0}
      <p class="hint">You have no agent tokens.</p>
    {:else}
      <ul class="flat-rows">
        {#each [...activeTokens, ...pastTokens] as token (token.id)}
          <li class="flat-row" data-status={token.status}>
            <span class="what">
              <b>{token.label}</b>
              <small>{accessLabel(token.access)}&ensp;<code>{token.safePrefix}…</code></small>
              <small>{describeToken(token)}</small>
            </span>
            {#if token.status === 'active'}
              <button type="button" class="b-text danger" disabled={busy} onclick={() => (confirmRevoke = token)}>Revoke</button>
            {/if}
          </li>
        {/each}
      </ul>
    {/if}
  </section>
</div>

<ConfirmDialog
  open={confirmRevoke !== null}
  danger
  title="Revoke this token?"
  message={confirmRevoke ? `“${confirmRevoke.label}” stops working on its next call. This can't be undone; you can create a new token.` : ''}
  confirmLabel="Revoke"
  onCancel={() => (confirmRevoke = null)}
  onConfirm={() => confirmRevoke && void revoke(confirmRevoke)}
/>

<style>
  .form {
    display: grid;
    gap: 18px;
    justify-items: stretch;
  }
  .form > button {
    justify-self: start;
  }
  .pick {
    display: grid;
    grid-template-columns: 22px minmax(0, 1fr);
    align-items: center;
    gap: 12px;
    min-height: 48px;
    padding: 6px 14px;
    background: var(--recess);
    color: var(--text);
    font-size: 1rem;
    line-height: 1.3;
    cursor: pointer;
  }
  .pick + .pick {
    margin-top: -5px;
  }
  .pick:has(input:checked) {
    background: var(--now);
    color: var(--on-now);
  }
  .pick input {
    width: 20px;
    height: 20px;
    margin: 0;
  }
  .inset-form p {
    margin: 0;
    line-height: 1.45;
  }
  pre {
    margin: 0;
    padding: 12px;
    overflow-x: auto;
    background: var(--recess);
    font-size: 0.875rem;
    line-height: 1.5;
  }
  .flat-row[data-status]:not([data-status='active']) .what {
    color: var(--text-soft);
  }
</style>
