import type { DashboardDto, DashboardMealDto, MealType, OldChoreDto, ShellContext } from './types';
import { getDashboard } from './api';
import { deleteChore, keepChore } from '#lib/chores/lib/api.ts';
import { Resource } from '#lib/data/resource.svelte.ts';

/** A meal-type group for the Today's Meals card (preserves the server's MealType ordering). */
export interface MealGroup {
  mealType: MealType;
  meals: DashboardMealDto[];
}

/**
 * The dashboard island store (Svelte-5 rune rule: export the class INSTANCE, never a
 * reassigned `$state`). One aggregate GET, then liveness/refocus reconcile. The only writes are the two
 * answers about an old chore; the Resource orders them against the loads.
 */
export class DashboardStore {
  data = $state<DashboardDto | null>(null);
  loading = $state(true);
  error = $state<string | null>(null);
  currentUserId = $state(0);

  // Load ordering (quest 41337b6f): the Resource drops a superseded response and its error. `loading`
  // keeps its meaning here — true until the first current load settles, never re-raised by polls.
  #resource = new Resource<DashboardDto>({
    fetch: () => getDashboard(),
    commit: (d) => {
      this.data = d;
      this.error = null;
    },
    // Keep the last good data (no blank-out) and surface a calm error.
    onLoadError: (e) => {
      this.error = e instanceof Error ? e.message : 'Failed to load the dashboard.';
    },
    onLoadIdle: () => {
      this.loading = false;
    },
  });

  /** "needs attention" = overdue + due-today (display logic, not a wire field). */
  choreAttention = $derived(this.data ? this.data.chores.overdue + this.data.chores.dueToday : 0);

  /** Shopping progress percent (0 when nothing to buy). */
  shoppingProgress = $derived.by(() => {
    const s = this.data?.shopping;
    if (!s || s.total <= 0) return 0;
    return Math.round((s.checked / s.total) * 100);
  });

  /** Today's meals grouped by type, preserving the server's MealType order (parity: GroupBy(MealType)). */
  mealsByType = $derived.by(() => {
    const groups: MealGroup[] = [];
    for (const meal of this.data?.todaysMeals ?? []) {
      let g = groups.find((x) => x.mealType === meal.mealType);
      if (!g) {
        g = { mealType: meal.mealType, meals: [] };
        groups.push(g);
      }
      g.meals.push(meal);
    }
    return groups;
  });

  init(ctx: ShellContext): void {
    this.currentUserId = ctx.userId;
  }

  /** Load the aggregate. Guarded so an out-of-order (stale) response is ignored. */
  async load(): Promise<void> {
    await this.#resource.load();
  }

  /** Still wanted: Home stops asking about it for a while. */
  keepOldChore(chore: OldChoreDto): Promise<boolean> {
    return this.#answer(chore, () => keepChore(chore.id, chore.version));
  }

  deleteOldChore(chore: OldChoreDto): Promise<boolean> {
    return this.#answer(chore, () => deleteChore(chore.id, chore.version));
  }

  /** The question goes away at once and comes back if the answer didn't reach the server. */
  async #answer(chore: OldChoreDto, call: () => Promise<unknown>): Promise<boolean> {
    const changed = 'That chore changed. Here is how it is now.';
    const outcome = await this.#resource.mutate({
      key: chore.id,
      optimistic: () => {
        const before = this.data;
        if (!before) return;
        this.data = { ...before, oldChores: before.oldChores.filter((c) => c.id !== chore.id) };
        return () => {
          if (this.data) this.data = { ...this.data, oldChores: [chore, ...this.data.oldChores] };
        };
      },
      call,
      reload: 'always',
      messages: { conflict: changed, rejected: changed, failed: 'Could not save your answer. Try again.' },
    });
    return outcome === 'ok';
  }

  /** Liveness tick + error reconcile — just re-load; the Resource drops stale ticks. */
  reconcile(): void {
    void this.load();
  }
}

export const dashboardStore = new DashboardStore();
