import { describe, expect, it } from 'vitest';
import { nextAddAttempt, openAddAttempt } from './addRequest';

let n = 0;
const ids = () => `id-${++n}`;
const milk = { name: 'Milk', quantity: 1, unit: null, category: 'Dairy' };

describe('add dialog request id', () => {
  it('keeps one id for every retry of the same submission', () => {
    let a = openAddAttempt(ids);
    a = nextAddAttempt(a, 1, milk, ids);
    const first = a.requestId;
    a = nextAddAttempt(a, 1, { ...milk }, ids);
    a = nextAddAttempt(a, 1, { ...milk }, ids);
    expect(a.requestId).toBe(first);
  });

  it('a new dialog gets a new id, so a second real Milk is its own row', () => {
    const a = nextAddAttempt(openAddAttempt(ids), 1, milk, ids);
    const b = nextAddAttempt(openAddAttempt(ids), 1, milk, ids);
    expect(a.requestId).not.toBe(b.requestId);
  });

  it('an edit in the still-open dialog is a new submission with a new id, so it is never refused or dropped', () => {
    let a = nextAddAttempt(openAddAttempt(ids), 1, milk, ids);
    const first = a.requestId;
    a = nextAddAttempt(a, 1, { ...milk, quantity: 2 }, ids);
    expect(a.requestId).not.toBe(first);
    const second = a.requestId;
    a = nextAddAttempt(a, 1, { ...milk, quantity: 2 }, ids);
    expect(a.requestId).toBe(second);
  });

  it('the same item sent to another list is a new submission: the page can switch lists under an open dialog', () => {
    const a = nextAddAttempt(openAddAttempt(ids), 1, milk, ids);
    const b = nextAddAttempt(a, 2, { ...milk }, ids);
    expect(b.requestId).not.toBe(a.requestId);
    expect(nextAddAttempt(b, 2, { ...milk }, ids).requestId).toBe(b.requestId);
  });
});
