// What is due now, for the navigation: tonight's dinner, how much is left to buy, chores that are due. The bar
// shows these in place of icons. Read-only, refreshed while the app is open; a page that already holds a fresher
// number hands it over.

import { untrack } from 'svelte';
import { getDashboard } from '#lib/dashboard/lib/api.ts';
import { getBoard } from '#lib/meal-plan/lib/api.ts';
import { mainDish, dishName } from '#lib/meal-plan/lib/dinner.ts';
import { mondayOf, todayStr } from '#lib/meal-plan/lib/dates.ts';
import type { MealPlanBoardDto } from '#lib/meal-plan/lib/types.ts';
import { listLists } from '#lib/shopping-list/lib/api.ts';

export interface Tonight {
  name: string;
  imagePath: string | null;
  seed: number;
}

interface Kept {
  at: number;
  day: string;
  tonight: Tonight | null | undefined;
  toBuy: number | null;
  choresDue: number | null;
}

/** How long a page load can go on what the last page knew. */
const FRESH_MS = 60_000;

class Pulse {
  /** undefined until known; null when nothing is planned. */
  tonight = $state<Tonight | null | undefined>(undefined);
  /** Items left on the list the Shopping link opens. */
  toBuy = $state<number | null>(null);
  choresDue = $state<number | null>(null);
  #at = 0;
  /** One person's numbers are never shown to the next one to sign in. */
  #key = '';

  /** The app opened, or was reloaded. */
  start(userId: number): void {
    this.#key = `pulse:${userId}`;
    try {
      const kept = JSON.parse(sessionStorage.getItem(this.#key) ?? 'null') as Kept | null;
      if (kept && kept.day === todayStr() && Date.now() - kept.at < FRESH_MS) {
        [this.tonight, this.toBuy, this.choresDue, this.#at] = [kept.tonight, kept.toBuy, kept.choresDue, kept.at];
        return;
      }
    } catch {
      // Nothing usable kept: ask.
    }
    void this.refresh();
  }

  async refresh(): Promise<void> {
    const answers = await Promise.allSettled([
      getBoard(mondayOf(todayStr())).then((board) => this.sawBoard(board)),
      this.#readToBuy(),
      this.#readChores(),
    ]);
    if (answers.every((a) => a.status === 'fulfilled')) this.#at = Date.now();
    this.#keep();
  }

  /** Someone moved on from a page: read again only what they can have changed there and nobody handed over. */
  async leave(from: string): Promise<void> {
    try {
      if (from.startsWith('/chores')) await this.#readChores();
      else if (from.startsWith('/recipes')) await this.#readToBuy();
      this.#keep();
    } catch {
      // The next refresh gets it.
    }
  }

  sawBoard(board: MealPlanBoardDto): void {
    const today = todayStr();
    if (board.weekStartDate !== mondayOf(today)) return;
    const main = mainDish(board.entries.filter((e) => e.date === today && e.mealType === 'dinner'));
    this.tonight = main && {
      name: dishName(main),
      imagePath: main.recipe?.imagePath ?? null,
      seed: main.recipe?.recipeId ?? 0,
    };
    this.#keep();
  }

  sawList(left: number): void {
    this.toBuy = left;
    this.#keep();
  }

  async #readToBuy(): Promise<void> {
    this.toBuy = (await listLists())[0]?.uncheckedCount ?? 0;
  }

  async #readChores(): Promise<void> {
    const { chores } = await getDashboard();
    this.choresDue = chores.overdue + chores.dueToday;
  }

  #keep(): void {
    if (!this.#key || !this.#at) return;
    // Untracked: pages hand their numbers over from effects, which must not wait on these.
    const { tonight, toBuy, choresDue } = untrack(() => ({ tonight: this.tonight, toBuy: this.toBuy, choresDue: this.choresDue }));
    try {
      sessionStorage.setItem(this.#key, JSON.stringify({ at: this.#at, day: todayStr(), tonight, toBuy, choresDue } satisfies Kept));
    } catch {
      // No storage: the next page load asks again.
    }
  }
}

export const pulse = new Pulse();
