// Dishes found by what is in them. The server says which recipes hold the typed words somewhere; which ingredient it
// is comes from the three names each listed recipe carries, or from the recipe itself, read once.

import { getRecipe, listRecipes } from '#lib/recipes/lib/api.ts';
import type { RecipeListItemDto } from '#lib/recipes/lib/types.ts';
import { cookbook } from './cookbook.svelte';

export interface IngredientMatch {
  recipe: RecipeListItemDto;
  /** As the recipe writes it. */
  ingredient: string;
}

const SHORTEST = 2;
/** The typing has paused. */
const PAUSE_MS = 300;
const AT_ONCE = 4;
/** A third of what one person may ask the server a minute (RateLimiting:ApiPerMinute): the plan itself needs the rest. */
const REQUESTS_A_MINUTE = 40;
const MINUTE_MS = 60_000;

const wait = (ms: number): Promise<void> => new Promise((done) => setTimeout(done, ms));

class ByIngredient {
  /** In the order they were found, so nothing moves under a finger. */
  matches = $state.raw<IngredientMatch[]>([]);
  looking = $state(false);
  /** Some recipes could not be read, so there may be more. */
  failed = $state(false);
  /** Every ingredient of the recipes read so far, until the cookbook is read again. */
  #names = new Map<number, string[]>();
  #reading = new Map<number, Promise<void>>();
  #book: RecipeListItemDto[] | null = null;
  #askedAt: number[] = [];
  #turn = 0;

  /** Look for `typed` in the dishes given, instead of what was being looked for. No words: stop looking. */
  async look(typed: string, dishes: RecipeListItemDto[]): Promise<void> {
    const turn = ++this.#turn;
    const over = (): boolean => turn !== this.#turn;
    const term = typed.trim().toLowerCase().replace(/\s+/g, ' ');
    if (this.#book !== cookbook.recipes) {
      this.#book = cookbook.recipes;
      this.#names.clear();
      this.#reading.clear();
    }
    this.matches = [];
    this.failed = false;
    this.looking = term.length >= SHORTEST && dishes.length > 0;
    if (!this.looking) return;
    this.#match(term, dishes);
    try {
      const unread = (r: RecipeListItemDto): boolean => this.#namesOf(r).length < r.ingredientCount;
      const open = (r: RecipeListItemDto): boolean => unread(r) && !this.matches.some((m) => m.recipe === r);
      await wait(PAUSE_MS);
      if (over()) return;
      let left = dishes.filter(open);
      if (left.length) {
        await this.#roomFor(() => 1);
        if (over()) return;
        this.#askedAt.push(Date.now());
        const holding = new Set((await listRecipes(term)).recipes.map((r) => r.recipeId));
        if (over()) return;
        left = left.filter((r) => holding.has(r.recipeId));
      }
      while (left.length) {
        const some = left.slice(0, AT_ONCE);
        left = left.slice(AT_ONCE);
        await this.#roomFor(() => some.filter((r) => !this.#names.has(r.recipeId) && !this.#reading.has(r.recipeId)).length);
        if (over()) return;
        const read = await Promise.allSettled(some.map((r) => this.#read(r.recipeId)));
        if (over()) return;
        this.#match(term, dishes);
        const lost = read.filter((r) => r.status === 'rejected');
        if (lost.length) this.failed = true;
        if (lost.length === some.length) break;
      }
    } catch (e) {
      if (over()) return;
      console.warn('Failed to look for an ingredient:', e);
      this.failed = true;
    }
    this.#match(term, dishes); // with what an earlier look has read meanwhile
    this.looking = false;
  }

  /** Adds the dishes now known to have it. */
  #match(term: string, dishes: RecipeListItemDto[]): void {
    const has = new Set(this.matches.map((m) => m.recipe));
    const more = dishes.flatMap((recipe) => {
      const ingredient = has.has(recipe) ? undefined : this.#namesOf(recipe).find((name) => name.toLowerCase().includes(term));
      return ingredient ? [{ recipe, ingredient }] : [];
    });
    if (more.length) this.matches = [...this.matches, ...more];
  }

  #namesOf(recipe: RecipeListItemDto): string[] {
    return this.#names.get(recipe.recipeId) ?? recipe.ingredientPreview;
  }

  #read(recipeId: number): Promise<void> {
    if (this.#names.has(recipeId)) return Promise.resolve();
    const already = this.#reading.get(recipeId);
    if (already) return already;
    const book = this.#book;
    this.#askedAt.push(Date.now());
    const read = getRecipe(recipeId)
      .then(({ ingredients }) => {
        if (book === this.#book) this.#names.set(recipeId, ingredients.map((i) => i.name));
      })
      .finally(() => {
        if (book === this.#book) this.#reading.delete(recipeId);
      });
    this.#reading.set(recipeId, read);
    return read;
  }

  /** Waits until `count` more requests keep to the number a minute allows. */
  async #roomFor(count: () => number): Promise<void> {
    for (let more; (more = count()); ) {
      this.#askedAt = this.#askedAt.filter((at) => Date.now() - at < MINUTE_MS);
      const over = this.#askedAt.length + more - REQUESTS_A_MINUTE;
      if (over <= 0) return;
      await wait(this.#askedAt[over - 1] + MINUTE_MS - Date.now());
    }
  }
}

export const byIngredient = new ByIngredient();
