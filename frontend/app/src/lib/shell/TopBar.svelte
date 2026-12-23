<script lang="ts">
  // The desktop's navigation: one line across the top, so the week gets the full width. Everything is one click and
  // named. Settings opens its pages as a menu.
  import { onMount } from 'svelte';
  import { page } from '$app/state';
  import { session } from '#lib/session.svelte.ts';
  import { theme } from '#lib/theme.svelte.ts';
  import { presence } from '#lib/presence.svelte.ts';
  import { openFeedback } from '#lib/shared/feedback-store.svelte.ts';
  import UserAvatar from '#lib/shared/UserAvatar.svelte';
  import Icon from './Icon.svelte';
  import { pulse } from './pulse.svelte';
  import { isActive, isSettingsActive, link, recipesNav, settingsNav, timedNav, todayNav } from './nav';

  // The bar is always mounted (hidden on a phone), so it owns the presence heartbeat.
  onMount(() => {
    presence.start();
    return () => presence.stop();
  });

  const pathname = $derived(page.url.pathname);
  const settings = $derived(settingsNav.filter((s) => !s.adminOnly || session.isSiteAdmin));
  const count = (href: string): number | null =>
    href === '/shopping-list' ? pulse.toBuy : href === '/chores' ? pulse.choresDue : null;

  let menu = $state<HTMLElement | null>(null);
</script>

<header class="bar">
  <a class="brand" href={link('/meal-plan')}>Family Kitchen</a>

  <nav aria-label="Primary">
    {#each [...timedNav, recipesNav, todayNav] as item (item.href)}
      {@const on = isActive(pathname, item.href, item.match)}
      {@const n = count(item.href)}
      <a class="place" class:on href={link(item.href)} aria-current={on ? 'page' : undefined}>
        {item.label}{#if n}<span class="count">{n}</span>{/if}
      </a>
    {/each}
    <button type="button" class="place" class:on={isSettingsActive(pathname)} popovertarget="settings-menu">Settings</button>
    <div id="settings-menu" popover bind:this={menu}>
      {#each settings as item (item.href)}
        <a href={link(item.href)} aria-current={isActive(pathname, item.href, 'prefix') ? 'page' : undefined} onclick={() => menu?.hidePopover()}>
          {item.label}
        </a>
      {/each}
    </div>
  </nav>

  <div class="people">
    {#if !presence.online}
      <span class="offline" role="status">Offline — reconnecting…</span>
    {/if}
    {#each presence.users.slice(0, 5) as u (u.userId)}
      <span class:away={u.status === 'away'} title={u.status === 'away' ? `${u.displayName} (away)` : u.displayName}>
        <UserAvatar name={u.displayName} initials={u.initials} pictureUrl={u.pictureUrl} size={28} />
      </span>
    {/each}
  </div>

  <div class="tools">
    <button type="button" onclick={() => openFeedback()} title="Send feedback" aria-label="Send feedback">
      <Icon name="feedback" size={20} />
    </button>
    <button
      type="button"
      onclick={() => theme.toggle()}
      title={theme.dark ? 'Switch to light mode' : 'Switch to dark mode'}
      aria-label={theme.dark ? 'Switch to light mode' : 'Switch to dark mode'}
    >
      <Icon name={theme.dark ? 'light' : 'dark'} size={20} />
    </button>
    {#if session.user}
      <span class="me">
        <UserAvatar
          name={session.user.userName}
          initials={session.user.initials}
          pictureUrl={session.user.pictureUrl}
          size={28}
        />
        <span data-testid="shell-user-name">{session.user.userName}</span>
      </span>
    {/if}
    <a href="/account/logout" title="Sign out" aria-label="Sign out"><Icon name="logout" size={20} /></a>
  </div>
</header>

<style>
  .bar {
    display: flex;
    align-items: center;
    gap: 28px;
    height: var(--shell-appbar-height);
    padding: 0 24px;
  }
  .brand {
    font: 700 1.1875rem/1 var(--dish);
    letter-spacing: -0.01em;
    text-decoration: none;
    white-space: nowrap;
  }
  nav {
    display: flex;
    align-self: stretch;
    gap: 2px;
  }
  .place {
    position: relative;
    display: inline-flex;
    align-items: center;
    gap: 7px;
    padding: 0 12px;
    border: 0;
    background: none;
    color: var(--text-soft);
    font: 500 1rem/1 var(--ui);
    text-decoration: none;
    white-space: nowrap;
    cursor: pointer;
  }
  .place:hover {
    color: var(--text);
  }
  .place.on {
    color: var(--text);
    font-weight: 700;
  }
  .place.on::after {
    content: '';
    position: absolute;
    left: 12px;
    right: 12px;
    bottom: 10px;
    height: 3px;
    background: var(--text);
  }
  .count {
    font-weight: 650;
    font-variant-numeric: tabular-nums;
    color: var(--text);
  }
  #settings-menu {
    position: absolute;
    inset: auto;
    margin: 0;
    top: calc(var(--shell-appbar-height) - 6px);
    left: 560px;
    min-width: 220px;
    padding: 8px;
    border: 1px solid var(--line);
    border-radius: 10px;
    background: var(--sheet);
    color: var(--text);
    box-shadow: var(--shade);
  }
  #settings-menu a {
    display: flex;
    align-items: center;
    min-height: 44px;
    padding: 0 12px;
    border-radius: 6px;
    text-decoration: none;
  }
  #settings-menu a:hover {
    background: var(--recess);
  }
  .people {
    display: flex;
    align-items: center;
    gap: 6px;
    margin-left: auto;
  }
  .away {
    opacity: 0.5;
  }
  .offline {
    font-size: 0.875rem;
    color: var(--danger);
  }
  [popover] a[aria-current] {
    font-weight: 650;
  }
  .tools {
    display: flex;
    align-items: center;
    gap: 2px;
  }
  .tools button,
  .tools > a {
    display: grid;
    place-items: center;
    width: 44px;
    height: 44px;
    border: 0;
    border-radius: 8px;
    background: none;
    color: var(--text-soft);
    cursor: pointer;
  }
  .tools button:hover,
  .tools > a:hover {
    background: var(--recess);
    color: var(--text);
  }
  .me {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    padding: 0 6px;
    font-size: 0.9375rem;
    white-space: nowrap;
  }
  @media (max-width: 1240px) {
    .me > span:last-child {
      display: none;
    }
  }
</style>
