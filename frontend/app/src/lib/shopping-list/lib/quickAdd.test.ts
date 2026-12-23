import { describe, expect, it } from 'vitest';
import type { MutationOutcome } from '#lib/data/resource.svelte.ts';
import type { AddAttempt, UnsettledAdd } from './addRequest';
import { QuickAdd, type AddValue } from './quickAdd';

/** A shop that answers as told, and keeps what it was sent. */
function setup(answers: MutationOutcome[]) {
  let n = 0;
  const sent: { name: string; id: string }[] = [];
  const state = { shown: 1 as number | null, unsettled: null as UnsettledAdd | null, reading: (w: string) => w };
  const box = new QuickAdd({
    read: async (words): Promise<AddValue> => ({ name: state.reading(words), quantity: null, unit: null, category: 'Other' }),
    send: async (value, attempt: AddAttempt) => {
      sent.push({ name: value.name, id: attempt.requestId });
      const outcome = answers.shift() ?? 'ok';
      state.unsettled = outcome === 'failed' ? { ...attempt, listId: 1, mark: 0 } : outcome === 'ok' ? null : state.unsettled;
      return outcome;
    },
    shown: () => state.shown,
    unsettled: () => state.unsettled,
    newId: () => `id-${++n}`,
  });
  return { box, sent, state };
}

describe('adding from the box', () => {
  it('gives each item its own id, two of the same included', async () => {
    const { box, sent } = setup([]);
    expect(await box.add(1, ['milk', 'milk'])).toEqual([]);
    expect(new Set(sent.map((s) => s.id)).size).toBe(2);
  });

  it('writes nothing when another list is opened while the words are being read', async () => {
    const { box, sent, state } = setup([]);
    state.reading = (w) => {
      state.shown = 2;
      return w;
    };
    expect(await box.add(1, ['milk', 'eggs'])).toEqual(['milk', 'eggs']);
    expect(sent).toEqual([]);
  });

  it('stops at the first one that fails and hands back the words still to add', async () => {
    const { box, sent } = setup(['ok', 'failed']);
    expect(await box.add(1, ['eggs', 'milk', 'bread'])).toEqual(['milk', 'bread']);
    expect(sent.map((s) => s.name)).toEqual(['eggs', 'milk']);
  });

  it('sends the same id for the same words again, also once the list has been refreshed under them', async () => {
    const { box, sent, state } = setup(['failed', 'failed', 'ok']);
    await box.add(1, ['milk']);
    await box.add(1, ['milk']);
    state.unsettled = null;
    box.edited('milk, eggs');
    expect(await box.add(1, ['milk', 'eggs'])).toEqual([]);
    expect(sent.map((s) => s.id)).toEqual(['id-1', 'id-1', 'id-1', 'id-2']);
  });

  it('sends the same value on a retry, though the words could now be read better', async () => {
    const { box, sent, state } = setup(['failed']);
    await box.add(1, ['2 lb apples']);
    state.reading = () => 'apples';
    await box.add(1, ['2 lb apples']);
    expect(sent).toEqual([
      { name: '2 lb apples', id: 'id-1' },
      { name: '2 lb apples', id: 'id-1' },
    ]);
  });

  it('treats changed words as a new item', async () => {
    const { box, sent } = setup(['failed']);
    await box.add(1, ['milk']);
    await box.add(1, ['oat milk']);
    expect(sent[1].id).not.toBe(sent[0].id);
  });

  it('forgets a failed item once it is out of the box and the list has answered for it', async () => {
    const { box, sent, state } = setup(['failed']);
    await box.add(1, ['milk']);
    box.edited('');
    state.unsettled = null;
    box.edited('m');
    await box.add(1, ['milk']);
    expect(sent[1].id).not.toBe(sent[0].id);
  });

  it('keeps the id while nobody knows whether the first one landed, even retyped', async () => {
    const { box, sent } = setup(['failed']);
    await box.add(1, ['milk']);
    box.edited('');
    await box.add(1, ['milk']);
    expect(sent[1].id).toBe(sent[0].id);
  });

  it('sends nothing to another list than the one it was typed for', async () => {
    const { box, sent, state } = setup([]);
    state.shown = 2;
    expect(await box.add(1, ['milk'])).toEqual(['milk']);
    expect(sent).toEqual([]);
  });

  it('hands back an item the server refused outright, and lets go of one it says is already settled', async () => {
    const { box } = setup(['rejected', 'conflict']);
    expect(await box.add(1, ['milk'])).toEqual(['milk']);
    expect(await box.add(1, ['milk'])).toEqual([]);
  });
});
