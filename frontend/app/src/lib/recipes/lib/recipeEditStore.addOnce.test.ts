import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('./api', async () => {
  const { ApiError } = await vi.importActual<typeof import('#lib/api/client.ts')>('#lib/api/client.ts');
  return {
    ApiError,
    getRecipe: vi.fn(),
    getDraft: vi.fn(),
    saveDraft: vi.fn(),
    deleteDraft: vi.fn(),
    createRecipe: vi.fn(),
    updateRecipe: vi.fn(),
    deleteRecipe: vi.fn(),
    uploadImage: vi.fn(),
    getCategories: vi.fn(),
  };
});
vi.mock('$app/paths', () => ({ resolve: (id: string) => id }));
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { recipeEditStore } from './recipeEditStore.svelte';
import { ApiError, createRecipe, deleteDraft, getCategories, getDraft } from './api';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { RecipeFullDto } from './types';

describe('recipeEditStore new-recipe create add-once', () => {
  beforeEach(async () => {
    vi.resetAllMocks();
    vi.mocked(getCategories).mockResolvedValue([]);
    vi.mocked(getDraft).mockResolvedValue(null);
    vi.mocked(deleteDraft).mockResolvedValue(undefined);
    const items = new Map<string, string>();
    vi.stubGlobal('localStorage', {
      getItem: (k: string) => items.get(k) ?? null,
      setItem: (k: string, v: string) => void items.set(k, v),
      removeItem: (k: string) => void items.delete(k),
    });
    await recipeEditStore.load(null);
    recipeEditStore.form.name = 'Lentil Soup';
    recipeEditStore.form.instructions = 'Simmer 30 minutes.';
  });

  it('lost-answer retry keeps the same requestId', async () => {
    vi.mocked(createRecipe).mockRejectedValueOnce(new TypeError('Failed to fetch'));
    vi.mocked(createRecipe).mockResolvedValueOnce({ recipeId: 10, name: 'Lentil Soup' } as RecipeFullDto);

    await recipeEditStore.save();
    await recipeEditStore.save();

    const calls = vi.mocked(createRecipe).mock.calls;
    expect(calls).toHaveLength(2);
    expect(calls[0][0].requestId).toBeTruthy();
    expect(calls[1][0].requestId).toBe(calls[0][0].requestId);
  });

  it('counterexample a: changing any field after failure sends a new requestId', async () => {
    vi.mocked(createRecipe).mockRejectedValueOnce(new TypeError('Failed to fetch'));
    vi.mocked(createRecipe).mockResolvedValueOnce({ recipeId: 11, name: 'Lentil Soup' } as RecipeFullDto);

    await recipeEditStore.save();
    recipeEditStore.form.servings = 6;
    await recipeEditStore.save();

    const calls = vi.mocked(createRecipe).mock.calls;
    expect(calls).toHaveLength(2);
    expect(calls[1][0].requestId).not.toBe(calls[0][0].requestId);
    expect(calls[1][0].servings).toBe(6);
  });

  it('counterexample b: two deliberate identical submissions get distinct requestIds', async () => {
    vi.mocked(createRecipe).mockResolvedValue({ recipeId: 12, name: 'Lentil Soup' } as RecipeFullDto);

    await recipeEditStore.save();
    await recipeEditStore.load(null);
    recipeEditStore.form.name = 'Lentil Soup';
    recipeEditStore.form.instructions = 'Simmer 30 minutes.';
    await recipeEditStore.save();

    const calls = vi.mocked(createRecipe).mock.calls;
    expect(calls).toHaveLength(2);
    expect(calls[0][0].requestId).toBeTruthy();
    expect(calls[1][0].requestId).toBeTruthy();
    expect(calls[1][0].requestId).not.toBe(calls[0][0].requestId);
  });

  it('counterexample c: 409 on new recipe shows server message and does not open edit conflict diff', async () => {
    const said = 'That recipe was already saved, and has since been deleted. It was not saved again.';
    vi.mocked(createRecipe).mockRejectedValueOnce(new ApiError(409, said));

    await recipeEditStore.save();

    expect(recipeEditStore.conflict).toBe(false);
    expect(recipeEditStore.error).toBe(said);
    expect(vi.mocked(showToast).mock.calls.map((c) => c[0].message)).toContain(said);
  });
});
