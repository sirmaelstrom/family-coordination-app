<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // Edit-room sheet (v1.2 — minimal room manager). A bottom sheet to rename a
  // room, change its icon, and set/replace/remove its cover photo. Opened from
  // the Rooms lens drill-in header (real rooms only — never the virtual
  // General group). The full room manager (reorder / delete) is still deferred.
  //
  //  • Photo (council C4 parity with the chore edit-photo flow): if the user
  //    picks a new file we upload it first (POST /api/rooms/{id}/photo →
  //    { photoPath }) then send the returned path in the PUT body. To keep the
  //    existing photo, send the current photoPath unchanged; to remove it, send
  //    null. No file ever goes in the JSON body.
  //
  // A room change is not a chore mutation (no optimistic path), so it runs through
  // boardStore.runBoardWrite(): inside the board's write window, then one board
  // refetch — the dashboard cover / drill hero then render the new photo authoritatively.
  // ───────────────────────────────────────────────────────────────────────
  import { backCloses } from '#lib/shared/back-closes.svelte.ts';
  import type { RoomRollupDto } from '../types';
  import type { RoomUpsertRequest } from '../api';
  import { updateRoom, uploadRoomPhoto } from '../api';
  import { boardStore } from '../state.svelte';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import IconPicker from './IconPicker.svelte';
  import Toasts from '#lib/shared/Toasts.svelte';

  interface Props {
    open: boolean;
    /** The room being edited (a real room — roomId never null). */
    room: RoomRollupDto | null;
    onClose: () => void;
  }

  let { open, room, onClose }: Props = $props();

  // ── Form state ────────────────────────────────────────────────────────────
  let name = $state('');
  let roomIcon = $state<string>('🧹');
  let existingPhotoPath = $state<string | null>(null);
  let newPhotoFile = $state<File | null>(null);
  /** Set true to drop the existing photo (sends photoPath null). */
  let removePhoto = $state(false);
  let localError = $state<string | null>(null);
  let submitting = $state(false);

  let dialogEl: HTMLDialogElement | null = $state(null);
  let nameInput: HTMLInputElement | null = $state(null);

  // Local object-URL preview of a freshly-picked file (revoked on change/close).
  let previewUrl = $derived(newPhotoFile ? URL.createObjectURL(newPhotoFile) : null);

  function roomToForm(r: RoomRollupDto): void {
    name = r.name;
    roomIcon = r.icon || '🧹';
    existingPhotoPath = r.photoPath;
    newPhotoFile = null;
    removePhoto = false;
    localError = null;
  }

  backCloses('edit-room', () => open, () => onClose());

  $effect(() => {
    if (!dialogEl) return;
    if (open && room && !dialogEl.open) {
      roomToForm(room);
      dialogEl.showModal();
      queueMicrotask(() => nameInput?.focus());
    } else if (!open && dialogEl.open) {
      dialogEl.close();
    }
  });

  // Revoke the object URL when the picked file changes or the sheet unmounts.
  $effect(() => {
    const url = previewUrl;
    return () => {
      if (url) URL.revokeObjectURL(url);
    };
  });

  function onPhotoChange(e: Event) {
    const input = e.currentTarget as HTMLInputElement;
    newPhotoFile = input.files && input.files.length > 0 ? input.files[0] : null;
    if (newPhotoFile) removePhoto = false;
  }

  async function handleSubmit(e: SubmitEvent) {
    e.preventDefault();
    if (submitting || !room || room.roomId === null) return;
    const trimmed = name.trim();
    if (!trimmed) {
      localError = 'Give the room a name.';
      return;
    }
    localError = null;
    submitting = true;
    const roomId = room.roomId;

    try {
      // Resolve the photo: remove → null; new file → upload then use the path;
      // otherwise keep what's there. A failed upload keeps the existing photo.
      let resolvedPhotoPath: string | null = existingPhotoPath;
      if (removePhoto) {
        resolvedPhotoPath = null;
      } else if (newPhotoFile) {
        try {
          const uploadResult = await uploadRoomPhoto(roomId, newPhotoFile);
          resolvedPhotoPath = uploadResult.photoPath;
        } catch {
          showToast({ message: 'Photo upload failed — saving other changes.', kind: 'info' });
          resolvedPhotoPath = existingPhotoPath;
        }
      }

      const body: RoomUpsertRequest = {
        name: trimmed,
        icon: roomIcon,
        photoPath: resolvedPhotoPath,
      };
      // In the board's write window; the board refetches afterwards so the dashboard cover / drill hero
      // reflect the change.
      await boardStore.runBoardWrite(() => updateRoom(roomId, body));
      showToast({ message: 'Room updated.', kind: 'success' });
      onClose();
    } catch {
      localError = "Couldn't save the room — try again.";
    } finally {
      submitting = false;
    }
  }
</script>

<dialog bind:this={dialogEl} onclose={onClose} class="form-sheet">
  <form method="dialog" onsubmit={handleSubmit}>
    <header>
      <h2>Edit room</h2>
    </header>

    <div class="body">
      <label class="field">
        <span>Room name</span>
        <input
          bind:this={nameInput}
          type="text"
          bind:value={name}
          required
          autocomplete="off"
          placeholder="e.g. Kitchen"
        />
      </label>

      <fieldset class="field">
        <legend>Icon</legend>
        <IconPicker value={roomIcon} onSelect={(i) => (roomIcon = i)} label="Room icon" />
      </fieldset>

      <fieldset class="field">
        <legend>Cover photo (optional)</legend>
        {#if previewUrl}
          <img class="cover" src={previewUrl} alt="New cover preview" />
          <span class="hint">{newPhotoFile?.name} (will replace the current photo)</span>
        {:else if existingPhotoPath && !removePhoto}
          <img class="cover" src={existingPhotoPath} alt="Current cover" />
          <span class="hint">Pick a new file to replace it.</span>
        {:else if removePhoto}
          <span class="hint">The cover photo will be removed.</span>
        {/if}
        <input type="file" accept="image/*" onchange={onPhotoChange} />
        {#if existingPhotoPath && !newPhotoFile}
          <button
            type="button"
            class="b-text danger"
            onclick={() => (removePhoto = !removePhoto)}
          >
            {removePhoto ? 'Keep current photo' : 'Remove photo'}
          </button>
        {/if}
      </fieldset>

      {#if localError}
        <p class="problem" role="alert">{localError}</p>
      {/if}
    </div>

    <footer>
      <button type="button" class="b-plain" onclick={onClose} disabled={submitting}>
        Cancel
      </button>
      <button type="submit" class="b-now" disabled={submitting || !name.trim()}>
        {submitting ? 'Saving…' : 'Save changes'}
      </button>
    </footer>
  </form>
  <Toasts />
</dialog>

<style>
  .cover {
    display: block;
    width: 100%;
    max-height: 200px;
    object-fit: cover;
    border-radius: 6px;
  }
  .danger {
    justify-self: start;
  }
</style>
