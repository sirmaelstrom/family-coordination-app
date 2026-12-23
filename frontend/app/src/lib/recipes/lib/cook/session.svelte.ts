// Where someone is in a recipe: what they have got out, which step they are on, how many it is for. Kept for the tab,
// so a locked phone or a stray reload doesn't lose the place.

import { SvelteSet } from 'svelte/reactivity';

interface Saved {
  ticked: number[];
  step: number;
  people: { planned: number | null; chosen: number } | null;
}

export class CookSession {
  readonly ticked = new SvelteSet<number>();
  step = $state(0);
  #people = $state<{ planned: number | null; chosen: number } | null>(null);
  readonly #key: string;

  constructor(recipe: string) {
    this.#key = `cook:${recipe}`;
    try {
      const saved = JSON.parse(sessionStorage.getItem(this.#key) ?? 'null') as Saved | null;
      for (const id of saved?.ticked ?? []) this.ticked.add(id);
      this.step = saved?.step ?? 0;
      this.#people = saved?.people ?? null;
    } catch {
      // Private browsing without storage, or an old shape: start at the beginning.
    }
  }

  tick(ingredientId: number): void {
    if (!this.ticked.delete(ingredientId)) this.ticked.add(ingredientId);
    this.#save();
  }

  goTo(step: number): void {
    this.step = step;
    this.#save();
  }

  /** The number chosen on the page. It gives way when the plan comes with another one. */
  people(planned: number | null): number | null {
    return this.#people?.planned === planned ? this.#people.chosen : null;
  }

  setPeople(planned: number | null, chosen: number): void {
    this.#people = { planned, chosen };
    this.#save();
  }

  finish(): void {
    this.ticked.clear();
    this.step = 0;
    this.#save();
  }

  #save(): void {
    try {
      sessionStorage.setItem(this.#key, JSON.stringify({ ticked: [...this.ticked], step: this.step, people: this.#people } satisfies Saved));
    } catch {
      // Nothing to do: the place is still right until the page goes.
    }
  }
}
