<script lang="ts">
  // Reject-with-reason dialog (parity RejectReasonDialog.razor). The reason is
  // OPTIONAL (R-C7) — submitting with an empty box is allowed (the server does
  // not 400). MaxLength 500, mirroring the MudTextField.
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    requestorName: string;
    householdName: string;
    onCancel: () => void;
    onConfirm: (reason: string) => void;
  }

  let { open, requestorName, householdName, onCancel, onConfirm }: Props = $props();

  let dialogEl: HTMLDialogElement | null = $state(null);
  let reason = $state('');

  backCloses('reject-request', () => open, () => onCancel());

  $effect(() => {
    if (!dialogEl) return;
    if (open && !dialogEl.open) {
      reason = ''; // fresh each time it opens
      dialogEl.showModal();
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  function submit() {
    onConfirm(reason.trim());
  }
</script>

<dialog bind:this={dialogEl} onclose={onCancel} class="sh-dialog">
  {#if open}
    <form
      onsubmit={(e) => {
        e.preventDefault();
        submit();
      }}
    >
      <h2>Reject Request</h2>
      <p>Reject household request “<strong>{householdName}</strong>” from <strong>{requestorName}</strong>?</p>
      <label class="field">
        <span>Reason (optional)</span>
        <textarea rows="3" maxlength="500" placeholder="Why is this request being rejected?" bind:value={reason}></textarea>
      </label>
      <div class="ends">
        <button type="button" class="b-plain" onclick={onCancel}>Cancel</button>
        <button type="submit" class="b-danger">Reject</button>
      </div>
    </form>
  {/if}
  <Toasts />
</dialog>
