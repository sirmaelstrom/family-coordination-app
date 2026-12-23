/**
 * Which dish's photo is flying between the plan and its recipe. Only one element on a page may carry the
 * `dish` transition name, so the page that starts the flight says which. `cook` asks the recipe to open on its
 * first step.
 */
export const flight = $state<{ recipeId: number | null; cook: boolean }>({ recipeId: null, cook: false });

/** What the recipe page can draw before its own request answers: the plan already knows the name and photo. */
export const known = new Map<number, { name: string; imagePath: string | null }>();
