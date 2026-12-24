import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('#lib/recipes/lib/api.ts', () => ({ getRecipe: vi.fn(), listRecipes: vi.fn(), toggleFavorite: vi.fn() }));
vi.mock('./api', () => ({ getBoard: vi.fn() }));
vi.mock('#lib/shared/toast-store.svelte.ts', () => ({ showToast: vi.fn() }));

import { getRecipe, listRecipes } from '#lib/recipes/lib/api.ts';
import type { RecipeFullDto, RecipeListDto, RecipeListItemDto } from '#lib/recipes/lib/types.ts';
import { byIngredient } from './by-ingredient.svelte';
import { cookbook } from './cookbook.svelte';

/** What each made-up dish is made of. The list carries the first three, as the server's does. */
const kitchen = new Map<number, string[]>();
const dish = (recipeId: number, ...ingredients: string[]): RecipeListItemDto => {
  kitchen.set(recipeId, ingredients);
  return {
    recipeId,
    name: `Dish ${recipeId}`,
    recipeType: 'main',
    imagePath: null,
    hasSourceUrl: false,
    createdByName: null,
    createdByPictureUrl: null,
    ingredientPreview: ingredients.slice(0, 3),
    ingredientCount: ingredients.length,
  };
};
const answer = (ids: number[]): RecipeListDto => ({
  recipes: cookbook.recipes.filter((r) => ids.includes(r.recipeId)),
  favoriteRecipeIds: [],
});
const found = () => byIngredient.matches.map((m) => `${m.recipe.recipeId} ${m.ingredient}`);
const read = () => vi.mocked(getRecipe).mock.calls.map(([id]) => id);

const SOUP = () => dish(1, 'Potatoes', 'Butter', 'Stock', 'Leeks');
const TART = () => dish(2, 'Leek, sliced', 'Eggs', 'Cream');
const STEW = () => dish(3, 'Beef', 'Carrots', 'Stock', 'Thyme');

let clock = Date.now();
beforeEach(() => {
  vi.useFakeTimers({ now: (clock += 3_600_000) });
  vi.clearAllMocks();
  kitchen.clear();
  vi.mocked(listRecipes).mockImplementation(async (q) =>
    answer([...kitchen].filter(([, names]) => names.some((n) => n.toLowerCase().includes(q))).map(([id]) => id)),
  );
  vi.mocked(getRecipe).mockImplementation(
    async (id) => ({ recipeId: id, ingredients: kitchen.get(id)!.map((name) => ({ name })) }) as unknown as RecipeFullDto,
  );
});
afterEach(async () => {
  await byIngredient.look('', []);
  vi.useRealTimers();
});

