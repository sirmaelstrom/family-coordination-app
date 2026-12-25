import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

// A new recipe's save whose answer is lost while the connection stays down: every request fails, the draft save
// included, and the person leaves, reloads or cancels before it is back. Each "page" is a fresh module load, so
// nothing survives in memory; only what the browser keeps does.
const api = vi.hoisted(() => ({
  getRecipe: vi.fn(),
  getDraft: vi.fn(),
  saveDraft: vi.fn(),
  deleteDraft: vi.fn(),
  createRecipe: vi.fn(),
  updateRecipe: vi.fn(),
  deleteRecipe: vi.fn(),
  uploadImage: vi.fn(),
  getCategories: vi.fn(),
}));
vi.mock('./api', async () => {
  const { ApiError } = await vi.importActual<typeof import('#lib/api/client.ts')>('#lib/api/client.ts');
  return { ApiError, ...api };
});
vi.mock('$app/paths', () => ({ resolve: (id: string) => id }));
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import type { RecipeDraftData, RecipeFullDto } from './types';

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

let storage: MemoryStorage;
const offline = () => new TypeError('Failed to fetch');
const saved = (recipeId: number) => ({ recipeId, name: 'Lentil Soup' }) as RecipeFullDto;

/** Open the new-recipe page as `userId`, as a reload would: a fresh store, whatever draft the server holds. */
async function openNewRecipe(userId = 1, draft: RecipeDraftData | null = null) {
  vi.resetModules();
  api.getDraft.mockResolvedValueOnce(draft);
  const { recipeEditStore } = await import('./recipeEditStore.svelte');
  recipeEditStore.init({ userId, recipeId: null } as Parameters<typeof recipeEditStore.init>[0]);
  await recipeEditStore.load(null);
  return recipeEditStore;
}

async function typeSoup(userId = 1) {
  const store = await openNewRecipe(userId);
  store.form.name = 'Lentil Soup';
  store.form.instructions = 'Simmer 30 minutes.';
  return store;
}

const sentIds = () => api.createRecipe.mock.calls.map((c) => c[0].requestId as string);

