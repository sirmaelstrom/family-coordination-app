<script lang="ts">
  // The app shell: the desktop's top bar, the phone's dock, the shared toasts and the one send-feedback dialog.
  // Boots the canonical session store (fetches /api/me once) and the theme store on mount. ssr=false (see
  // +layout.ts) so this all runs client-side.
  import { onMount, untrack } from 'svelte';
  import '#lib/styles/app.css';
  import { onNavigate } from '$app/navigation';
  import { page } from '$app/state';
  import { session } from '#lib/session.svelte.ts';
  import { theme } from '#lib/theme.svelte.ts';
  import { startLiveness } from '#lib/liveness.ts';
  import { trackKeyboard } from '#lib/tonight/screen.ts';
  import { pulse } from '#lib/shell/pulse.svelte.ts';
  import TopBar from '#lib/shell/TopBar.svelte';
  import Dock from '#lib/shell/Dock.svelte';
  import Footer from '#lib/shell/Footer.svelte';
  import Toasts from '#lib/shared/Toasts.svelte';
  import FeedbackDialog from '#lib/shared/FeedbackDialog.svelte';

  let { children } = $props();

  /** These draw their own full height, so the page footer stays out of them (its links are in More). */
  const OWN_HEIGHT = new Set(['/meal-plan', '/recipes/[id]', '/shopping-list', '/shopping-list/[listId]']);
  const ownHeight = $derived(OWN_HEIGHT.has(page.route.id ?? ''));
  /** A recipe is a step inside the plan: it has its own way back, and the thumb's place goes to cooking. */
  const inRecipe = $derived(page.route.id === '/recipes/[id]');

  /** Messages stand clear of what a page keeps at its bottom edge: the week, the add bar. */
  const lift = $derived(
    page.route.id === '/meal-plan' ? '80px' : page.route.id?.startsWith('/shopping-list') && ownHeight ? '122px' : undefined,
  );

  onMount(() => {
    theme.init();
    session.load();
    const live = startLiveness(() => void pulse.refresh(), 60_000);
    const keyboard = trackKeyboard();
    return () => {
      live.stop();
      keyboard();
    };
  });

  // A derived id: a step through days or an opened sheet is a navigation too, and changes nothing that is due.
  const route = $derived(page.route.id);
  let from: string | null = null;
  $effect(() => {
    const { userId } = session;
    if (userId == null) return;
    if (from === null) untrack(() => pulse.start(userId));
    else if (from !== route) void pulse.leave(from);
    from = route;
  });

  // Tonight's photo opens into its recipe and closes back into the week. Only between those two pages, only where
  // the browser can, and never for someone who asked for less motion.
  onNavigate((nav) => {
    const ends = [nav.from?.route.id, nav.to?.route.id];
    if (!(ends.includes('/meal-plan') && ends.includes('/recipes/[id]'))) return;
    if (!document.startViewTransition || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    return new Promise((ready) => {
      document.startViewTransition(async () => {
        ready();
        await nav.complete;
      });
    });
  });
</script>

<div class="app" class:in-recipe={inRecipe} style:--lift={lift}>
  <div class="top"><TopBar /></div>

  <main data-testid="shell-main">
    {#if session.status === 'error'}
      <div class="load-error" role="alert">
        Couldn't load your session{session.error ? `: ${session.error.replace(/\.$/, '')}` : ''}.
        <button type="button" onclick={() => location.reload()}>Retry</button>
      </div>
    {/if}

    <div class="content">
      {@render children()}
    </div>

    {#if !ownHeight}<Footer />{/if}
  </main>

  {#if !inRecipe}
    <div class="bottom"><Dock /></div>
  {/if}

  <Toasts />

  <!-- One shared instance; any surface opens it via openFeedback(). -->
  <FeedbackDialog />
</div>

<style>
  .app {
    display: flex;
    flex-direction: column;
    min-height: 100dvh;
  }
  main {
    flex: 1;
    min-width: 0;
    display: flex;
    flex-direction: column;
  }
  .content {
    flex: 1;
    min-width: 0;
  }
  .bottom {
    display: none;
  }
  .load-error {
    display: flex;
    align-items: center;
    gap: 12px;
    margin: 12px 16px;
    padding: 10px 14px;
    border-radius: var(--radius-sm);
    background: color-mix(in srgb, var(--color-error) 12%, transparent);
    color: var(--color-error);
    font-size: 0.9375rem;
  }
  .load-error button {
    min-height: 44px;
    font: inherit;
    font-weight: 600;
    border: none;
    background: transparent;
    color: var(--color-error);
    cursor: pointer;
    text-decoration: underline;
  }

  @media (max-width: 959.98px) {
    :global(html) {
      --dock-now: calc(var(--dock) + env(safe-area-inset-bottom, 0px));
    }
    :global(html[data-typing]) {
      --dock-now: 0px;
    }
    :global(html[data-typing]) .bottom {
      display: none;
    }
    .top {
      display: none;
    }
    .bottom {
      display: block;
      position: fixed;
      inset: auto 0 0;
      z-index: 90;
    }
    .app:not(.in-recipe) main {
      padding-bottom: calc(var(--dock) + env(safe-area-inset-bottom, 0px));
    }
  }
</style>
