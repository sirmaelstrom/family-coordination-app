<script lang="ts">
  // Canonical send-feedback dialog — mounted ONCE in +layout.svelte and opened from
  // anywhere via openFeedback() (same shape as the shared Toasts region). Ports the
  // deleted Blazor dialog's three types and type-driven copy, but POSTs
  // /api/settings/feedback rather than writing the DB itself.
  import {
    FEEDBACK_MAX_LENGTH,
    closeFeedback,
    feedbackError,
    feedbackOpen,
    feedbackSubmitting,
    submitFeedback,
    type FeedbackKind,
  } from './feedback-store.svelte';
  import { backCloses } from './back-closes.svelte';
  import Toasts from './Toasts.svelte';

  const KINDS: { value: FeedbackKind; label: string }[] = [
    { value: 'bug', label: 'Bug' },
    { value: 'featureRequest', label: 'Feature request' },
    { value: 'general', label: 'General' },
  ];

  const COPY: Record<FeedbackKind, { label: string; placeholder: string }> = {
    bug: {
      label: 'What went wrong?',
      placeholder: 'Describe what happened, what you expected, and steps to reproduce…',
    },
    featureRequest: {
      label: 'What would you like to see?',
      placeholder: 'Describe the feature and how it would help you…',
    },
    general: { label: 'Your feedback', placeholder: "Tell us what's on your mind…" },
  };

  let kind = $state<FeedbackKind>('general');
  let message = $state('');
  let dialogEl: HTMLDialogElement | null = $state(null);
  let textareaEl: HTMLTextAreaElement | null = $state(null);

  const open = $derived(feedbackOpen());
  const submitting = $derived(feedbackSubmitting());
  const error = $derived(feedbackError());
  const copy = $derived(COPY[kind]);
  const canSend = $derived(message.trim().length > 0 && !submitting);

  // Back and Esc are easy to hit by accident, so the next opening brings the text back.
  let keepText = false;
  backCloses('feedback', () => open, () => {
    keepText = !submitting;
    closeFeedback();
  });

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      // Otherwise a fresh form per opening — a sent report must not linger into the next one.
      if (!keepText) {
        kind = 'general';
        message = '';
      }
      keepText = false;
      dialogEl.showModal();
      queueMicrotask(() => textareaEl?.focus());
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  async function handleSubmit(e: SubmitEvent) {
    e.preventDefault();
    if (!canSend) return;
    await submitFeedback(kind, message);
  }

  /** Esc fires `cancel`; blocking it mid-submit stops Esc bypassing closeFeedback()'s guard. */
  function handleCancel(e: Event) {
    if (submitting) e.preventDefault();
    else keepText = true;
  }
</script>

<dialog bind:this={dialogEl} class="form-sheet" oncancel={handleCancel} onclose={closeFeedback}>
  <form onsubmit={handleSubmit}>
    <h2>Send feedback</h2>
    <div class="body">
      <p class="hint">Report a bug, request a feature, or just tell us what you think.</p>

      <fieldset disabled={submitting}>
        <legend>Type</legend>
        <div class="choices">
          {#each KINDS as k (k.value)}
            <label class="choice">
              <input type="radio" name="feedback-kind" value={k.value} bind:group={kind} />
              {k.label}
            </label>
          {/each}
        </div>
      </fieldset>

      <label class="field">
        <span>{copy.label}</span>
        <textarea
          bind:this={textareaEl}
          bind:value={message}
          rows="5"
          maxlength={FEEDBACK_MAX_LENGTH}
          placeholder={copy.placeholder}
          disabled={submitting}
          required
        ></textarea>
        <span class="counter">{message.length} / {FEEDBACK_MAX_LENGTH}</span>
      </label>

      {#if error}
        <p class="problem" role="alert">{error}</p>
      {/if}

    </div>
    <footer>
      <button type="button" class="b-plain" onclick={closeFeedback} disabled={submitting}>Cancel</button>
      <button type="submit" class="b-now" disabled={!canSend}>{submitting ? 'Sending…' : 'Send feedback'}</button>
    </footer>
  </form>
  <Toasts />
</dialog>

<style>
  fieldset {
    margin: 0;
    padding: 0;
    border: 0;
  }
  fieldset:disabled {
    opacity: 0.5;
  }
  legend {
    padding: 0 0 5px;
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  .choice {
    flex: 1 1 auto;
  }
  textarea {
    min-height: 120px;
  }
  .counter {
    justify-self: end;
  }
  .problem {
    padding: 12px 16px;
    margin: 0;
    color: var(--danger);
  }
</style>
