// Shared nav model + active-path helper for the shell chrome (TopBar on a desktop, Dock on a phone).
// hrefs are SPA route IDs; callers link with `link(href)`, which adds the base through
// `resolve()` from $app/paths (SvelteKit 3 removed the `base` export).

import { resolve } from '$app/paths';
import type { ResolvedPathname, RouteId, RouteParams } from '$app/types';
import type { IconName } from './Icon.svelte';

/** A route ID with no dynamic segments: `resolve()` needs no params for it. */
export type StaticRouteId = {
  [K in RouteId]: RouteParams<K> extends Record<string, never> ? K : never;
}[RouteId];

/**
 * `resolve()` for a static route held in a union-typed field. resolve's argument type
 * distributes over a union (one tuple per route), so a `StaticRouteId` variable can't be
 * passed to it directly; a literal can. Restricting to static routes keeps the cast honest.
 */
export function link(route: StaticRouteId): ResolvedPathname {
  return (resolve as (route: StaticRouteId) => ResolvedPathname)(route);
}

export interface NavItem {
  href: StaticRouteId;
  label: string;
  icon: IconName;
  match: 'exact' | 'prefix';
}

export interface SettingsItem {
  href: StaticRouteId;
  label: string;
  icon: IconName;
  adminOnly?: boolean;
}

/** What has a clock on it: tonight's dinner, what is left to buy, chores that are due. The bar shows the answer. */
export const timedNav: NavItem[] = [
  { href: '/meal-plan', label: 'Meal plan', icon: 'meals', match: 'prefix' },
  { href: '/shopping-list', label: 'Shopping', icon: 'shopping', match: 'prefix' },
  { href: '/chores', label: 'Chores', icon: 'chores', match: 'prefix' },
];

export const recipesNav: NavItem = { href: '/recipes', label: 'Recipes', icon: 'recipes', match: 'prefix' };

/** The day on one page. On a desktop it is on the bar with the rest; on a phone it is behind More. */
export const todayNav: NavItem = { href: '/dashboard', label: 'Today', icon: 'home', match: 'exact' };

/** The Settings section. */
export const settingsNav: SettingsItem[] = [
  { href: '/settings/categories', label: 'Categories', icon: 'settings' },
  { href: '/settings/deleted-recipes', label: 'Deleted Recipes', icon: 'recipes' },
  { href: '/settings/users', label: 'Family Members', icon: 'people' },
  { href: '/settings/connections', label: 'Connections', icon: 'connections' },
  { href: '/settings/calendar', label: 'Calendar Feed', icon: 'meals' },
  { href: '/settings/agent-access', label: 'Agent Access', icon: 'connections' },
  { href: '/settings/feedback', label: 'Feedback', icon: 'feedback' },
  { href: '/settings/households', label: 'Household Requests', icon: 'admin', adminOnly: true },
];

/** Any /settings/* route (used to highlight/expand the Settings section). Not a route of its
 * own (there is no /settings page), so it is a path segment under the app root. */
export const SETTINGS_PREFIX = 'settings';

/**
 * Whether `href` is the active route. `pathname` is the full location pathname
 * (includes any base); each target is `link(href)`, so it carries the same base.
 * Mirrors NavMenu's NavLinkMatch: 'exact' for Home (also matches the app root),
 * 'prefix' otherwise.
 */
export function isActive(pathname: string, href: StaticRouteId, match: 'exact' | 'prefix'): boolean {
  const target = link(href);
  if (match === 'exact') {
    if (href === '/dashboard') {
      return pathname === target || pathname === resolve('/');
    }
    return pathname === target;
  }
  return pathname === target || pathname.startsWith(`${target}/`);
}

/** Whether the current path is inside the Settings section. */
export function isSettingsActive(pathname: string): boolean {
  const target = resolve('/') + SETTINGS_PREFIX;
  return pathname === target || pathname.startsWith(`${target}/`);
}
