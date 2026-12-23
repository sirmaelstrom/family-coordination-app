// What the Today page shows beyond the dashboard's counts: the dishes with their photos, the next few
// dinners, the chores by name, and what is on the list. Read through the same endpoints as the pages they
// come from; when one can't be read, the page falls back to the counts and names in the dashboard itself.
import { getBoard as getChores } from '#lib/chores/lib/api.ts';
import type { ChoreBoardDto } from '#lib/chores/lib/types.ts';
import { getBoard as getPlan } from '#lib/meal-plan/lib/api.ts';
import { addDays, addWeeks, mondayOf } from '#lib/meal-plan/lib/dates.ts';
import type { MealPlanEntryDto } from '#lib/meal-plan/lib/types.ts';
import { getList, listLists } from '#lib/shopping-list/lib/api.ts';
import type { ShoppingListDto, ShoppingListSummaryDto } from '#lib/shopping-list/lib/types.ts';
import { Resource } from '#lib/data/resource.svelte.ts';

/** Dinners shown after tonight's. */
export const DINNERS_AHEAD = 5;

class Kitchen {
  meals = $state.raw<MealPlanEntryDto[] | null>(null);
  chores = $state.raw<ChoreBoardDto | null>(null);
  lists = $state.raw<ShoppingListSummaryDto[] | null>(null);
  /** The list the shopping page opens on. */
  topList = $state.raw<ShoppingListDto | null>(null);

  #plan = new Resource<MealPlanEntryDto[]>({
    fetch: async () => {
      const monday = mondayOf(this.#today);
      const spills = addDays(this.#today, DINNERS_AHEAD) >= addWeeks(monday, 1);
      const boards = await Promise.all([getPlan(monday), ...(spills ? [getPlan(addWeeks(monday, 1))] : [])]);
      return boards.flatMap((b) => b.entries);
    },
    commit: (entries) => (this.meals = entries),
  });
  #chores = new Resource<ChoreBoardDto>({ fetch: () => getChores(), commit: (b) => (this.chores = b) });
  #lists = new Resource<{ lists: ShoppingListSummaryDto[]; top: ShoppingListDto | null }>({
    fetch: async () => {
      const lists = await listLists();
      return { lists, top: lists[0] ? await getList(lists[0].id) : null };
    },
    commit: ({ lists, top }) => {
      this.lists = lists;
      this.topList = top;
    },
  });
  #today = '';

  async load(today: string): Promise<void> {
    this.#today = today;
    await Promise.all([this.#plan.load(), this.#chores.load(), this.#lists.load()]);
  }
}

export const kitchen = new Kitchen();
