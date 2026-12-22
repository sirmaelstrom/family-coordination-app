import { describe, expect, it } from 'vitest';
import { crossWeek } from './weekRange.ts';

describe('crossWeek', () => {
  it('allows a range inside one Monday–Sunday week', () => {
    expect(crossWeek('2027-03-08', '2027-03-14')).toBeNull();
    expect(crossWeek('2027-03-05', '2027-03-07')).toBeNull();
    expect(crossWeek('2027-03-07', '2027-03-07')).toBeNull();
  });

  it('flags Friday to Monday with the first valid split and the exact second list', () => {
    const r = crossWeek('2027-03-05', '2027-03-08')!;
    expect(r.firstEnd).toBe('2027-03-07');
    expect(r.weeks).toBe(2);
    expect(r.message).toContain('Generate Fri 2027-03-05 to Sun 2027-03-07 first');
    expect(r.message).toContain('then a second list for Mon 2027-03-08.');
  });

  it('flags a Sunday start that runs into Monday', () => {
    const r = crossWeek('2027-03-07', '2027-03-08')!;
    expect(r.firstEnd).toBe('2027-03-07');
    expect(r.message).toContain('Generate Sun 2027-03-07 first, then a second list for Mon 2027-03-08.');
  });

  it('names both ends when the second list runs for several days', () => {
    expect(crossWeek('2027-03-05', '2027-03-10')!.message).toContain('then a second list for Mon 2027-03-08 to Wed 2027-03-10.');
  });

  it('never suggests a second range that itself crosses a week', () => {
    const r = crossWeek('2027-03-05', '2027-03-15')!;
    expect(r.weeks).toBe(3);
    expect(r.firstEnd).toBe('2027-03-07');
    expect(r.message).toContain('one list for each of the 2 later Monday–Sunday weeks, starting Mon 2027-03-08');
    expect(r.message).not.toContain('2027-03-15');
  });

  it('ignores incomplete or reversed ranges (the dialog handles those)', () => {
    expect(crossWeek('', '2027-03-08')).toBeNull();
    expect(crossWeek('2027-03-08', '2027-03-05')).toBeNull();
  });

  it('counts weeks across a US DST change without drift', () => {
    expect(crossWeek('2027-03-12', '2027-03-15')?.firstEnd).toBe('2027-03-14');
  });
});
