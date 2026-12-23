<script lang="ts">
  // The settings pages. Wide screens list them all beside the open one; phones reach them from the
  // account menu.
  import type { Snippet } from 'svelte';
  import { page } from '$app/state';
  import { session } from '#lib/session.svelte.ts';
  import { wide } from '#lib/shared/viewport.ts';
  import Icon from '#lib/shell/Icon.svelte';
  import { isActive, link, settingsNav } from '#lib/shell/nav.ts';

  let { children }: { children: Snippet } = $props();
</script>

<div class="settings">
  {#if wide.current}
    <nav aria-label="Settings">
      {#each settingsNav as item (item.href)}
        {#if !item.adminOnly || session.isSiteAdmin}
          <a href={link(item.href)} aria-current={isActive(page.url.pathname, item.href, 'exact') ? 'page' : undefined}>
            <Icon name={item.icon} size={20} />
            {item.label}
          </a>
        {/if}
      {/each}
    </nav>
  {/if}
  <div class="open">{@render children()}</div>
</div>

<style>
  .settings {
    display: grid;
    grid-template-columns: 232px minmax(0, 1fr);
    gap: 32px;
    width: 100%;
    max-width: 1440px;
    padding: 12px 24px 48px;
  }
  nav {
    position: sticky;
    top: calc(var(--shell-appbar-height) + 12px);
    display: grid;
    align-self: start;
    gap: 3px;
    padding-top: 6px;
  }
  a {
    display: flex;
    align-items: center;
    gap: 12px;
    min-height: 46px;
    padding: 0 14px;
    background: var(--recess);
    font-weight: 500;
    text-decoration: none;
  }
  a:hover {
    background: var(--recess-deep);
  }
  a[aria-current='page'] {
    background: var(--now);
    color: var(--on-now);
    font-weight: 650;
  }
  a:focus-visible {
    outline-offset: -3px;
  }
  .open {
    display: grid;
    align-content: start;
    min-width: 0;
  }
  @media (max-width: 959.98px) {
    .settings {
      display: block;
      padding: 4px 16px 32px;
    }
  }
</style>