describe('a new recipe saved during an outage is saved once', () => {
  beforeEach(() => {
    vi.resetAllMocks();
    storage = new MemoryStorage();
    vi.stubGlobal('localStorage', storage);
    vi.stubGlobal('window', { location: { assign: vi.fn() } });
    api.getCategories.mockResolvedValue([]);
    api.deleteDraft.mockResolvedValue(undefined);
    api.saveDraft.mockRejectedValue(offline()); // the draft cannot be stored either
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    delete (globalThis as { localStorage?: unknown }).localStorage;
  });

  it('lost answer, Cancel, come back and Create the same recipe: the same request id', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    const first = await typeSoup();
    await first.save();
    first.cancel();

    api.createRecipe.mockResolvedValueOnce(saved(30));
    await (await typeSoup()).save();
    expect(sentIds()).toHaveLength(2);
    expect(sentIds()[1]).toBe(sentIds()[0]);
  });

  it('lost answer, reload with the draft from before the save, Create: the same request id', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    const first = await typeSoup();
    await first.save();

    const draft: RecipeDraftData = {
      name: 'Lentil Soup',
      description: null,
      instructions: 'Simmer 30 minutes.',
      imagePath: null,
      sourceUrl: null,
      servings: 4,
      prepTimeMinutes: null,
      cookTimeMinutes: null,
      ingredients: [],
      recipeType: 'main',
      baseVersion: null,
    } as RecipeDraftData;
    api.createRecipe.mockResolvedValueOnce(saved(31));
    await (await openNewRecipe(1, draft)).save();
    expect(sentIds()[1]).toBe(sentIds()[0]);
  });

  it('Cancel during a slow save, come back, Create: the same request id', async () => {
    api.createRecipe.mockReturnValueOnce(new Promise(() => {})); // never answered on this page
    void (await typeSoup()).save();
    await vi.waitFor(() => expect(api.createRecipe).toHaveBeenCalledTimes(1));

    api.createRecipe.mockResolvedValueOnce(saved(32));
    await (await typeSoup()).save();
    expect(sentIds()[1]).toBe(sentIds()[0]);
  });

  it('an edit after the lost answer is a new request id, and going back to the first is the first again', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    await (await typeSoup()).save();
    const edited = await typeSoup();
    edited.form.servings = 6;
    api.createRecipe.mockRejectedValueOnce(offline());
    await edited.save();
    api.createRecipe.mockResolvedValueOnce(saved(33));
    await (await typeSoup()).save();
    const [first, second, third] = sentIds();
    expect(second).not.toBe(first);
    expect(third).toBe(first);
  });

  it('after a refusal (409) the next save is a new request id, also after a reload', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    await (await typeSoup()).save();
    const again = await typeSoup();
    // The store's own ApiError: each page load is a fresh module graph.
    const { ApiError } = await import('./api');
    api.createRecipe.mockRejectedValueOnce(new ApiError(409, 'This was first sent more than a week ago, so it was not saved again.'));
    await again.save();
    api.createRecipe.mockResolvedValueOnce(saved(34));
    await (await typeSoup()).save();
    const [first, refused, next] = sentIds();
    expect(refused).toBe(first);
    expect(next).not.toBe(first);
  });

  it('the same recipe again after a success is a new recipe', async () => {
    api.createRecipe.mockResolvedValueOnce(saved(35));
    await (await typeSoup()).save();
    api.createRecipe.mockResolvedValueOnce(saved(36));
    await (await typeSoup()).save();
    expect(sentIds()[1]).not.toBe(sentIds()[0]);
  });

  it('discarding the draft starts a new request id for the same recipe typed again', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    await (await typeSoup()).save();
    const back = await typeSoup();
    await back.discardDraft();
    back.form.name = 'Lentil Soup';
    back.form.instructions = 'Simmer 30 minutes.';
    api.createRecipe.mockResolvedValueOnce(saved(37));
    await back.save();
    expect(sentIds()[1]).not.toBe(sentIds()[0]);
  });

  it('discarding one recipe keeps another tab’s waiting save', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    await (await typeSoup()).save();
    const other = await openNewRecipe();
    other.form.name = 'Bean Chili';
    api.createRecipe.mockRejectedValueOnce(offline());
    await other.save();

    await (await typeSoup()).discardDraft();

    const chiliAgain = await openNewRecipe();
    chiliAgain.form.name = 'Bean Chili';
    api.createRecipe.mockResolvedValueOnce(saved(41));
    await chiliAgain.save();
    const [, chili, chiliRetry] = sentIds();
    expect(chiliRetry).toBe(chili);
  });

  it('another person signed in on the same device never sends the first one’s request id', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    await (await typeSoup(1)).save();
    api.createRecipe.mockResolvedValueOnce(saved(38));
    await (await typeSoup(2)).save();
    expect(sentIds()[1]).not.toBe(sentIds()[0]);
  });

  it('two tabs: each lost recipe keeps its own request id', async () => {
    api.createRecipe.mockRejectedValueOnce(offline());
    await (await typeSoup()).save();
    const other = await openNewRecipe();
    other.form.name = 'Bean Chili';
    api.createRecipe.mockRejectedValueOnce(offline());
    await other.save();
    api.createRecipe.mockResolvedValueOnce(saved(39));
    await (await typeSoup()).save();
    const [soup, chili, soupAgain] = sentIds();
    expect(chili).not.toBe(soup);
    expect(soupAgain).toBe(soup);
  });

  it.each([
    ['holds junk', () => storage.setItem('fca:recipe-adds:1', '{not json')],
    ['holds the wrong shape', () => storage.setItem('fca:recipe-adds:1', JSON.stringify([{ requestId: 1 }]))],
    [
      'is full',
      () => {
        storage.setItem = () => {
          throw new DOMException('quota', 'QuotaExceededError');
        };
      },
    ],
    [
      'is blocked',
      () => {
        Object.defineProperty(globalThis, 'localStorage', {
          configurable: true,
          get() {
            throw new DOMException('denied', 'SecurityError');
          },
        });
      },
    ],
  ])('storage that %s never stops a save, and a retry on the page keeps its id', async (_what, spoil) => {
    spoil();
    const store = await typeSoup();
    api.createRecipe.mockRejectedValueOnce(offline());
    await store.save();
    api.createRecipe.mockResolvedValueOnce(saved(40));
    await store.save();
    expect(sentIds()).toHaveLength(2);
    expect(sentIds()[0]).toMatch(/^[A-Za-z0-9._:-]{8,100}$/);
    expect(sentIds()[1]).toBe(sentIds()[0]);
  });
});
