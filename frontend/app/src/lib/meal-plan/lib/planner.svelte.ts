// What a person can do to the plan, in the words they'd use: add this to Sunday, move Friday's dinner to Saturday,
// cook it for ten, take it off, put it back. One meal is often several entries (a main and its sides), so these work
// on a day's meal as a whole and leave the entry-by-entry writes to the store.

import { SvelteMap } from 'svelte/reactivity';
import { goto } from '$app/navigation';
import { resolve } from '$app/paths';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import { flight, known } from '#lib/tonight/morph.svelte.ts';
import { weekdayLong, weekDays } from './dates';
import { cookingFor, dishesOf, dishName, mainDish, MEAL_NAME, scalable } from './dinner';
import { cookbook } from './cookbook.svelte';
import { mealPlanStore as store } from './state.svelte';
import { nextGap, suggest, type Suggestions } from './suggest';
import type { RecipeListItemDto } from '#lib/recipes/lib/types.ts';
import type { MealPlanEntryDto, MealRecipeSummaryDto, MealType } from './types';

export interface Slot {
  date: string;
  meal: MealType;
}
export interface Pick {
  recipeId?: number;
  customMealName?: string;
  notes?: string | null;
  /** What to show of a recipe the cookbook hasn't read yet. */
  recipe?: MealRecipeSummaryDto;
}

const UNDO_MS = 7000;
/** A person turning the number strip lands on a few numbers on the way; only where they stop is written. */
const SETTLE_MS = 350;

const keyOf = (s: Slot): string => `${s.date}:${s.meal}`;
/** An entry's own number is only unique within its week's plan. */
const dishKey = (e: MealPlanEntryDto): string => `${e.mealPlanId}:${e.entryId}`;
export const slotName = (s: Slot): string => `${weekdayLong(s.date)} ${MEAL_NAME[s.meal]}`;

class Planner {
  /** The meal being filled. */
  picking = $state<(Slot & { side: boolean }) | null>(null);
  /** The meal being changed. */
  editing = $state<Slot | null>(null);
  /** The last thing added from the picker, for the line that says what is next. */
  added = $state<{ entry: MealPlanEntryDto; next: Slot | null } | null>(null);

  /** A list is being made from the plan. */
  listing = $state(false);

  /** The number asked for, by dish, until the plan has it; null is as the recipe is written. */
  #asked = new SvelteMap<string, number | null>();
  /** The dishes whose number is being written, each with a way to have it written now. */
  #writing = new Map<string, { done: Promise<void>; hurry: () => void }>();
  /** Dishes shown while they are being saved, by the id they are shown under. */
  #saving = new Map<number, Promise<MealPlanEntryDto | null>>();
  /** The id each of those has now. */
  #became = new SvelteMap<number, number>();
  /**
   * A dish's version after a write of our own, by the version before it. Following these, a write may go on from what
   * the person saw plus what they did themselves; a change by anyone else is still refused.
   */
  #ours = new Map<string, number>();
  #outstanding = new Set<Promise<unknown>>();
  /** The last empty night is being saved; the picker closes when it is. */
  #closing = false;

  at(slot: Slot): MealPlanEntryDto[] {
    return dishesOf((store.board?.entries ?? []).filter((e) => e.date === slot.date && e.mealType === slot.meal));
  }