describe('dishes found by an ingredient', () => {
  it('names the ingredient as the recipe writes it, wherever it is in the list', async () => {
    cookbook.recipes = [SOUP(), TART(), STEW()];
    void byIngredient.look(' LEEK ', cookbook.recipes);
    expect([found(), byIngredient.looking]).toEqual([['2 Leek, sliced'], true]);
    await vi.runAllTimersAsync();
    expect([found(), byIngredient.looking]).toEqual([['2 Leek, sliced', '1 Leeks'], false]);
    expect(read()).toEqual([1]);
  });

  it('leaves out a recipe that only mentions the word elsewhere', async () => {
    cookbook.recipes = [SOUP(), STEW()];
    vi.mocked(listRecipes).mockResolvedValue(answer([1, 3]));
    void byIngredient.look('leek', cookbook.recipes);
    await vi.runAllTimersAsync();
    expect(found()).toEqual(['1 Leeks']);
  });

  it('reads a recipe once, and again after the cookbook was', async () => {
    cookbook.recipes = [SOUP()];
    for (const typed of ['leek', 'leeks', 'leek']) {
      void byIngredient.look(typed, cookbook.recipes);
      await vi.runAllTimersAsync();
      expect(found()).toEqual(['1 Leeks']);
    }
    expect(read()).toEqual([1]);
    cookbook.recipes = [dish(1, 'Potatoes', 'Butter', 'Stock', 'Leek greens')];
    void byIngredient.look('leek', cookbook.recipes);
    await vi.runAllTimersAsync();
    expect(found()).toEqual(['1 Leek greens']);
  });

  it('asks when the typing pauses, and drops the answer to an earlier word', async () => {
    cookbook.recipes = [SOUP(), STEW()];
    void byIngredient.look('th', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(200);
    void byIngredient.look('thyme', cookbook.recipes);
    await vi.runAllTimersAsync();
    expect(vi.mocked(listRecipes).mock.calls).toEqual([['thyme']]);
    let late = (_: RecipeListDto): void => {};
    vi.mocked(listRecipes).mockImplementationOnce(() => new Promise((done) => (late = done)));
    void byIngredient.look('leek', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(300);
    void byIngredient.look('', cookbook.recipes);
    late(answer([1]));
    await vi.runAllTimersAsync();
    expect([found(), byIngredient.looking]).toEqual([[], false]);
  });

  it('finds a dish whose reading was still under way when more was typed', async () => {
    cookbook.recipes = [SOUP()];
    let arrive = (): void => {};
    const soup = { recipeId: 1, ingredients: kitchen.get(1)!.map((name) => ({ name })) } as unknown as RecipeFullDto;
    vi.mocked(getRecipe).mockImplementationOnce(() => new Promise((done) => (arrive = () => done(soup))));
    void byIngredient.look('le', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(300);
    void byIngredient.look('leek', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(100);
    arrive();
    await vi.runAllTimersAsync();
    expect([found(), byIngredient.looking]).toEqual([['1 Leeks'], false]);
    expect(read()).toEqual([1]);
  });

  it('finds a dish an earlier word had read, though the search for the next one failed', async () => {
    vi.spyOn(console, 'warn').mockImplementationOnce(() => {});
    cookbook.recipes = [SOUP()];
    let arrive = (): void => {};
    const soup = { recipeId: 1, ingredients: kitchen.get(1)!.map((name) => ({ name })) } as unknown as RecipeFullDto;
    vi.mocked(getRecipe).mockImplementationOnce(() => new Promise((done) => (arrive = () => done(soup))));
    void byIngredient.look('le', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(300);
    let refuse = (_: Error): void => {};
    vi.mocked(listRecipes).mockImplementationOnce(() => new Promise((_, no) => (refuse = no)));
    void byIngredient.look('leek', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(300);
    arrive();
    await vi.advanceTimersByTimeAsync(0);
    refuse(new TypeError('Failed to fetch'));
    await vi.runAllTimersAsync();
    expect([found(), byIngredient.looking, byIngredient.failed]).toEqual([['1 Leeks'], false, true]);
  });

  it('counts a reading that several words wait for once', async () => {
    cookbook.recipes = [1, 2, 3, 4].map((id) => dish(id, 'Rice', 'Stock', 'Peas', 'Leeks'));
    const arrive: (() => void)[] = [];
    const server = vi.mocked(getRecipe).getMockImplementation()!;
    vi.mocked(getRecipe).mockImplementation((id) => new Promise((done) => arrive.push(() => done(server(id)))));
    for (let i = 0; i < 20; i++) {
      void byIngredient.look(i % 2 ? 'leek' : 'lee', cookbook.recipes);
      await vi.advanceTimersByTimeAsync(400);
    }
    expect(read()).toEqual([1, 2, 3, 4]);
    arrive.forEach((done) => done());
    await vi.advanceTimersByTimeAsync(0);
    expect([found().length, byIngredient.looking]).toEqual([4, false]);
  });

  it('keeps to the minute’s number when a reading it was sharing fails', async () => {
    const at: number[] = [];
    const now = () => void at.push(Date.now());
    const server = vi.mocked(getRecipe).getMockImplementation()!;
    let refuse = (_: Error): void => {};
    vi.mocked(getRecipe).mockImplementation((id) => (now(), server(id)));
    vi.mocked(getRecipe).mockImplementationOnce(() => (now(), new Promise((_, no) => (refuse = no))));
    const list = vi.mocked(listRecipes).getMockImplementation()!;
    vi.mocked(listRecipes).mockImplementation((q) => (now(), list(q)));
    const one = [dish(1, 'Rice', 'Stock', 'Peas', 'Leeks')];
    cookbook.recipes = [...one, ...[2, 3, 4].map((id) => dish(id, 'Rice', 'Stock', 'Peas', 'Leeks'))];
    void byIngredient.look('leek', one);
    await vi.advanceTimersByTimeAsync(300);
    for (let i = 0; i < 37; i++) {
      void byIngredient.look('zz', cookbook.recipes);
      await vi.advanceTimersByTimeAsync(400);
    }
    expect(at).toHaveLength(39);
    void byIngredient.look('leek', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(400);
    refuse(new TypeError('Failed to fetch'));
    await vi.runAllTimersAsync();
    expect(found()).toHaveLength(4);
    for (const start of at) expect(at.filter((t) => t >= start && t < start + 60_000).length).toBeLessThanOrEqual(40);
  });

  it('does not wait for room to read what has been read meanwhile', async () => {
    cookbook.recipes = [SOUP()];
    let arrive = (): void => {};
    const soup = { recipeId: 1, ingredients: kitchen.get(1)!.map((name) => ({ name })) } as unknown as RecipeFullDto;
    vi.mocked(getRecipe).mockImplementationOnce(() => new Promise((done) => (arrive = () => done(soup))));
    void byIngredient.look('leek', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(300);
    for (let i = 0; i < 37; i++) {
      void byIngredient.look('zz', cookbook.recipes);
      await vi.advanceTimersByTimeAsync(400);
    }
    let answerList = (): void => {};
    vi.mocked(listRecipes).mockImplementationOnce(() => new Promise((done) => (answerList = () => done(answer([1])))));
    void byIngredient.look('leeks', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(300);
    arrive();
    await vi.advanceTimersByTimeAsync(0);
    answerList();
    await vi.advanceTimersByTimeAsync(0);
    expect([found(), byIngredient.looking]).toEqual([['1 Leeks'], false]);
  });

  it('leaves most of a minute’s requests to the rest of the app, and still finds every dish', async () => {
    const requests = () => vi.mocked(listRecipes).mock.calls.length + read().length;
    cookbook.recipes = Array.from({ length: 90 }, (_, i) => dish(i + 1, 'Flour', 'Butter', 'Eggs', 'Salt'));
    for (let i = 0; i < 100; i++) {
      void byIngredient.look(i % 2 ? 'salt' : 'sal', cookbook.recipes);
      await vi.advanceTimersByTimeAsync(400);
    }
    expect(requests()).toBeLessThanOrEqual(40);
    await vi.advanceTimersByTimeAsync(19_000);
    expect(requests()).toBeLessThanOrEqual(40);
    await vi.runAllTimersAsync();
    expect(found()).toHaveLength(90);
    expect(read()).toHaveLength(90);
    vi.mocked(listRecipes).mockClear();
    void byIngredient.look('butter', cookbook.recipes);
    await vi.runAllTimersAsync();
    expect(found()).toHaveLength(90);
    expect(listRecipes).not.toHaveBeenCalled();
  });

  it('stops asking when there is nothing to look for any more', async () => {
    cookbook.recipes = Array.from({ length: 90 }, (_, i) => dish(i + 1, 'Flour', 'Butter', 'Eggs', 'Salt'));
    void byIngredient.look('salt', cookbook.recipes);
    await vi.advanceTimersByTimeAsync(10_000);
    const before = read().length;
    void byIngredient.look('', []);
    await vi.runAllTimersAsync();
    expect([read().length, found(), byIngredient.looking]).toEqual([before, [], false]);
  });

  it('keeps the dishes it could read when one could not be, and says there may be more', async () => {
    cookbook.recipes = [TART(), ...[4, 5, 6, 7, 8].map((id) => dish(id, 'Rice', 'Stock', 'Peas', 'Leeks'))];
    const read = vi.mocked(getRecipe).getMockImplementation()!;
    vi.mocked(getRecipe).mockImplementation((id) => (id === 5 ? Promise.reject(new TypeError('Failed to fetch')) : read(id)));
    void byIngredient.look('leek', cookbook.recipes);
    await vi.runAllTimersAsync();
    expect(found()).toEqual(['2 Leek, sliced', '4 Leeks', '6 Leeks', '7 Leeks', '8 Leeks']);
    expect([byIngredient.looking, byIngredient.failed]).toEqual([false, true]);
  });

  it('says when it could not look, and keeps what it had', async () => {
    vi.spyOn(console, 'warn').mockImplementationOnce(() => {});
    cookbook.recipes = [SOUP(), TART()];
    vi.mocked(listRecipes).mockRejectedValueOnce(new TypeError('Failed to fetch'));
    void byIngredient.look('leek', cookbook.recipes);
    await vi.runAllTimersAsync();
    expect([found(), byIngredient.looking, byIngredient.failed]).toEqual([['2 Leek, sliced'], false, true]);
  });
});
