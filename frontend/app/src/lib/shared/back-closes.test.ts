import { describe, expect, it, vi } from 'vitest';

vi.mock('$app/navigation', () => ({ beforeNavigate: vi.fn(), goto: vi.fn() }));
vi.mock('$app/state', () => ({ page: { state: {} } }));

import { nextPhase } from './back-closes.svelte.ts';

const OPEN = true;
const MARKED = true;

describe('nextPhase', () => {
  it('opening adds a history step, once', () => {
    expect(nextPhase('closed', OPEN, !MARKED)).toEqual(['opening', 'add']);
    expect(nextPhase('opening', OPEN, !MARKED)).toEqual(['opening']);
    expect(nextPhase('opening', OPEN, MARKED)).toEqual(['open']);
  });

  it('Back closes the sheet', () => {
    expect(nextPhase('open', OPEN, !MARKED)).toEqual(['closed', 'close']);
  });

  it('closing any other way removes the step, so the next Back is not spent on it', () => {
    expect(nextPhase('open', !OPEN, MARKED)).toEqual(['leaving', 'remove']);
    expect(nextPhase('leaving', !OPEN, MARKED)).toEqual(['leaving']);
    expect(nextPhase('leaving', !OPEN, !MARKED)).toEqual(['closed']);
  });

  it('a sheet closed before its step was added still has the step removed', () => {
    expect(nextPhase('opening', !OPEN, !MARKED)).toEqual(['opening']);
    expect(nextPhase('opening', !OPEN, MARKED)).toEqual(['leaving', 'remove']);
  });

  it('a sheet reopened while its old step is going gets a new one', () => {
    expect(nextPhase('leaving', OPEN, MARKED)).toEqual(['leaving']);
    expect(nextPhase('leaving', OPEN, !MARKED)).toEqual(['opening', 'add']);
  });

  it('a step without its sheet (Forward, or a reload) is stepped over', () => {
    expect(nextPhase('closed', !OPEN, MARKED)).toEqual(['leaving', 'remove']);
  });
});
