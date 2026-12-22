import { describe, expect, it } from 'vitest';
import { clearCheckedPrompt, clearedNotice } from './clearChecked.ts';

describe('Clear Checked wording', () => {
  it('asks about one item in the singular', () => {
    expect(clearCheckedPrompt(1)).toBe('Remove the 1 item checked now? Items checked or changed after this opened are kept.');
  });

  it('asks about several items in the plural', () => {
    expect(clearCheckedPrompt(3)).toBe('Remove the 3 items checked now? Items checked or changed after this opened are kept.');
  });

  it('says so when nothing is checked', () => {
    expect(clearCheckedPrompt(0)).toBe('Nothing is checked right now, so nothing will be removed.');
  });

  it('counts what was cleared', () => {
    expect([0, 1, 2].map(clearedNotice)).toEqual(['Cleared 0 checked items', 'Cleared 1 checked item', 'Cleared 2 checked items']);
  });
});
