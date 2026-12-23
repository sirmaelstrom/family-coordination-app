<script lang="ts">
  // The phone's navigation. Where a tab bar draws icons, this shows the answer: tonight's dinner, how many items
  // are left, how many chores are due. Recipes has no answer to give, so it keeps its picture. The rest is behind
  // the fifth button.
  import { page } from '$app/state';
  import { session } from '#lib/session.svelte.ts';
  import { theme } from '#lib/theme.svelte.ts';
  import { openFeedback } from '#lib/shared/feedback-store.svelte.ts';
  import Sheet from '#lib/tonight/Sheet.svelte';
  import Dish from '#lib/tonight/Dish.svelte';
  import Icon from './Icon.svelte';
  import { pulse } from './pulse.svelte';
  import { isActive, isSettingsActive, link, recipesNav, settingsNav, timedNav, todayNav } from './nav';

  const pathname = $derived(page.url.pathname);
  const active = (href: (typeof timedNav)[number]['href'], match: 'exact' | 'prefix') => isActive(pathname, href, match);
  const moreActive = $derived(isSettingsActive(pathname) || active(todayNav.href, todayNav.match));

  let open = $state(false);
  const settings = $derived(settingsNav.filter((s) => !s.adminOnly || session.isSiteAdmin));

  function describe(href: string): string {
    if (href === '/meal-plan') return pulse.tonight ? `Meal plan, tonight ${pulse.tonight.name}` : 'Meal plan';
    if (href === '/recipes') return 'Recipes';
    if (href === '/shopping-list') return pulse.toBuy == null ? 'Shopping' : `Shopping, ${pulse.toBuy} left`;
    return pulse.choresDue == null ? 'Chores' : `Chores, ${pulse.choresDue} due`;
  }
</script>

<nav class="dock" aria-label="Primary (mobile)">
  {#each [...timedNav, recipesNav] as item (item.href)}
    {@const on = active(item.href, item.match)}
    <a href={link(item.href)} class:on aria-label={describe(item.href)} aria-current={on ? 'page' : undefined}>
      <span class="answer">
        {#if item.href === '/meal-plan'}
          <span class="plate" class:gap={pulse.tonight === null}>
            {#if pulse.tonight}
              <Dish name={pulse.tonight.name} imagePath={pulse.tonight.imagePath} seed={pulse.tonight.seed} thumb />
            {:else if pulse.tonight === null}
              <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12M10 4v12" /></svg>
            {/if}
          </span>
        {:else if item.href === '/recipes'}
          <Icon name="recipes" size={25} />
        {:else}
          {(item.href === '/shopping-list' ? pulse.toBuy : pulse.choresDue) ?? ''}
        {/if}
      </span>
      <span>{item.label}</span>
    </a>
  {/each}
  <button type="button" class:on={moreActive} aria-haspopup="dialog" onclick={() => (open = true)}>
    <span class="answer">
      <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M3 6h14M3 10h14M3 14h14" /></svg>
    </span>
    <span>More</span>
  </button>
</nav>

<Sheet {open} name="more" title="More" onClose={() => (open = false)}>
  <ul class="places">
    <li>
      <a href={link(todayNav.href)} aria-current={active(todayNav.href, 'exact') ? 'page' : undefined} onclick={() => (open = false)}>{todayNav.label}</a>
    </li>
  </ul>
  <h3>Settings</h3>
  <ul class="settings">
    {#each settings as item (item.href)}
      <li>
        <a href={link(item.href)} aria-current={isActive(pathname, item.href, 'prefix') ? 'page' : undefined} onclick={() => (open = false)}>{item.label}</a>
      </li>
    {/each}
  </ul>
  <div class="account">
    <button type="button" class="b-text" onclick={() => theme.toggle()}>
      {theme.dark ? 'Switch to light mode' : 'Switch to dark mode'}
    </button>
    <button
      type="button"
      class="b-text"
      onclick={() => {
        open = false;
        setTimeout(openFeedback, 60);
      }}>Send feedback</button
    >
    <a class="b-text" href="/account/logout">Sign out</a>
    <a class="b-text" href="/privacy">Privacy Policy</a>
    <a class="b-text" href="/terms">Terms of Service</a>
  </div>
</Sheet>

<style>
  .dock {
    display: grid;
    grid-template-columns: repeat(5, minmax(0, 1fr));
    height: calc(var(--dock) + env(safe-area-inset-bottom, 0px));
    padding: 0 2px env(safe-area-inset-bottom, 0px);
    background: var(--paper);
    border-top: 1px solid var(--line);
  }
  .dock > a,
  .dock > button {
    position: relative;
    display: grid;
    grid-template-rows: 32px auto;
    justify-items: center;
    align-content: center;
    gap: 2px;
    border: 0;
    background: none;
    color: var(--text-soft);
    font: 500 0.8125rem/1.2 var(--ui);
    text-decoration: none;
    white-space: nowrap;
    cursor: pointer;
    touch-action: manipulation;
  }
  .dock .on {
    color: var(--text);
    font-weight: 700;
  }
  .dock .on::before {
    content: '';
    position: absolute;
    top: -1px;
    left: 24%;
    right: 24%;
    height: 3px;
    background: var(--text);
  }
  .answer {
    display: grid;
    place-items: center;
    font: 650 1.375rem/1 var(--ui);
    letter-spacing: -0.02em;
  }
  .plate {
    display: grid;
    width: 30px;
    height: 30px;
    border-radius: 50%;
    overflow: hidden;
    background: var(--recess);
  }
  .plate.gap {
    place-items: center;
  }
  svg {
    width: 22px;
    height: 22px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2;
    stroke-linecap: round;
  }
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  .places a {
    display: flex;
    align-items: center;
    min-height: 56px;
    font: 600 1.375rem/1.2 var(--dish);
    text-decoration: none;
    border-bottom: 1px solid var(--line);
  }
  h3 {
    margin: 20px 0 2px;
    font: 600 0.9375rem/1.3 var(--ui);
    color: var(--text-soft);
  }
  .settings {
    display: grid;
    grid-template-columns: 1fr 1fr;
    column-gap: 16px;
  }
  .settings a {
    display: flex;
    align-items: center;
    min-height: 46px;
    font-size: 1rem;
    text-decoration: none;
  }
  a[aria-current] {
    font-weight: 700;
  }
  .account {
    display: grid;
    grid-template-columns: 1fr 1fr;
    column-gap: 16px;
    margin-top: 24px;
  }
  .account .b-text {
    justify-content: flex-start;
    padding-inline: 0;
    font-weight: 500;
    font-size: 0.9375rem;
    color: var(--text-soft);
  }
</style>
