import { describe, expect, it } from 'vitest';
import { nextDueToSave, onceSnoozeToSave } from './dates';

describe('onceSnoozeToSave', () => {
  const chore = { recurrenceMode: 'Fixed', anchorDate: null, isSnoozed: false, snoozedUntil: '2026-06-12' };

  it('drops a run-out snooze when a repeating chore becomes "Just once" with no date', () => {
    expect(onceSnoozeToSave(chore, '')).toBeNull();
  });
  it('keeps a running snooze through that change', () => {
    expect(onceSnoozeToSave({ ...chore, isSnoozed: true }, '')).toBe('2026-06-12');
  });
  it('keeps the snooze of a chore that was already "Just once", unless a new due date is picked', () => {
    const once = { ...chore, recurrenceMode: 'OneOff', anchorDate: '2026-06-10' };
    expect(onceSnoozeToSave(once, '2026-06-10')).toBe('2026-06-12');
    expect(onceSnoozeToSave(once, '2026-06-20')).toBeNull();
  });
});

describe('nextDueToSave', () => {
  it('keeps a snooze that has run out when the field is left blank', () => {
    expect(nextDueToSave({ isSnoozed: false, snoozedUntil: '2026-06-12' }, '')).toBe('2026-06-12');
  });
  it('clears a running snooze when the field is emptied', () => {
    expect(nextDueToSave({ isSnoozed: true, snoozedUntil: '2026-06-12' }, '')).toBeNull();
  });
  it('sends a newly picked date', () => {
    expect(nextDueToSave({ isSnoozed: false, snoozedUntil: null }, '2026-06-20')).toBe('2026-06-20');
  });
});
