// The edit sheet's form as plain data, and how it moves onto a newer copy of the chore after a 409.
import type { ChoreDto, EffortTier } from './types';

export type Cadence = 'once' | 'everyN' | 'days';

export interface EditForm {
  name: string;
  description: string;
  choreIcon: string;
  roomIds: number[];
  effort: EffortTier;
  ownerUserId: number | null;
  assignTo: number | null;
  assignedUserIds: number[];
  requiredCount: number;
  existingPhotoPath: string | null;
  cadence: Cadence;
  intervalDays: string;
  selectedDays: string[];
  /** "YYYY-MM-DD" or '' — passed through, never parsed. */
  dueDate: string;
  nextDueDate: string;
}

/** Tolerant of spacing and casing in the server's weekday CSV ("monday, thursday"). */
function parseDaysOfWeek(csv: string | null): string[] {
  return (csv ?? '')
    .split(',')
    .map((s) => s.trim().toLowerCase())
    .filter(Boolean);
}

export function choreToForm(c: ChoreDto): EditForm {
  return {
    name: c.name,
    description: c.description ?? '',
    choreIcon: c.icon ?? '',
    roomIds: [...(c.roomIds ?? [])],
    effort: c.effortTier,
    ownerUserId: c.ownerUserId ?? null,
    // A pile chore reads as "Up for grabs" (null).
    assignTo: c.assignmentKind !== 'none' ? (c.assigneeUserId ?? null) : null,
    assignedUserIds: c.roster.map((m) => m.userId),
    requiredCount: c.requiredCount ?? 1,
    existingPhotoPath: c.photoPath,
    cadence: c.recurrenceMode === 'OneOff' ? 'once' : c.recurrenceMode === 'Flexible' ? 'everyN' : 'days',
    intervalDays: c.recurrenceMode === 'Flexible' && c.intervalDays != null ? String(c.intervalDays) : '3',
    selectedDays: c.recurrenceMode === 'Fixed' ? parseDaysOfWeek(c.daysOfWeek) : [],
    // Filled for every cadence, so it survives switching away from "Just once" and back.
    dueDate: c.anchorDate ?? '',
    // Only an ACTIVE floor: the server refuses a past one, so an expired floor must not be re-sent.
    nextDueDate: c.isSnoozed ? (c.snoozedUntil ?? '') : '',
  };
}

/** Fields that only make sense together move together. */
const GROUPS: { label: string; keys: (keyof EditForm)[] }[] = [
  { label: 'the name', keys: ['name'] },
  { label: 'the description', keys: ['description'] },
  { label: 'the icon', keys: ['choreIcon'] },
  { label: 'the rooms', keys: ['roomIds'] },
  { label: 'the effort', keys: ['effort'] },
  { label: 'the minder', keys: ['ownerUserId'] },
  { label: 'who does it', keys: ['assignTo', 'assignedUserIds', 'requiredCount'] },
  { label: 'the photo', keys: ['existingPhotoPath'] },
  { label: 'how often', keys: ['cadence', 'intervalDays', 'selectedDays'] },
  { label: 'the due date', keys: ['dueDate'] },
  { label: 'the next due date', keys: ['nextDueDate'] },
];

const print = (form: EditForm, keys: (keyof EditForm)[]): string =>
  JSON.stringify(
    keys.map((k) => {
      const v = form[k];
      return Array.isArray(v) ? [...v].sort() : v;
    }),
  );

/**
 * Keep what this person changed and take the newer chore's value for everything else, so saving again
 * never undoes a change they didn't see. `clashes` names what BOTH people changed.
 */
export function rebaseForm(base: EditForm, mine: EditForm, fresh: EditForm): { form: EditForm; clashes: string[] } {
  const form: EditForm = { ...fresh };
  const clashes: string[] = [];
  for (const { label, keys } of GROUPS) {
    const [was, now, theirs] = [base, mine, fresh].map((f) => print(f, keys));
    if (now === was) continue;
    Object.assign(form, Object.fromEntries(keys.map((k) => [k, mine[k]])));
    if (theirs !== was && theirs !== now) {
      const text = keys.length === 1 && (keys[0] === 'name' || keys[0] === 'description') ? fresh[keys[0]] : '';
      clashes.push(text ? `${label} (“${text}”)` : label);
    }
  }
  return { form, clashes };
}

export function conflictNotice(clashes: string[]): string {
  const kept = 'Someone else changed this chore while you were editing. Your changes are still here.';
  return clashes.length === 0
    ? `${kept} Save again to keep them.`
    : `${kept} They also changed ${clashes.join(', ')}. Saving again replaces that with yours.`;
}
