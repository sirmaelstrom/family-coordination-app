import { Later } from '#lib/shared/later.svelte.ts';

// A phone opens on one day, so its page comes without the desktop's wall and without the week's rows, which bring the
// drag library with them. Kept here, not in the page, so coming back to the plan draws at once.
export const wall = new Later(() => import('./components/WeekWall.svelte'));
export const rows = new Later(() => import('./components/WeekRows.svelte'));
