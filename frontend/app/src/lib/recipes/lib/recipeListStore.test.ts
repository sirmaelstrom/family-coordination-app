import { beforeEach, describe, expect, it, vi } from 'vitest';

// The first rune-module test in the SPA (quest 5de6a2bd): recipeListStore is a `.svelte.ts`
// module whose fields are $state runes — importing it at all proves the vitest svelte-plugin
// wiring, and the cases below turn the PR #88 race contracts (until now enforced only by
// comments) into executable ones.

// The REAL ApiError (quest 41337b6f): the store's writes are classified by the Resource through the
// client's ApiError getters, so a test double class would read as a network failure.
vi.mock('./api', async () => {
  const { ApiError } = await vi.importActual<typeof import('#lib/api/client.ts')>('#lib/api/client.ts');
  return {
    ApiError,
    listRecipes: vi.fn(),
    listConnectedRecipes: vi.fn(),
    toggleFavorite: vi.fn(),
    getConnections: vi.fn(),
  };
});

vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { recipeListStore } from './recipeListStore.svelte';
import { ApiError, listRecipes, toggleFavorite } from './api';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { RecipeListDto } from './types';

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (err: unknown) => void;
  const promise = new Promise<T>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

function dto(names: string[], favorites: number[] = []): RecipeListDto {
  return {
    recipes: names.map((name, i) => ({
      recipeId: i + 1,
      name,
      recipeType: 'main',
      imagePath: null,
      hasSourceUrl: false,
      createdByName: null,
      createdByPictureUrl: null,
      ingredientPreview: [],
      ingredientCount: 0,
    })),
    favoriteRecipeIds: favorites,
  };
}

describe('recipeListStore load-race contracts', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    // The store is a singleton; reset the state the tests read.
    recipeListStore.recipes = [];
    recipeListStore.favoriteIds = new Set();
    recipeListStore.selectedConnectedId = null;
    recipeListStore.query = '';
  });

  it('a superseded load must not overwrite the newer one', async () => {
    const slow = deferred<RecipeListDto>();
    const fast = deferred<RecipeListDto>();
    vi.mocked(listRecipes).mockReturnValueOnce(slow.promise).mockReturnValueOnce(fast.promise);

    const first = recipeListStore.load();
    const second = recipeListStore.load();

    fast.resolve(dto(['newer']));
    await second;
    slow.resolve(dto(['stale']));
    await first;

    expect(recipeListStore.recipes.map((r) => r.name)).toEqual(['newer']);
  });

  it('toggleFavorite retires an in-flight load before the optimistic write', async () => {
    // The PR #88 contract, verbatim from the store's own comment: a load that started earlier
    // still holds the pre-toggle favorites and must not land afterwards and flip the heart back.
    const inflight = deferred<RecipeListDto>();
    // Fixture change (41337b6f): the retired load is now OWED and re-runs once at settle, so the second
    // GET gets an explicit answer — the post-toggle server truth — instead of a mock returning undefined.
    vi.mocked(listRecipes).mockReturnValueOnce(inflight.promise).mockResolvedValueOnce(dto([], [1]));
    vi.mocked(toggleFavorite).mockResolvedValueOnce({ isFavorite: true });

    const loadPromise = recipeListStore.load();
    await recipeListStore.toggleFavorite(1);
    expect(recipeListStore.favoriteIds.has(1)).toBe(true);

    inflight.resolve(dto(['anything'], [])); // pre-toggle truth: not a favorite
    await loadPromise;

    expect(recipeListStore.favoriteIds.has(1)).toBe(true);
    expect(recipeListStore.recipes).toEqual([]);
    expect(listRecipes).toHaveBeenCalledTimes(2);
    expect(recipeListStore.error).toBeNull();
  });

  // ── 41337b6f: loads are serialized against pending writes ──────────────────────────────

  it('a load requested DURING a pending write is deferred, then runs once at settle (the fca#103 residual)', async () => {
    recipeListStore.recipes = dto(['kept']).recipes;
    recipeListStore.favoriteIds = new Set();
    const post = deferred<{ isFavorite: boolean }>();
    vi.mocked(toggleFavorite).mockReturnValueOnce(post.promise);
    vi.mocked(listRecipes).mockResolvedValueOnce(dto(['kept'], [1]));

    const toggling = recipeListStore.toggleFavorite(1);
    // A liveness tick / search while the POST is pending: before, this GET was dispatched with a
    // current id and could answer with the pre-write list before the POST's response.
    await recipeListStore.load();
    expect(listRecipes).not.toHaveBeenCalled();
    expect(recipeListStore.favoriteIds.has(1)).toBe(true);

    post.resolve({ isFavorite: true });
    await toggling;
    expect(listRecipes).toHaveBeenCalledTimes(1);
    expect(recipeListStore.favoriteIds.has(1)).toBe(true);
  });

  it('a 5xx favorite flips back with an error toast and no refetch; a 409 refetches', async () => {
    recipeListStore.favoriteIds = new Set();
    vi.mocked(toggleFavorite).mockRejectedValueOnce(new ApiError(503, 'down'));
    await recipeListStore.toggleFavorite(1);
    expect(recipeListStore.favoriteIds.has(1)).toBe(false);
    expect(listRecipes).not.toHaveBeenCalled();
    expect(showToast).toHaveBeenLastCalledWith(expect.objectContaining({ kind: 'error' }));

    vi.mocked(toggleFavorite).mockRejectedValueOnce(new ApiError(409, 'stale'));
    vi.mocked(listRecipes).mockResolvedValueOnce(dto(['x'], [1]));
    await recipeListStore.toggleFavorite(1);
    expect(listRecipes).toHaveBeenCalledTimes(1);
    expect(recipeListStore.favoriteIds.has(1)).toBe(true); // server truth after the reconcile
    expect(showToast).toHaveBeenLastCalledWith(expect.objectContaining({ kind: 'info' }));
  });

  it('a second click on the same heart while its POST is pending is skipped', async () => {
    const post = deferred<{ isFavorite: boolean }>();
    vi.mocked(toggleFavorite).mockReturnValueOnce(post.promise);
    const first = recipeListStore.toggleFavorite(1);
    await recipeListStore.toggleFavorite(1);
    expect(toggleFavorite).toHaveBeenCalledTimes(1);
    expect(recipeListStore.favoriteIds.has(1)).toBe(true);
    post.resolve({ isFavorite: true });
    await first;
    expect(recipeListStore.favoriteIds.has(1)).toBe(true);
  });

  it('a superseded load must not surface its error either', async () => {
    const slow = deferred<RecipeListDto>();
    const fast = deferred<RecipeListDto>();
    vi.mocked(listRecipes).mockReturnValueOnce(slow.promise).mockReturnValueOnce(fast.promise);

    const first = recipeListStore.load();
    const second = recipeListStore.load();

    fast.resolve(dto(['fine']));
    await second;
    slow.reject(new Error('network down'));
    await first;

    expect(recipeListStore.error).toBeNull();
    expect(recipeListStore.recipes.map((r) => r.name)).toEqual(['fine']);
  });
});
