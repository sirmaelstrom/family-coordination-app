import { describe, expect, it } from 'vitest';
import { choreToForm, conflictNotice, rebaseForm } from './edit-form';
import type { ChoreDto } from './types';

// Two people on one chore: what the second one typed survives, and so does what the first one saved.

function chore(over: Partial<ChoreDto> = {}): ChoreDto {
  return {
    id: 1,
    name: 'Clean the gutters',
    icon: '',
    description: null,
    roomIds: [10],
    recurrenceMode: 'Flexible',
    intervalDays: 7,
    daysOfWeek: null,
    anchorDate: null,
    dueState: 'dueToday',
    colorTier: 'due',
    nextDueAt: null,
    nextDueOn: null,
    snoozedUntil: null,
    isSnoozed: false,
    isClaimStale: false,
    effortTier: 'Standard',
    effortPoints: 2,
    ownerUserId: null,
    assigneeUserId: null,
    assignmentKind: 'none',
    claimedAt: null,
    lastCompletedAt: null,
    photoPath: null,
    version: 7,
    requiredCount: 1,
    completedCount: 0,
    roster: [],
    subtasks: [],
    ...over,
  } satisfies ChoreDto;
}

const before = choreToForm(chore());

describe('rebaseForm', () => {
  it('keeps typed directions when someone claims the chore, and does not take it off them', () => {
    const mine = { ...before, description: 'Ladder is behind the shed.' };
    const { form, clashes } = rebaseForm(before, mine, choreToForm(chore({ assigneeUserId: 2, assignmentKind: 'claimed' })));

    expect(form.description).toBe('Ladder is behind the shed.');
    expect(form.assignTo).toBe(2);
    expect(clashes).toEqual([]);
  });

  it("takes the other person's new name when only the effort was changed here", () => {
    const { form, clashes } = rebaseForm(before, { ...before, effort: 'BigJob' }, choreToForm(chore({ name: 'Gutters, back only' })));

    expect(form).toMatchObject({ name: 'Gutters, back only', effort: 'BigJob' });
    expect(clashes).toEqual([]);
  });

  it('keeps a snooze someone set while the days were being changed', () => {
    const fresh = choreToForm(chore({ isSnoozed: true, snoozedUntil: '2026-12-29' }));
    const { form } = rebaseForm(before, { ...before, cadence: 'days', selectedDays: ['monday'] }, fresh);

    expect(form).toMatchObject({ cadence: 'days', selectedDays: ['monday'], nextDueDate: '2026-12-29' });
  });

  it('says what both people changed, with the text that saving would replace', () => {
    const { form, clashes } = rebaseForm(before, { ...before, name: 'Gutters!' }, choreToForm(chore({ name: 'Gutters, back only' })));

    expect(form.name).toBe('Gutters!');
    expect(conflictNotice(clashes)).toContain('the name (“Gutters, back only”). Saving again replaces that with yours.');
  });

  it('is not a clash when both made the same change, or only the order differs', () => {
    const base = choreToForm(chore({ roomIds: [10, 11] }));
    const same = rebaseForm(before, { ...before, effort: 'Quick' }, choreToForm(chore({ effortTier: 'Quick' })));
    const reordered = rebaseForm(base, { ...base, roomIds: [11, 10] }, choreToForm(chore({ roomIds: [10] })));

    expect(same.clashes).toEqual([]);
    expect(reordered.form.roomIds).toEqual([10]);
  });
});
