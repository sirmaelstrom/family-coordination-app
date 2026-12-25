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
import { ApiError, createRecipe, deleteDraft, getCategories, getDraft, saveDraft } from './api';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { RecipeDraftData, RecipeFullDto, SaveDraftRequest } from './types';

describe('recipeEditStore new-recipe create add-once', () => {
  beforeEach(async () => {
    vi.resetAllMocks();
    vi.mocked(getCategories).mockResolvedValue([]);
    vi.mocked(getDraft).mockResolvedValue(null);
    vi.mocked(deleteDraft).mockResolvedValue(undefined);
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

describe('recipeEditStore new-recipe draft keeps the save that may have landed', () => {
  /** The draft the server would hand back for what the store last stored. */
  function storedDraft(): RecipeDraftData {
    const calls = vi.mocked(saveDraft).mock.calls;
    const { recipeId: _recipeId, ...body } = calls[calls.length - 1][0] as SaveDraftRequest;
    return body;
  }

  async function lostAnswer(): Promise<string> {
    vi.mocked(createRecipe).mockRejectedValueOnce(new TypeError('Failed to fetch'));
    await recipeEditStore.save();
    return vi.mocked(createRecipe).mock.calls[0][0].requestId!;
  }

  beforeEach(async () => {
    vi.resetAllMocks();
    vi.mocked(getCategories).mockResolvedValue([]);
    vi.mocked(getDraft).mockResolvedValue(null);
    vi.mocked(deleteDraft).mockResolvedValue(undefined);
    vi.mocked(saveDraft).mockResolvedValue(undefined);
    await recipeEditStore.load(null);
    recipeEditStore.form.name = 'Lentil Soup';
    recipeEditStore.form.instructions = 'Simmer 30 minutes.';
  });

  it('a lost answer stores the request id and what was sent with the draft', async () => {
    const sentId = await lostAnswer();
    expect(storedDraft().addAttempt?.requestId).toBe(sentId);
    expect(JSON.parse(storedDraft().addAttempt!.sent)).toMatchObject({ name: 'Lentil Soup', instructions: 'Simmer 30 minutes.' });
  });

  it('leaving, coming back to the draft and saving sends the same request id', async () => {
    const sentId = await lostAnswer();
    vi.mocked(getDraft).mockResolvedValueOnce(storedDraft());
    await recipeEditStore.load(null);
    vi.mocked(createRecipe).mockResolvedValueOnce({ recipeId: 20, name: 'Lentil Soup' } as RecipeFullDto);
    await recipeEditStore.save();
    expect(vi.mocked(createRecipe).mock.calls[1][0].requestId).toBe(sentId);
  });

  it('a restored draft edited before saving sends a new request id', async () => {
    const sentId = await lostAnswer();
    vi.mocked(getDraft).mockResolvedValueOnce(storedDraft());
    await recipeEditStore.load(null);
    recipeEditStore.form.servings = 6;
    vi.mocked(createRecipe).mockResolvedValueOnce({ recipeId: 21, name: 'Lentil Soup' } as RecipeFullDto);
    await recipeEditStore.save();
    const retry = vi.mocked(createRecipe).mock.calls[1][0];
    expect(retry.requestId).not.toBe(sentId);
    expect(retry.servings).toBe(6);
  });

  it('discarding that draft starts a new request id for the same recipe typed again', async () => {
    const sentId = await lostAnswer();
    vi.mocked(getDraft).mockResolvedValueOnce(storedDraft());
    await recipeEditStore.load(null);
    await recipeEditStore.discardDraft();
    recipeEditStore.form.name = 'Lentil Soup';
    recipeEditStore.form.instructions = 'Simmer 30 minutes.';
    vi.mocked(createRecipe).mockResolvedValueOnce({ recipeId: 22, name: 'Lentil Soup' } as RecipeFullDto);
    await recipeEditStore.save();
    expect(vi.mocked(createRecipe).mock.calls[1][0].requestId).not.toBe(sentId);
  });

  it('a draft from before any save carries no request id', async () => {
    recipeEditStore.onEdit();
    recipeEditStore.teardown(); // sends the waiting autosave now
    await new Promise((r) => setTimeout(r, 0));
    expect(storedDraft().addAttempt).toBeNull();
  });

  it('an edit draft never carries a request id', async () => {
    vi.mocked(getDraft).mockResolvedValueOnce({ ...storedDraftFor('Soup'), baseVersion: 3 });
    await recipeEditStore.load(12);
    recipeEditStore.form.name = 'Soup, thicker';
    recipeEditStore.onEdit();
    recipeEditStore.teardown(); // sends the waiting autosave now
    await new Promise((r) => setTimeout(r, 0));
    expect(storedDraft().addAttempt).toBeNull();
  });
});

function storedDraftFor(name: string): RecipeDraftData {
  return {
    name,
    description: null,
    instructions: null,
    imagePath: null,
    sourceUrl: null,
    servings: 2,
    prepTimeMinutes: null,
    cookTimeMinutes: null,
    ingredients: [],
    recipeType: 'main',
    baseVersion: null,
    addAttempt: { requestId: 'req-not-for-an-edit', sent: '{}' },
  };
}
