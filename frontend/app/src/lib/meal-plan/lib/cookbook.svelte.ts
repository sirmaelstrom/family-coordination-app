// What the plan and the picker know about the household's recipes: all of them, the favourites, when each was last
// on the plan, and what is in the ones that have no photo (their card lists it). Loaded once, refreshed on return.

import { SvelteMap } from 'svelte/reactivity';
import { getRecipe, listRecipes, toggleFavorite } from '#lib/recipes/lib/api.ts';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import type { RecipeListItemDto } from '#lib/recipes/lib/types.ts';
import { getBoard } from './api';
import { addWeeks } from './dates';
import type { MealPlanBoardDto } from './types';

/** "Lately": how many weeks back a dish still counts as just eaten. */
const WEEKS_BACK = 3;
/** Stepping through weeks doesn't read the recipes again until they are this old. */
const FRESH_MS = 60_000;
/** A menu card has room for this many ingredients. */
const ON_A_CARD = 16;

class Cookbook {
  recipes = $state.raw<RecipeListItemDto[]>([]);
  favoriteIds = $state.raw<ReadonlySet<number>>(new Set());
  lastEaten = $state.raw<ReadonlyMap<number, string>>(new Map());
  ready = $state(false);
  error = $state<string | null>(null);
  loading = $state(false);
  #loads = 0;
  #contents = new SvelteMap<number, string[]>();
  #asked = new Set<number>();
  #readAt = 0;
  #weeks = new Map<string, Promise<MealPlanBoardDto>>();

  /** A week that is over: read once. */
  #week(monday: string): Promise<MealPlanBoardDto> {
    const read = this.#weeks.get(monday) ?? getBoard(monday);
    this.#weeks.set(monday, read);
    read.catch(() => this.#weeks.delete(monday));
    return read;
  }

  async load(monday: string): Promise<void> {
    this.#loads++;
    this.loading = true;
    try {
      const [boards] = await Promise.all([
        Promise.all(Array.from({ length: WEEKS_BACK }, (_, i) => this.#week(addWeeks(monday, -i - 1)))),
        Date.now() - this.#readAt > FRESH_MS ? this.loadRecipes() : null,
      ]);
      const eaten = new Map<number, string>();
      for (const entry of boards.flatMap((b) => b.entries)) {
        const id = entry.recipe?.recipeId;
        if (id != null && (eaten.get(id) ?? '') < entry.date) eaten.set(id, entry.date);
      }
      this.lastEaten = eaten;
      this.error = null;
      this.ready = true;
    } catch (e) {
      console.warn('Failed to load the recipes:', e);
      this.error = "Couldn't load recipes right now.";
    } finally {
      this.loading = --this.#loads > 0;
    }
  }

  async loadRecipes(): Promise<void> {
    const book = await listRecipes('');
    this.recipes = book.recipes;
    this.favoriteIds = new Set(book.favoriteRecipeIds);
    this.#readAt = Date.now();
  }

  async toggleFavorite(recipeId: number): Promise<void> {
    const before = this.favoriteIds;
    const mark = (on: boolean): void => {
      const next = new Set(before);
      if (on) next.add(recipeId);
      else next.delete(recipeId);
      this.favoriteIds = next;
    };
    mark(!before.has(recipeId));
    try {
      mark((await toggleFavorite(recipeId)).isFavorite);
    } catch {
      this.favoriteIds = before;
      showToast({ message: "Couldn't update that favorite right now.", kind: 'error' });
    }
  }

  /** What is in a dish, for its menu card: the full list once `fetchContents` has it, else the first three. */
  contents(recipeId: number): string[] {
    return this.#contents.get(recipeId) ?? this.recipes.find((r) => r.recipeId === recipeId)?.ingredientPreview ?? [];
  }

  /** Read the whole ingredient list of the dishes that will be drawn as cards. Failing just leaves the short one. */
  fetchContents(recipeIds: number[]): void {
    for (const id of recipeIds) {
      if (this.#asked.has(id)) continue;
      this.#asked.add(id);
      getRecipe(id).then(
        (r) => this.#contents.set(id, r.ingredients.slice(0, ON_A_CARD).map((i) => i.name.split(',')[0])),
        () => this.#asked.delete(id),
      );
    }
  }
}

export const cookbook = new Cookbook();
