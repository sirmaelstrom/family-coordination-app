import { goto } from '$app/navigation';
import { resolve } from '$app/paths';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import { generateFromMealPlan } from '#lib/shopping-list/lib/api.ts';
import { addDays, mondayOf } from './dates';
import { planner } from './planner.svelte';

/**
 * Make a shopping list from the week on screen and open it. This week's list starts today: nobody shops for a
 * dinner that has been eaten. What was just changed on the plan is saved first, so the list has it.
 */
export async function makeList(monday: string, today: string): Promise<void> {
  if (planner.listing) return;
  planner.listing = true;
  try {
    await planner.settled();
    const list = await generateFromMealPlan({
      startDate: monday === mondayOf(today) ? today : monday,
      endDate: addDays(monday, 6),
    });
    showToast({ message: `Generated with ${list.itemCount} items`, kind: 'success' });
    await goto(resolve('/shopping-list/[listId]', { listId: String(list.id) }));
  } catch {
    showToast({ message: "Couldn't make the shopping list right now. Try again.", kind: 'error' });
  }
  planner.listing = false;
}
