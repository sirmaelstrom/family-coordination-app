import { describe, expect, it } from 'vitest';
import { nextAddAttempt, openAddAttempt } from './addRequest';

let n = 0;
const ids = () => `id-${++n}`;
const milk = { name: 'Milk', quantity: 1, unit: null, category: 'Dairy' };

describe('add dialog request id', () => {
  it('keeps one id for every retry of the same submission', () => {
    let a = openAddAttempt(ids);
    a = nextAddAttempt(a, milk, ids);
    const first = a.requestId;
    a = nextAddAttempt(a, { ...milk }, ids);
    a = nextAddAttempt(a, { ...milk }, ids);
    expect(a.requestId).toBe(first);
  });

  it('a new dialog gets a new id, so a second real Milk is its own row', () => {
    const a = nextAddAttempt(openAddAttempt(ids), milk, ids);
    const b = nextAddAttempt(openAddAttempt(ids), milk, ids);
    expect(a.requestId).not.toBe(b.requestId);
  });

  it('an edit in the still-open dialog is a new submission with a new id, so it is never refused or dropped', () => {
    let a = nextAddAttempt(openAddAttempt(ids), milk, ids);
    const first = a.requestId;
    a = nextAddAttempt(a, { ...milk, quantity: 2 }, ids);
    expect(a.requestId).not.toBe(first);
    const second = a.requestId;
    a = nextAddAttempt(a, { ...milk, quantity: 2 }, ids);
    expect(a.requestId).toBe(second);
  });
});
