<script lang="ts">
  // Quick-action buttons — parity with Home.razor lines 209-263. Each href is an
  // SPA route ID linked through the shell's link() (resolve() from $app/paths); SvelteKit
  // intercepts the anchor for client-side nav. The /recipes/new shape matches the recipes
  // routes (WP-07).
  import { link, type StaticRouteId } from '#lib/shell/nav.ts';
  import Icon, { type IconName } from '#lib/shell/Icon.svelte';

  const ACTIONS: { href: StaticRouteId; icon: IconName; label: string }[] = [
    { href: '/recipes/new', icon: 'add', label: 'New Recipe' },
    { href: '/recipes', icon: 'recipes', label: 'Browse Recipes' },
    { href: '/meal-plan', icon: 'meals', label: 'This Week' },
    { href: '/chores', icon: 'chores', label: 'Chores' },
    { href: '/settings/users', icon: 'people', label: 'Invite Family' },
  ];
</script>

<section class="db-quick">
  <h2 class="db-quick-title">Quick Actions</h2>
  <div class="db-quick-grid">
    {#each ACTIONS as action (action.href)}
      <a class="db-quick-btn" href={link(action.href)}>
        <Icon name={action.icon} size={18} />
        <span>{action.label}</span>
      </a>
    {/each}
  </div>
</section>
