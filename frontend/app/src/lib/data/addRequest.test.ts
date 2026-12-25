import { describe, expect, it } from 'vitest';
import { AttemptTracker, nextAttemptFor, openAddAttempt } from './addRequest';

let n = 0;
const ids = () => `req-test-${++n}`;

describe('shared addRequest / AttemptTracker', () => {
  it('keeps one requestId across retries of identical fields', () => {
    const t = new AttemptTracker(ids);
    const first = t.idFor({ name: 'Chili', recipeType: 'main' });
    expect(t.idFor({ name: 'Chili', recipeType: 'main' })).toBe(first);
    expect(t.idFor({ name: 'Chili', recipeType: 'main' })).toBe(first);
  });

  it('counterexample a: changing any field after failure starts a new requestId', () => {
    const t = new AttemptTracker(ids);
    const first = t.idFor({ name: 'Chili', recipeType: 'main', servings: 4 });
    const edited = t.idFor({ name: 'Chili', recipeType: 'main', servings: 6 });
    expect(edited).not.toBe(first);
    expect(t.idFor({ name: 'Chili', recipeType: 'main', servings: 6 })).toBe(edited);
  });

  it('counterexample b: reset after success gives a second deliberate identical submission a new requestId', () => {
    const t = new AttemptTracker(ids);
    const first = t.idFor({ name: 'Chili', recipeType: 'main' });
    t.reset();
    const second = t.idFor({ name: 'Chili', recipeType: 'main' });
    expect(second).not.toBe(first);
  });

  it('nextAttemptFor matches openAddAttempt cleanly', () => {
    let a = openAddAttempt(ids);
    a = nextAttemptFor(a, { name: 'Vacuum' }, ids);
    const id = a.requestId;
    expect(nextAttemptFor(a, { name: 'Vacuum' }, ids).requestId).toBe(id);
    expect(nextAttemptFor(a, { name: 'Vacuum', effortTier: 'BigJob' }, ids).requestId).not.toBe(id);
  });
});
