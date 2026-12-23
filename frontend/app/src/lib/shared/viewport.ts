import { MediaQuery } from 'svelte/reactivity';

/** Wide screens get the top bar; below it the tabs are at the bottom. Keep in step with the 959.98px rules. */
export const wide = new MediaQuery('min-width: 960px');
