<script lang="ts">
  // ─────────────────────────────────────────────────────────────────────────
  // Digest-settings sheet (WP-11). A bottom sheet to configure the household's
  // weekly Discord digest: enabled toggle, send day + hour, and a WRITE-ONLY
  // webhook field.
  //
  // ⚠ MN7 (write-only webhook): the stored webhook URL is NEVER fetched,
  //   rendered, or logged here. GET returns only `hasWebhook` + `webhookHint`.
  //   The input is type="url" + autocomplete="off"; the value is sent to the
  //   server only when the user has typed something (webhookAction:'set').
  //   "Remove" sends webhookAction:'clear'; an untouched input sends 'keep'.
  //
  // ⚠ MN9 (no client date math): lastSentAt is an ISO-8601 UTC string.
  //   We render it with `new Date(isoString).toLocaleString()` — constructing a
  //   Date from a full ISO timestamp (NOT from 'YYYY-MM-DD') is safe in all
  //   timezones. We never use `new Date('YYYY-MM-DD')`.
  // ─────────────────────────────────────────────────────────────────────────
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { DigestDay, DigestSettingsView, DigestSettingsUpdate, WebhookAction } from '../types';
  import { getDigestSettings, updateDigestSettings, ApiError } from '../api';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    onClose: () => void;
  }

  let { open, onClose }: Props = $props();

  // ── Form state ────────────────────────────────────────────────────────────
  let enabled = $state(false);
  let sendDayOfWeek = $state<DigestDay>('sunday');
  let sendHourLocal = $state(9);

  /**
   * Tri-state webhook control:
   *  - 'keep'  — input untouched; send webhookAction:'keep'
   *  - 'set'   — user has typed a new URL; send webhookAction:'set' + webhookUrl
   *  - 'clear' — user clicked Remove; send webhookAction:'clear'
   * We track the intent here so 'keep' is the default when the user opens the
   * sheet and does not touch the webhook field.
   */
  let webhookAction = $state<WebhookAction>('keep');
  /**
   * The new URL the user typed. ONLY sent to the server when webhookAction='set'.
   * Never logged, never rendered back, never placed in a query string (MN7).
   */
  let pendingWebhookUrl = $state('');

  /** The last-loaded view (for the status display + reset). */
  let view = $state<DigestSettingsView | null>(null);
  let loadError = $state<string | null>(null);
  let fetchInFlight = $state(false);
  let submitting = $state(false);
  let localError = $state<string | null>(null);

  let dialogEl: HTMLDialogElement | null = $state(null);

  const DAYS: { id: DigestDay; label: string }[] = [
    { id: 'sunday', label: 'Sun' },
    { id: 'monday', label: 'Mon' },
    { id: 'tuesday', label: 'Tue' },
    { id: 'wednesday', label: 'Wed' },
    { id: 'thursday', label: 'Thu' },
    { id: 'friday', label: 'Fri' },
    { id: 'saturday', label: 'Sat' },
  ];

  /** Format hour 0–23 as a friendly AM/PM label. */
  function formatHour(h: number): string {
    if (h === 0) return '12 AM (midnight)';
    if (h === 12) return '12 PM (noon)';
    return h < 12 ? `${h} AM` : `${h - 12} PM`;
  }

  function resetForm(v: DigestSettingsView): void {
    enabled = v.enabled;
    sendDayOfWeek = v.sendDayOfWeek;
    sendHourLocal = v.sendHourLocal;
    webhookAction = 'keep';
    pendingWebhookUrl = '';
    localError = null;
  }

  async function load(): Promise<void> {
    fetchInFlight = true;
    loadError = null;
    try {
      const v = await getDigestSettings();
      view = v;
      resetForm(v);
    } catch (e) {
      if (e instanceof ApiError) {
        console.warn(`Failed to load digest settings (HTTP ${e.status}):`, e.message);
      }
      loadError = "Couldn't load digest settings right now.";
    } finally {
      fetchInFlight = false;
    }
  }

  backCloses('digest', () => open, () => onClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      dialogEl.showModal();
      // Load fresh settings each time the sheet opens.
      void load();
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  /** Called when the user types in the "Replace webhook" input. */
  function onWebhookInput(e: Event): void {
    const val = (e.currentTarget as HTMLInputElement).value;
    // Updating pendingWebhookUrl; do NOT log val (MN7).
    pendingWebhookUrl = val;
    webhookAction = val.length > 0 ? 'set' : 'keep';
  }

  /** "Remove" clears the stored URL (sends webhookAction:'clear'). */
  function handleRemoveWebhook(): void {
    pendingWebhookUrl = '';
    webhookAction = 'clear';
  }

  /** Undo a pending Remove or Replace (revert to 'keep'). */
  function handleKeepWebhook(): void {
    pendingWebhookUrl = '';
    webhookAction = 'keep';
  }

  async function handleSubmit(e: SubmitEvent): Promise<void> {
    e.preventDefault();
    if (submitting) return;

    // Validate: if the user is setting a new URL it must be non-empty.
    if (webhookAction === 'set' && !pendingWebhookUrl.trim()) {
      localError = 'Paste a Discord webhook URL to save it, or leave the field empty to keep the current one.';
      return;
    }

    localError = null;
    submitting = true;

    const body: DigestSettingsUpdate = {
      enabled,
      cadence: 'weekly',
      sendDayOfWeek,
      sendHourLocal,
      webhookAction,
      // Include webhookUrl ONLY when setting — never send it on keep/clear (MN7).
      ...(webhookAction === 'set' ? { webhookUrl: pendingWebhookUrl } : {}),
    };

    try {
      const updated = await updateDigestSettings(body);
      view = updated;
      // Reset the webhook input to 'keep' after a successful save so re-opening
      // the sheet doesn't re-show the typed URL.
      resetForm(updated);
      showToast({ message: 'Digest settings saved.', kind: 'success' });
      onClose();
    } catch (e) {
      if (e instanceof ApiError && e.isClientRejection) {
        localError = "The settings couldn't be saved — check the webhook URL.";
        showToast({ message: "Digest settings couldn't be saved.", kind: 'error' });
      } else {
        showToast({ message: 'Something went wrong saving digest settings.', kind: 'error' });
      }
    } finally {
      submitting = false;
    }
  }

  /**
   * Render a lastSentAt ISO-8601 UTC string as a human-friendly local time.
   * We construct Date from the full ISO timestamp (includes time + 'Z') —
   * this is MN9-safe. NEVER use `new Date('YYYY-MM-DD')`.
   */
  function formatLastSent(iso: string): string {
    // Full ISO-8601 UTC string (e.g. "2026-05-30T09:00:00Z") is safe to parse
    // because it includes the time component and the 'Z' offset — no ambiguous
    // date-only string involved (MN9 safe).
    return new Date(iso).toLocaleString();
  }
</script>

<dialog bind:this={dialogEl} onclose={onClose} class="form-sheet">
  <form method="dialog" onsubmit={handleSubmit}>
    <header>
      <h2>Weekly Digest</h2>
    </header>

    <div class="body">
      {#if fetchInFlight}
        <p class="waiting">Loading settings…</p>
      {:else if loadError}
        <div class="problem" role="alert">
          {loadError}
          <button type="button" class="b-text" onclick={load}>Retry</button>
        </div>
      {:else if view}
        <!-- Enabled toggle -->
        <label class="field switch">
          <span>Send weekly digest</span>
          <input
            type="checkbox"
            role="switch"
            bind:checked={enabled}
            aria-label="Enable weekly digest"
          />
        </label>

        <!-- Send day -->
        <fieldset class="field" disabled={!enabled}>
          <legend>Send day</legend>
          <div class="choices even" role="group" aria-label="Send day of week">
            {#each DAYS as day (day.id)}
              <button
                type="button"
                aria-pressed={sendDayOfWeek === day.id}
                onclick={() => (sendDayOfWeek = day.id)}
              >
                {day.label}
              </button>
            {/each}
          </div>
        </fieldset>

        <!-- Send hour -->
        <fieldset class="field" disabled={!enabled}>
          <legend>Send time (local)</legend>
          <div class="hour">
            <input
              type="range"
              min="0"
              max="23"
              step="1"
              bind:value={sendHourLocal}
              aria-label="Send hour"
            />
            <span>{formatHour(sendHourLocal)}</span>
          </div>
        </fieldset>

        <!-- Webhook (WRITE-ONLY — MN7) -->
        <fieldset class="field">
          <legend>Discord webhook</legend>

          <!-- Status display: show hasWebhook + hint. NEVER show the actual URL. -->
          <p class="hint">
            {#if webhookAction === 'clear'}
              <span class="gone">Will be removed on save.</span>
            {:else if view.hasWebhook && webhookAction === 'keep'}
              Webhook set ••••{view.webhookHint ?? ''}
            {:else if !view.hasWebhook && webhookAction === 'keep'}
              Not configured
            {:else if webhookAction === 'set'}
              New webhook will be saved.
            {/if}
          </p>

          {#if webhookAction === 'clear'}
            <!-- Pending removal — offer an undo -->
            <button type="button" class="b-plain fit" onclick={handleKeepWebhook}>
              Undo remove
            </button>
          {:else if webhookAction === 'set'}
            <!-- URL typed — show the input + offer to cancel the replacement -->
            <input
              type="url"
              autocomplete="off"
              placeholder="https://discord.com/api/webhooks/…"
              class="entry"
              aria-label="New Discord webhook URL"
              value={pendingWebhookUrl}
              oninput={onWebhookInput}
            />
            <button type="button" class="b-plain fit" onclick={handleKeepWebhook}>
              Cancel replacement
            </button>
          {:else}
            <!-- 'keep' state — show the replace input + optional Remove -->
            <input
              type="url"
              autocomplete="off"
              placeholder={view.hasWebhook ? 'Paste a new URL to replace it' : 'Paste Discord webhook URL'}
              class="entry"
              aria-label="Replace Discord webhook URL"
              value={pendingWebhookUrl}
              oninput={onWebhookInput}
            />
            {#if view.hasWebhook}
              <button
                type="button"
                class="b-text danger fit"
                onclick={handleRemoveWebhook}
              >
                Remove webhook
              </button>
            {/if}
          {/if}
        </fieldset>

        <!-- Last sent -->
        {#if view.lastSentAt}
          <p class="hint">
            Last sent: {formatLastSent(view.lastSentAt)}
          </p>
        {/if}

        {#if localError}
          <p class="problem" role="alert">{localError}</p>
        {/if}
      {/if}
    </div>

    <footer>
      <button type="button" class="b-plain" onclick={onClose} disabled={submitting}>
        Cancel
      </button>
      <button
        type="submit"
        class="b-now"
        disabled={submitting || fetchInFlight || !!loadError}
      >
        {submitting ? 'Saving…' : 'Save settings'}
      </button>
    </footer>
  </form>
  <Toasts />
</dialog>

<style>
  .hour {
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    align-items: center;
    gap: 14px;
    min-height: 48px;
    color: var(--text);
    font-size: 1.0625rem;
  }
  .hour input {
    height: 44px;
    accent-color: var(--brass);
    cursor: pointer;
  }
  .hour span {
    min-width: 5.5em;
    text-align: right;
  }
  .gone {
    color: var(--danger);
  }
  .fit {
    justify-self: start;
  }
</style>
