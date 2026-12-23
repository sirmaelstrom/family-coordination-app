<script lang="ts">
  import { untrack } from 'svelte';
  import { MediaQuery } from 'svelte/reactivity';
  import { afterNavigate, goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import { cookbook } from '#lib/meal-plan/lib/cookbook.svelte.ts';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';
  import Dish from '#lib/tonight/Dish.svelte';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import { flight, known } from '#lib/tonight/morph.svelte.ts';
  import People from '#lib/tonight/People.svelte';
  import { typeset } from '#lib/tonight/type.ts';
  import { ApiError, copyConnectedRecipe, deleteRecipe, getConnectedRecipe, getRecipe } from './lib/api';
  import CookMode from './lib/cook/CookMode.svelte';
  import Ingredients from './lib/cook/Ingredients.svelte';
  import { CookSession } from './lib/cook/session.svelte.ts';
  import { annotateSteps, parseSteps } from './lib/cook/steps.ts';
  import StepText from './lib/cook/StepText.svelte';
  import type { RecipeFullDto } from './lib/types';

  // One recipe as a page. It opens as the plan's own picture, still on ink, with the plan's number of people. Reading
  // it is a scroll on a phone and three columns on a desktop; cooking it is CookMode.

  interface Props {
    recipeId: number;
    /** How many the plan cooks it for. */
    planned: number | null;
    /** The connected household it is read from; null for our own. */
    from?: number | null;
  }

  let { recipeId, planned, from = null }: Props = $props();

  let recipe = $state.raw<RecipeFullDto | null>(null);
  let error = $state<string | null>(null);
  let gone = $state(false);
  let cooking = $state(false);
  let deleting = $state(false);
  let cameFromApp = false;
  const wide = new MediaQuery('(min-width: 960px)');

  const session = untrack(() => new CookSession(from == null ? `${recipeId}` : `${from}-${recipeId}`));
  /** The plan knows the name and photo already, so the picture is there before the answer is. */
  const face = $derived(recipe ?? (from == null ? known.get(recipeId) : null) ?? null);
  /** Nothing to put on the page: it is gone, or it was opened cold and could not be read. */
  const bare = $derived(error != null && (gone || !face));
  const serves = $derived(recipe?.servings || null);
  const people = $derived(session.people(planned) ?? planned ?? serves ?? 1);
  const factor = $derived(serves ? people / serves : 1);
  const steps = $derived(recipe ? annotateSteps(parseSteps(recipe.instructions), recipe.ingredients, factor) : []);
  const favorite = $derived(cookbook.favoriteIds.has(recipeId));
  let copying = $state(false);
  const source = $derived.by(() => {
    try {
      const url = new URL(recipe?.sourceUrl ?? '');
      return /^https?:$/.test(url.protocol) ? url.href : null;
    } catch {
      return null;
    }
  });

  async function load(): Promise<void> {
    error = null;
    try {
      recipe = await (from == null ? getRecipe(recipeId) : getConnectedRecipe(from, recipeId));
      if (flight.cook && steps.length) cooking = true;
    } catch (e) {
      gone = e instanceof ApiError && e.status === 404;
      error = gone ? 'This recipe is no longer here.' : "Couldn't load this recipe right now.";
    }
    flight.cook = false;
  }

  $effect(() => {
    untrack(() => {
      void load();
      if (from == null && !cookbook.ready) void cookbook.loadRecipes().catch(() => {}); // only the heart needs it
    });
  });

  afterNavigate((nav) => {
    if (nav.from) cameFromApp = true;
  });

  function back(): void {
    flight.recipeId = recipeId;
    if (cameFromApp) history.back();
    else void goto(resolve('/recipes'));
  }

  function cookFrom(step: number): void {
    session.goTo(step);
    cooking = true;
  }

  async function remove(): Promise<void> {
    deleting = false;
    try {
      await deleteRecipe(recipeId);
      showToast({ message: `Deleted "${recipe?.name ?? ''}"`, kind: 'success' });
      await goto(resolve('/recipes'));
    } catch (e) {
      const changed = e instanceof ApiError && e.isClientRejection;
      showToast({ message: changed ? 'That recipe changed. Refreshing.' : 'Something went wrong. Please try again.', kind: 'error' });
      if (changed) void load();
    }
  }

  async function copy(): Promise<void> {
    if (from == null) return;
    copying = true;
    try {
      const made = await copyConnectedRecipe(from, recipeId);
      showToast({ message: "Recipe copied! It's now in your collection.", kind: 'success' });
      await goto(resolve('/recipes/[id]', { id: String(made.recipeId) }));
    } catch {
      showToast({ message: "Couldn't copy that recipe right now.", kind: 'error' });
    } finally {
      copying = false;
    }
  }
</script>

<svelte:head><title>{face?.name ?? 'Recipe'}</title></svelte:head>

{#snippet backButton()}
  <button type="button" class="square" aria-label="Back" onclick={back}>
    <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M15 5l-7 7 7 7" /></svg>
  </button>
{/snippet}

{#snippet problem()}
  <p class="problem" role="alert">
    {error}
    {#if gone}<a class="b-text" href={resolve('/recipes')}>Recipes</a>{:else}<button type="button" class="b-text" onclick={load}>Retry</button>{/if}
  </p>
{/snippet}

{#if bare}
  <div class="bare">
    {@render backButton()}
    {@render problem()}
  </div>
{:else}
  <article>
    <div class="face on-now">
      <div class="photo">
        {#if face}
          <Dish
            name={face.name}
            imagePath={face.imagePath}
            seed={recipeId}
            contents={recipe?.ingredients.map((i) => i.name.split(',')[0]) ?? (from == null ? cookbook.contents(recipeId) : [])}
            flying={from == null && flight.recipeId === recipeId}
            crowned
            inset={wide.current ? 24 : 16}
          />
        {/if}
      </div>
      <div class="bar">
        {@render backButton()}
        {#if from == null}
          <a class="square edit" href={resolve('/recipes/edit/[id]', { id: String(recipeId) })} aria-label="Edit Recipe" title="Edit Recipe">
            <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 19l.9-4L16.200 4.700l3.100 3.100L9 18.100zM14 6.900l3.100 3.100" /></svg>
          </a>
          <button
          type="button"
          class="square"
          aria-label={favorite ? 'Remove from favorites' : 'Add to favorites'}
          aria-pressed={favorite}
          onclick={() => cookbook.toggleFavorite(recipeId)}
        >
          <svg viewBox="0 0 24 24" aria-hidden="true" class:full={favorite}>
            <path d="M12 20s-7.5-4.6-7.5-10.2A4.3 4.3 0 0 1 12 7a4.3 4.3 0 0 1 7.5 2.8C19.500 15.400 12 20 12 20z" />
          </svg>
        </button>{/if}
      </div>
      <div class="panel">
        <h1 class:sr-only={face && !face.imagePath}>{typeset(face?.name ?? '')}</h1>
        {#if recipe && (recipe.prepTimeMinutes != null || recipe.cookTimeMinutes != null)}
          <p class="time">
            {#if recipe.prepTimeMinutes != null}<span>Prep: {recipe.prepTimeMinutes} min</span>{/if}
            {#if recipe.cookTimeMinutes != null}<span>Cook: {recipe.cookTimeMinutes} min</span>{/if}
          </p>
        {/if}
        {#if recipe}
          {#if serves}
            <div class="number">
              <h2>Cooking for {people}</h2>
              <p>{planned && people === planned ? `From your plan. The recipe serves ${serves}.` : `Serves ${serves}`}</p>
            </div>
            <People value={people} now onPick={(n) => session.setPeople(planned, n)} />
          {/if}
          <div class="go">
            {#if steps.length}
              <button type="button" class="b-now" onclick={() => (cooking = true)}>Start cooking</button>
            {/if}
          </div>
          {#if from != null}
            <button type="button" class="b-plain copy" disabled={copying} onclick={copy}>{copying ? 'Copying…' : 'Copy to My Recipes'}</button>
          {/if}
        {/if}
      </div>
    </div>

    {#if error}
      <div class="rest">{@render problem()}</div>
    {:else if recipe}
      <section class="ingredients">
        <h2>Ingredients</h2>
        {#if recipe.ingredients.length}
          <Ingredients ingredients={recipe.ingredients} {factor} {session} />
        {:else}
          <p>No ingredients yet. Edit the recipe to add them.</p>
        {/if}
      </section>

      <section class="steps">
        <h2>Instructions</h2>
        {#if recipe.description}<p class="about">{recipe.description}</p>{/if}
        {#if steps.length}
          <ol>
            {#each steps as runs, i (i)}
              <li>
                <button type="button" aria-label="Step {i + 1} of {steps.length}" onclick={() => cookFrom(i)}>{i + 1}</button>
                <p><StepText {runs} /></p>
              </li>
            {/each}
          </ol>
        {:else}
          <p>No steps yet. Edit the recipe to add them.</p>
        {/if}
        <footer>
          {#if recipe.sharedFromHouseholdName}<span>From {recipe.sharedFromHouseholdName}</span>{:else if recipe.createdByName}<span>Added by {recipe.createdByName}</span>{/if}
          {#if source}<a href={source} target="_blank" rel="noopener noreferrer">View Original Recipe</a>{/if}
        </footer>
        {#if from == null}
          <div class="manage">
            <a class="b-plain" href={resolve('/recipes/edit/[id]', { id: String(recipeId) })}>Edit Recipe</a>
            <button type="button" class="b-text" onclick={() => (deleting = true)}>Delete Recipe</button>
          </div>
        {/if}
      </section>
    {/if}
  </article>
{/if}

{#if recipe && steps.length}
  <div class="reach"><button type="button" class="b-now" onclick={() => (cooking = true)}>Start cooking</button></div>
  <CookMode
    open={cooking}
    name={recipe.name}
    {steps}
    ingredients={recipe.ingredients}
    {factor}
    {session}
    onExit={() => (cooking = false)}
  />
{/if}

<ConfirmDialog
  open={deleting}
  danger
  title="Delete Recipe"
  message={`Are you sure you want to delete "${recipe?.name ?? ''}"? This action cannot be undone.`}
  onCancel={() => (deleting = false)}
  onConfirm={remove}
/>

<style>
  article {
    padding-bottom: calc(88px + env(safe-area-inset-bottom, 0px));
  }
  .face {
    position: relative;
    background: var(--now);
    color: var(--on-now);
  }
  .photo {
    height: max(232px, 32dvh);
  }
  .bare {
    display: grid;
    justify-items: start;
    gap: 12px;
    padding: calc(10px + env(safe-area-inset-top, 0px)) 16px 0;
  }
  .bare .problem {
    justify-self: stretch;
  }
  .bare .square {
    background: var(--recess);
    color: var(--text);
  }
  .bar {
    position: absolute;
    inset: 0 0 auto;
    display: flex;
    gap: 4px;
    padding: calc(10px + env(safe-area-inset-top, 0px)) 10px 0;
    pointer-events: none;
  }
  .edit {
    margin-left: auto;
  }
  .square {
    display: grid;
    place-items: center;
    width: 48px;
    height: 48px;
    border: 0;
    border-radius: 8px;
    background: rgba(17, 29, 24, 0.82);
    color: #f3f7f0;
    cursor: pointer;
    pointer-events: auto;
    touch-action: manipulation;
  }
  .square svg {
    width: 26px;
    height: 26px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.2;
    stroke-linecap: round;
    stroke-linejoin: round;
  }
  .square .full {
    fill: currentColor;
  }
  .panel {
    padding: 16px 16px 20px;
  }
  h1 {
    margin: 0 0 14px;
    font: 650 2rem/1.08 var(--dish);
    letter-spacing: -0.02em;
    text-wrap: balance;
    overflow-wrap: anywhere;
  }
  h2 {
    margin: 0;
    font: 650 1.1875rem/1.25 var(--ui);
  }
  .panel p {
    margin: 2px 0 10px;
    font-size: 0.9375rem;
    color: var(--on-now-soft);
  }
  .number {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    justify-content: space-between;
    gap: 2px 14px;
    margin-bottom: 10px;
  }
  .panel .number p {
    margin: 0;
  }
  .panel .time {
    display: flex;
    gap: 14px;
    margin: -6px 0 12px;
  }
  .go {
    display: none;
  }
  .copy {
    width: 100%;
    margin-top: 12px;
  }
  .ingredients,
  .steps,
  .rest {
    padding: 24px 16px 0;
  }
  .ingredients h2,
  .steps h2 {
    margin-bottom: 6px;
    font: 650 1.5rem/1.2 var(--dish);
    letter-spacing: -0.01em;
  }
  .about {
    margin: 0 0 14px;
    font: 500 1rem/1.5 var(--ui);
    color: var(--text-soft);
  }
  ol {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  li {
    display: grid;
    grid-template-columns: 44px minmax(0, 1fr);
    gap: 6px;
    padding: 8px 0;
  }
  li button {
    width: 44px;
    height: 44px;
    margin: -7px 0 0 -10px;
    border: 0;
    border-radius: 8px;
    background: none;
    color: var(--text-soft);
    font: 650 1.125rem/1 var(--ui);
    cursor: pointer;
  }
  li button:hover {
    background: var(--recess);
    color: var(--text);
  }
  li p {
    margin: 0;
    font: 400 1.1875rem/1.5 var(--dish);
    text-wrap: pretty;
  }
  footer {
    display: flex;
    flex-wrap: wrap;
    gap: 6px 20px;
    margin-top: 18px;
    padding-top: 14px;
    border-top: 1px solid var(--line);
    font-size: 0.9375rem;
    color: var(--text-soft);
  }
  .manage {
    display: flex;
    gap: 8px;
    margin: 18px 0 8px;
  }
  .manage .b-text {
    color: var(--danger);
    font-weight: 500;
  }
  .reach {
    position: fixed;
    inset: auto 0 0;
    z-index: 80;
    padding: 10px 16px calc(12px + env(safe-area-inset-bottom, 0px));
    background: var(--ground);
    border-top: 1px solid var(--line);
  }
  .reach .b-now {
    width: 100%;
    min-height: 56px;
    font-size: 1.125rem;
  }

  @media (min-width: 960px) {
    article {
      display: grid;
      grid-template-columns: minmax(380px, 34%) minmax(300px, 26%) minmax(0, 1fr);
      height: calc(100dvh - var(--shell-appbar-height));
      min-height: 560px;
      padding: 6px 24px 20px;
    }
    .face {
      display: flex;
      flex-direction: column;
      min-height: 0;
    }
    .photo {
      flex: 1;
      height: auto;
      min-height: 0;
    }
    .panel {
      padding: 20px 24px 24px;
    }
    h1 {
      font-size: 2.5rem;
    }
    .go {
      display: block;
      margin-top: 12px;
    }
    .go .b-now {
      width: 100%;
      min-height: 56px;
      font-size: 1.125rem;
    }
    .reach {
      display: none;
    }
    .rest {
      grid-column: 2 / -1;
      padding: 0 0 0 32px;
    }
    .bare {
      padding: 6px 24px 0;
    }
    .ingredients,
    .steps {
      min-height: 0;
      overflow-y: auto;
      padding: 12px 24px 24px 32px;
    }
    .steps {
      padding-right: 8px;
    }
    .steps ol,
    .about {
      max-width: 62ch;
    }
    li p {
      font-size: 1.25rem;
    }
  }
</style>
