import { describe, expect, it } from 'vitest';
import { PendingAdds } from './pendingAdds';

class MemoryStorage {
  items = new Map<string, string>();
  getItem(key: string): string | null {
    return this.items.get(key) ?? null;
  }
  setItem(key: string, value: string): void {
    this.items.set(key, String(value));
  }
  removeItem(key: string): void {
    this.items.delete(key);
  }
}

const HOUR = 3_600_000;
const soup = { name: 'Lentil Soup', servings: 4 };
const chili = { name: 'Bean Chili', servings: 6 };

function ids() {
  let n = 0;
  return () => `req-${++n}-0000000`;
}

describe('PendingAdds', () => {
  it('forgets a waiting save after 24 hours, so the same recipe typed again later is a new one', () => {
    const storage = new MemoryStorage();
    let now = Date.UTC(2026, 11, 1, 12);
    const newId = ids();
    const first = new PendingAdds(() => storage as unknown as Storage, () => now).idFor(1, soup, newId);

    now += 23 * HOUR;
    expect(new PendingAdds(() => storage as unknown as Storage, () => now).idFor(1, soup, newId)).toBe(first);

    now += 2 * HOUR; // 25 hours after it was first sent
    expect(new PendingAdds(() => storage as unknown as Storage, () => now).idFor(1, soup, newId)).not.toBe(first);
  });

  it('counts a kept save with no usable time as expired', () => {
    const storage = new MemoryStorage();
    storage.setItem('fca:recipe-adds:1', JSON.stringify([{ requestId: 'req-old-0000000', sent: JSON.stringify(soup) }]));
    const adds = new PendingAdds(() => storage as unknown as Storage, () => Date.UTC(2026, 11, 1));
    expect(adds.idFor(1, soup, ids())).not.toBe('req-old-0000000');
  });

  it('when storage is full, an answered save is still removed, so a reload does not bring its id back', () => {
    const storage = new MemoryStorage();
    let calls = 0;
    const setItem = storage.setItem.bind(storage);
    storage.setItem = (key, value) => {
      if (++calls > 1) throw new DOMException('quota', 'QuotaExceededError'); // full after the first write
      setItem(key, value);
    };
    const newId = ids();
    const page = new PendingAdds(() => storage as unknown as Storage, () => 0);
    const soupId = page.idFor(1, soup, newId); // kept
    const chiliId = page.idFor(1, chili, newId); // storage full: this page keeps it
    expect(page.idFor(1, chili, newId)).toBe(chiliId); // a retry on the page keeps its id
    page.answered(1, soupId); // even the shorter list cannot be written

    const reloaded = new PendingAdds(() => storage as unknown as Storage, () => 0);
    expect(reloaded.idFor(1, soup, newId)).not.toBe(soupId);
  });

  it('forget removes only the save of that body', () => {
    const storage = new MemoryStorage();
    const newId = ids();
    const adds = new PendingAdds(() => storage as unknown as Storage, () => 0);
    const soupId = adds.idFor(1, soup, newId);
    const chiliId = adds.idFor(1, chili, newId);
    adds.forget(1, soup);
    const reloaded = new PendingAdds(() => storage as unknown as Storage, () => 0);
    expect(reloaded.idFor(1, chili, newId)).toBe(chiliId);
    expect(reloaded.idFor(1, soup, newId)).not.toBe(soupId);
  });
});