  /** The number being set, else the plan's: the meal's, or one dish's. */
  people(slot: Slot, only: number | null = null): number | null {
    const main = mainDish(this.#dishes(slot, only));
    if (!main) return null;
    const asked = this.#asked.get(dishKey(main));
    return cookingFor(asked === undefined ? main : { ...main, servings: asked });
  }

  /** The id a dish goes by now: one just added gets its own when it is saved. */
  idOf(entryId: number): number {
    return this.#became.get(entryId) ?? entryId;
  }

  /** Every change made so far has been saved, or has said that it wasn't. */
  async settled(): Promise<void> {
    while (this.#outstanding.size) {
      for (const { hurry } of this.#writing.values()) hurry();
      await Promise.allSettled([...this.#outstanding]);
    }
  }

  #track<T>(work: Promise<T>): Promise<T> {
    this.#outstanding.add(work);
    const done = () => this.#outstanding.delete(work);
    work.then(done, done);
    return work;
  }

  #versionNow(e: MealPlanEntryDto): number {
    let version = e.version;
    for (let next; (next = this.#ours.get(`${dishKey(e)}:${version}`)) !== undefined; ) version = next;
    return version;
  }

  /** One write to a dish, from the version it has after our own earlier ones. */
  async #write(e: MealPlanEntryDto, send: (version: number) => Promise<MealPlanEntryDto | null>): Promise<MealPlanEntryDto | null> {
    const version = this.#versionNow(e);
    const after = await this.#track(send(version));
    if (after && after.version !== version) this.#ours.set(`${dishKey(e)}:${version}`, after.version);
    return after;
  }

  #moveTo(e: MealPlanEntryDto, to: Slot): Promise<MealPlanEntryDto | null> {
    return this.#write(e, (version) => store.moveEntry(e.mealPlanId, e.entryId, to.date, to.meal, version));
  }

  /** The dishes whose number can be set: the whole meal's, or the one asked for. */
  #dishes(slot: Slot, only: number | null): MealPlanEntryDto[] {
    return scalable(this.at(slot)).filter((e) => only == null || e.entryId === only);
  }

  /** What to offer for a meal, best first. */
  ideas(slot: Slot, side = false): Suggestions<RecipeListItemDto> {
    const lastEaten = new Map(cookbook.lastEaten);
    for (const e of store.board?.entries ?? []) if (e.recipe) lastEaten.set(e.recipe.recipeId, e.date);
    return suggest(cookbook.recipes, { meal: slot.meal, extra: side, favoriteIds: cookbook.favoriteIds, lastEaten });
  }

  /**
   * Three dishes to show in an empty night itself. Different nights show different ones, so a whole empty week isn't
   * the same three seven times. Nothing already on this week's plan; what was eaten lately comes last.
   */
  ideasFor(date: string): RecipeListItemDto[] {
    const { favorites, others } = this.ideas({ date, meal: 'dinner' });
    const planned = new Set((store.board?.entries ?? []).map((e) => e.recipe?.recipeId));
    const mains = [...favorites, ...others.filter((r) => r.recipeType === 'main')];
    const offered = mains.filter((r) => !planned.has(r.recipeId));
    const fresh = offered.filter((r) => !cookbook.lastEaten.has(r.recipeId));
    const pool = offered.length >= 3 ? [...fresh, ...offered.filter((r) => !fresh.includes(r))] : mains;
    const empty = weekDays(store.weekStart).filter((d) => this.at({ date: d, meal: 'dinner' }).length === 0);
    const start = Math.max(0, empty.indexOf(date)) * 3;
    return Array.from({ length: Math.min(3, pool.length) }, (_, i) => pool[(start + i) % pool.length]);
  }

  open(slot: Slot): void {
    if (this.at(slot).length) this.editing = slot;
    else this.fill(slot);
  }

  fill(slot: Slot, side = false): void {
    this.added = null;
    this.picking = { ...slot, side };
  }

  /** Put a dish on a meal. `shown` is there at once; `saved` is the server's own, or null when it did not save. */
  #create(slot: Slot, pick: Pick): { shown: MealPlanEntryDto | null; saved: Promise<MealPlanEntryDto | null> } {
    const before = new Set(this.at(slot).map((e) => e.entryId));
    const saved = this.#track(
      store.addEntry(
        {
          date: slot.date,
          mealType: slot.meal,
          recipeId: pick.recipeId ?? null,
          customMealName: pick.customMealName ?? null,
          notes: pick.notes ?? null,
        },
        pick.recipe ?? this.#summary(pick.recipeId),
      ),
    );
    const shown = this.at(slot).find((e) => !before.has(e.entryId)) ?? null;
    if (shown) {
      this.#saving.set(shown.entryId, saved);
      void saved.then((entry) => {
        if (entry) this.#became.set(shown.entryId, entry.entryId);
      });
    }
    return { shown, saved };
  }

  #summary(recipeId: number | undefined): MealRecipeSummaryDto | null {
    const r = cookbook.recipes.find((x) => x.recipeId === recipeId);
    return r ? { recipeId: r.recipeId, name: r.name, imagePath: r.imagePath, recipeType: r.recipeType, servings: null } : null;
  }

  /** The server's own entry for one that may still be on its way there. */
  #real(entry: MealPlanEntryDto): Promise<MealPlanEntryDto | null> {
    return entry.entryId < 0 ? (this.#saving.get(entry.entryId) ?? Promise.resolve(null)) : Promise.resolve(entry);
  }

  /**
   * Add to the meal being filled. While nights without a dinner are left it moves on to the next one at once, so
   * picks can follow each other faster than they save; a pick that did not save brings its night back. False when
   * nothing was added.
   */
  async add(pick: Pick, today: string): Promise<boolean> {
    const slot = this.picking;
    if (!slot || this.#closing) return false;
    const { shown, saved } = this.#create(slot, pick);
    const next = this.#nextNight(slot, today);
    if (next && shown) {
      const added = (this.added = { entry: shown, next });
      const on = (this.picking = { ...next, side: false });
      if (await saved) return true;
      if (this.added?.entry.entryId === added.entry.entryId) this.added = null;
      if (this.picking?.date === on.date && this.picking.meal === on.meal) this.picking = slot;
      return false;
    }
    this.#closing = true;
    const entry = await saved;
    this.#closing = false;
    if (!entry) return false;
    if (this.picking?.date !== slot.date || this.picking.meal !== slot.meal) return true;
    if (next) {
      this.added = { entry, next };
      this.picking = { ...next, side: false };
    } else {
      this.picking = null;
      this.added = null;
      this.#say(`Added ${dishName(entry)}.`, () => this.takeBack(entry));
    }
    return true;
  }

  /** The next night without a dinner, when it is dinners that are being filled. */
  #nextNight(slot: Slot & { side: boolean }, today: string): Slot | null {
    if (slot.side || slot.meal !== 'dinner') return null;
    const week = weekDays(store.weekStart);
    const gap = nextGap(week, (date) => this.at({ date, meal: 'dinner' }).length === 0, slot.date, week.includes(today) ? today : week[0]);
    return gap ? { date: gap, meal: slot.meal } : null;
  }

  /** Put something on a meal the picker has moved on from. */
  async put(slot: Slot, pick: Pick): Promise<void> {
    const entry = await this.#create(slot, pick).saved;
    if (entry) this.#say(`Added ${dishName(entry)}.`, () => this.takeBack(entry));
  }

  /** Undo an add: straight off again, nothing said. */
  takeBack(entry: MealPlanEntryDto): Promise<unknown> {
    return this.#track(this.#real(entry).then((real) => real && this.#takeOff(real)));
  }

  /** Undo the picker's last add and go back to that night. */
  async undoAdded(): Promise<void> {
    const last = this.added;
    if (!last) return;
    this.added = null;
    this.picking = { date: last.entry.date, meal: last.entry.mealType, side: false };
    await this.takeBack(last.entry);
  }

  async remove(dish: MealPlanEntryDto): Promise<void> {
    const entry = dish.entryId < 0 ? await this.#real(dish) : dish;
    if (!entry) return;
    const slot = { date: entry.date, meal: entry.mealType };
    if (!(await this.#takeOff(entry))) return;
    if (this.editing && keyOf(this.editing) === keyOf(slot) && this.at(slot).length === 0) this.editing = null;
    this.#say(`Removed ${dishName(entry)} from the plan.`, () => void this.#track(this.#restore(entry)));
  }

  async #takeOff(entry: MealPlanEntryDto): Promise<boolean> {
    const saving = this.#numbersSaved([entry]);
    if (saving) await saving;
    return this.#track(store.removeEntry(entry.mealPlanId, entry.entryId, this.#versionNow(entry)));
  }

  /**
   * Put a removed dish back as it was. The API has no undelete, so this adds it again and sets its number. Like any
   * dish still being saved, it takes no number until it has its id.
   */
  async #restore(entry: MealPlanEntryDto): Promise<void> {
    const recipe = entry.recipe ? { ...entry.recipe, servings: null } : undefined;
    const back = await this.#create(
      { date: entry.date, meal: entry.mealType },
      { recipeId: entry.recipe?.recipeId, recipe, customMealName: entry.customMealName ?? undefined, notes: entry.notes },
    ).saved;
    if (back && entry.servings != null) {
      await this.#write(back, (version) => store.setEntryServings(back.mealPlanId, back.entryId, entry.servings, version));
    }
  }

  /**
   * Move a whole meal, or one dish of it, to another day or another meal. When a whole meal lands on one that is
   * already there, the two trade places. `seen` is the meal as it was when a drag began: a change since then is
   * refused, not overwritten.
   */
  move(from: Slot, to: Slot, opts: { only?: number | null; seen?: MealPlanEntryDto[] } = {}): Promise<void> {
    return this.#track(this.#move(from, to, opts));
  }

  async #move(from: Slot, to: Slot, opts: { only?: number | null; seen?: MealPlanEntryDto[] }): Promise<void> {
    const only = opts.only ?? null;
    const leaving = (opts.seen ?? this.at(from)).filter((e) => only == null || e.entryId === only);
    const there = this.at(to);
    if (keyOf(from) === keyOf(to) || leaving.length === 0) return;
    const unsaved = [...leaving, ...there].filter((e) => e.entryId < 0);
    if (unsaved.length) {
      await Promise.all(unsaved.map((e) => this.#real(e)));
      const one = only == null ? null : this.idOf(only);
      if (one == null || one > 0) await this.#move(from, to, { only: one });
      return;
    }
    const saving = this.#numbersSaved([...leaving, ...there]);
    if (saving) await saving;
    const arriving = only == null ? there : [];
    // A dish in both stays where it is: the plan holds a recipe once per meal.
    const inBoth = (e: MealPlanEntryDto, others: MealPlanEntryDto[]): boolean =>
      e.recipe != null && others.some((o) => o.recipe?.recipeId === e.recipe?.recipeId);
    const steps = [
      ...leaving.filter((e) => !inBoth(e, there)).map((e) => ({ e, to, back: from })),
      ...arriving.filter((e) => !inBoth(e, leaving)).map((e) => ({ e, to: from, back: to })),
    ];
    if (steps.length === 0) return;
    const moved = await Promise.all(steps.map(async (s) => ({ ...s, e: await this.#moveTo(s.e, s.to) })));
    /** These dishes and no others: what was put beside them since stays where it is. */
    const putBack = () => Promise.all(moved.map(({ e, back }) => e && this.#moveTo(e, back)));
    if (moved.some(({ e }) => !e)) {
      await putBack(); // all of it or none: half a swap is two spoiled dinners. The store has said what failed.
      return;
    }
    const where = from.meal === to.meal ? weekdayLong(to.date) : slotName(to);
    this.#say(`Moved ${dishName(leaving[0])} to ${where}.`, () => void this.#track(putBack()));
  }

  /**
   * Cook a meal, or one dish of it, for `n`: every dish that has a number to set. The recipe's own number, or null,
   * means as the recipe is written, so it takes the plan's number off.
   */
  async setPeople(slot: Slot, n: number | null, only: number | null = null): Promise<void> {
    const dishes = this.#dishes(slot, only);
    for (const e of dishes) this.#asked.set(dishKey(e), n);
    await Promise.all(dishes.map((e) => this.#writing.get(dishKey(e))?.done ?? this.#writeNumber(e)));
  }

  /** Writes to the dish the number was set for, wherever it is by then, until the last number asked for is saved. */
  #writeNumber(dish: MealPlanEntryDto): Promise<void> {
    const key = dishKey(dish);
    let hurry = (): void => {};
    const wait = new Promise<void>((resolve) => {
      hurry = resolve;
      setTimeout(resolve, SETTLE_MS);
    });
    const write = async (): Promise<void> => {
      await wait;
      let entry: MealPlanEntryDto | null = dish;
      let sent: number | null | undefined;
      while (entry && this.#asked.get(key) !== sent) {
        const e: MealPlanEntryDto = entry;
        sent = this.#asked.get(key)!;
        const want = sent === e.recipe?.servings ? null : sent;
        if (e.servings !== want) entry = await this.#write(e, (version) => store.setEntryServings(e.mealPlanId, e.entryId, want, version));
      }
      this.#writing.delete(key);
      this.#asked.delete(key);
    };
    const done = this.#track(write());
    this.#writing.set(key, { done, hurry });
    return done;
  }

  /** Waits for the numbers just set on these dishes, so a move or a removal doesn't cross them. */
  #numbersSaved(entries: MealPlanEntryDto[]): Promise<unknown> | null {
    const writing = entries.flatMap((e) => this.#writing.get(dishKey(e)) ?? []);
    for (const w of writing) w.hurry();
    return writing.length ? Promise.all(writing.map((w) => w.done)) : null;
  }

  /** Open a dish's own page, carrying the number the plan cooks it for. */
  openRecipe(entry: MealPlanEntryDto, cook = false): void {
    if (!entry.recipe) return;
    const { recipeId, name, imagePath } = entry.recipe;
    known.set(recipeId, { name, imagePath });
    flight.recipeId = recipeId;
    flight.cook = cook;
    const people = this.people({ date: entry.date, meal: entry.mealType }, entry.entryId);
    void goto(resolve('/recipes/[id]', { id: String(recipeId) }) + (people ? `?for=${people}` : ''));
  }

  #say(message: string, undo: () => void): void {
    showToast({ message, kind: 'info', durationMs: UNDO_MS, action: { label: 'Undo', onClick: undo } });
  }
}

export const planner = new Planner();
