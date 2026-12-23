// ─────────────────────────────────────────────────────────────────────────
// Tiny date helpers for the island. The board NEVER does dueness/decay date
// math client-side (MN4) — `dueState`/`colorTier`/`isSnoozed` are all server-
// computed. The one thing the client legitimately needs is a LOWER BOUND for
// the snooze/first-due date pickers, so a user can't pick today/past in a field
// that means "defer to the future". The server is the authority (it rejects a
// non-future floor — ChoresEndpoints.ValidateFloor); this only bounds the picker.
// ─────────────────────────────────────────────────────────────────────────

/**
 * The next-due date an edit of a repeating chore sends. The field is blank once a snooze has run out, but that
 * date still marks the turn it skipped: sending null would bring the skipped turn back as overdue. So a blank
 * field clears only a snooze that is still running.
 */
export function nextDueToSave(
  chore: { isSnoozed: boolean; snoozedUntil: string | null },
  field: string,
): string | null {
  if (field) return field;
  return chore.isSnoozed ? null : chore.snoozedUntil;
}

/**
 * The snooze an edit of a "Just once" chore sends. Its due date is the snooze date when there is one, so a newly
 * picked due date clears it, and so does a run-out snooze left over from when the chore repeated: kept, it would
 * make a chore saved with no date overdue at once.
 */
export function onceSnoozeToSave(
  chore: { recurrenceMode: string; anchorDate: string | null; isSnoozed: boolean; snoozedUntil: string | null },
  dueDate: string,
): string | null {
  if (dueDate !== (chore.anchorDate ?? '')) return null;
  if (chore.recurrenceMode !== 'OneOff' && !chore.isSnoozed) return null;
  return chore.snoozedUntil;
}

/**
 * Local today + 1, formatted "YYYY-MM-DD", for a date input's `min`. Built from
 * LOCAL date PARTS — never `new Date('YYYY-MM-DD')` and never a UTC ISO slice
 * (`toISOString().slice(0,10)`), either of which shifts the day backward in a
 * US timezone. A cross-tz member could still see the household's day boundary
 * differ by one, but the picker bound is advisory only — the server validates.
 */
export function minFloorDate(): string {
  const d = new Date();
  d.setDate(d.getDate() + 1);
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${y}-${m}-${day}`;
}
