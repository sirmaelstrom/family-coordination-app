import { describe, expect, it } from 'vitest';
import { annotateSteps, parseSteps, type Run, type Step, type StepIngredient } from './steps.ts';
import { amountText, storedAmount } from './units.ts';

let id = 0;
const ing = (quantity: number | null, unit: string | null, name: string): StepIngredient => ({
  ingredientId: ++id,
  quantity,
  unit,
  name,
});
/** Amounts in [brackets], scaled originals in {braces}. */
const read = (runs: Run[]): string =>
  runs
    .map((r) => (r.kind === 'amount' ? ` [${r.text}]` : r.kind === 'scaled' ? `{${r.text}}` : r.text))
    .join('');
const plainly = (...steps: string[]): Step[] => steps.map((text) => ({ text, links: [] }));
const one = (step: string, ingredients: StepIngredient[], factor = 1): string =>
  read(annotateSteps(plainly(step), ingredients, factor)[0]);
const texts = (markdown: string | null): string[] => parseSteps(markdown).map((step) => step.text);

const CURRY = [
  ing(1.5, 'lb', 'Chicken thighs'),
  ing(1, null, 'Yellow onion'),
  ing(4, 'cloves', 'Garlic'),
  ing(1, 'tbsp', 'Fresh ginger'),
  ing(2, 'tbsp', 'Curry powder'),
  ing(1, 'can', 'Coconut milk'),
  ing(1, 'can', 'Diced tomatoes'),
  ing(1.5, 'cups', 'Basmati rice'),
];

describe('parseSteps', () => {
  it('takes one step per list item and joins wrapped lines', () => {
    expect(texts('1. Boil the **pasta**.\n   Salt it.\n2. Drain.')).toEqual(['Boil the pasta. Salt it.', 'Drain.']);
  });
  it('falls back to paragraphs, then to lines', () => {
    expect(texts('Boil.\n\nDrain\nwell.')).toEqual(['Boil.', 'Drain well.']);
    expect(texts('Boil.\nDrain.')).toEqual(['Boil.', 'Drain.']);
  });
  it('has no steps for a recipe without instructions', () => {
    expect(texts(null)).toEqual([]);
    expect(texts('  \n')).toEqual([]);
  });
  it('leaves headings out of the steps', () => {
    expect(texts('## Sauce\n1. Whisk.\n## Pasta\n2. Boil.')).toEqual(['Whisk.', 'Boil.']);
  });
});

describe('annotateSteps', () => {
  it('writes the scaled amount after each ingredient a step names', () => {
    expect(one('Add the garlic, ginger and curry powder.', CURRY, 1.5)).toBe(
      'Add the garlic [6 cloves], ginger [1 ½ tbsp] and curry powder [3 tbsp].',
    );
  });
  it('knows an ingredient by the one word a cook would use', () => {
    expect(one('Add the chicken, then the coconut milk and tomatoes.', CURRY)).toBe(
      'Add the chicken [1 ½ lb], then the coconut milk [1 can] and tomatoes [1 can].',
    );
  });
  it('shows a count with ×, and nothing for just one', () => {
    expect(one('Cook the onion.', CURRY)).toBe('Cook the onion.');
    expect(one('Cook the onion.', CURRY, 2)).toBe('Cook the onion [×2].');
  });
  it('tells an amount once in the recipe', () => {
    const runs = annotateSteps(plainly('Rinse the rice.', 'Serve over the rice.'), CURRY, 1);
    expect(runs.map(read)).toEqual(['Rinse the rice [1 ½ cups].', 'Serve over the rice.']);
  });
  it('halves "half the butter" and stays quiet on "the rest of the butter"', () => {
    const butter = [ing(4, 'tbsp', 'Butter')];
    const runs = annotateSteps(plainly('Fry in half the butter.', 'Add the rest of the butter.'), butter, 1);
    expect(runs.map(read)).toEqual(['Fry in half the butter [2 tbsp].', 'Add the rest of the butter.']);
  });
  it('adds nothing where the recipe already gives the amount', () => {
    expect(one('Use the juice of 1 lime and 2 tablespoons of oil.', [ing(2, null, 'Lime'), ing(4, 'tbsp', 'Olive oil')])).toBe(
      'Use the juice of 1 lime and 2 tablespoons of oil.',
    );
    expect(one('Add the other lime.', [ing(2, null, 'Lime')])).toBe('Add the other lime.');
  });
  it('scales the amounts the recipe wrote, and leaves times and sizes alone', () => {
    expect(one('Cook with 2 1/4 cups of water for 15 minutes in a 9x13 dish.', [], 2)).toBe(
      'Cook with {4 ½ cups} of water for 15 minutes in a 9x13 dish.',
    );
    expect(one('Stir in 3/4 cup of cream and 1/3 cup of stock.', [], 0.5)).toBe('Stir in {3\u20448 cup} of cream and {1\u20446 cup} of stock.');
  });
  it('keeps the number the recipe wrote when nothing is scaled', () => {
    expect(one('Add 3/8 teaspoon of salt, 1 1/2 cups of flour and 1.2 pounds of beans.', [])).toBe(
      'Add 3\u20448 teaspoon of salt, 1 ½ cups of flour and 1.2 pounds of beans.',
    );
  });
  it('scales a count the recipe wrote, with its plural', () => {
    const cake = [ing(2, null, 'Eggs'), ing(1, 'cup', 'Milk'), ing(1, 'can', 'Coconut milk'), ing(1, null, 'Yellow onion'), ing(3, null, 'Lemons')];
    expect(one('Add 2 eggs and 1 cup of milk.', cake, 2)).toBe('Add {4 }eggs and {2 cups} of milk.');
    expect(one('Whisk two large eggs.', cake, 1.5)).toBe('Whisk {3 large }eggs.');
    expect(one('Open 1 can of coconut milk.', cake, 2)).toBe('Open {2 cans of }coconut milk.');
    expect(one('Slice 1 onion.', cake, 3)).toBe('Slice {3 }onions.');
    expect(one('Beat 2 eggs.', cake, 0.5)).toBe('Beat {1 }egg.');
    expect(one('Juice 2 to 3 lemons.', cake, 2)).toBe('Juice {4 to 6 }lemons.');
  });
  it('leaves a count alone when it is not of the ingredient', () => {
    const cake = [ing(2, null, 'Eggs'), ing(8, 'tbsp', 'Butter')];
    expect(one('Beat in 1 egg at a time.', cake, 2)).toBe('Beat in 1 egg at a time.');
    expect(one('Whisk two eggs.', cake)).toBe('Whisk two eggs.');
    expect(one('After 5 minutes eggs should set.', cake, 2)).toContain('After 5 minutes eggs');
  });
  it('takes the ingredient the word names, not one it describes', () => {
    const stew = [ing(2, 'lb', 'Stewing beef'), ing(6, 'cups', 'Beef stock'), ing(2, null, 'Pie crusts')];
    expect(one('Brown the beef, then line the pie dish.', stew)).toBe('Brown the beef [2 lb], then line the pie dish.');
  });
  it('does not guess when two ingredients share the word', () => {
    expect(one('Whisk in the milk.', [ing(1, 'can', 'Coconut milk'), ing(1, 'cup', 'Whole milk')])).toBe('Whisk in the milk.');
  });
});

describe('amountText', () => {
  it('gives a written-out unit its plural', () => {
    expect(amountText(3.5, 'cup')).toBe('3 ½ cups');
    expect(amountText(1, 'slices')).toBe('1 slice');
    expect(amountText(2.5, 'lb')).toBe('2 ½ lb');
    expect(amountText(0.75, 'cup', 1.5)).toBe('1 1\u20448 cups');
    expect(amountText(1.99, 'lb')).toBe('2 lb');
    expect(amountText(0.375, 'tsp')).toBe('3\u20448 tsp');
    expect(amountText(3.75, 'cloves', 0.5)).toBe('2 cloves');
    expect(amountText(null, null)).toBe('');
  });
});

describe('storedAmount', () => {
  it('writes a fraction, and leaves one decimal as it was typed', () => {
    expect([0.5, 1.25, 0.33, 2.67, 0.13, 0.63].map((q) => storedAmount(q, null))).toEqual(['½', '1 ¼', '1\u20443', '2 2\u20443', '1\u20448', '5\u20448']);
    expect([0.1, 1.2, 0.05, 3].map((q) => storedAmount(q, null))).toEqual(['0.1', '1.2', '0.05', '3']);
  });
  it('reads a sum of rounded fractions as the nearest one', () => {
    expect(storedAmount(2.36, 'cups')).toBe('2 3\u20448 cups');
    expect([2.97, 4.04, 0.11, 1.083].map((q) => storedAmount(q, null))).toEqual(['3', '4', '1\u20448', '1 1\u20448']);
    expect(storedAmount(2.36, 'kg')).toBe('2.36 kg');
  });
  it('keeps a weight as it is on the packet, unless it is a fraction to the hundredth', () => {
    expect([1.05, 0.94, 1.45, 2.36].map((q) => storedAmount(q, 'lb'))).toEqual(['1.05 lb', '0.94 lb', '1.45 lb', '2.36 lb']);
    expect(storedAmount(10.58, 'oz')).toBe('10.58 oz');
    expect([0.33, 1.13, 2.01, 0.17].map((q) => storedAmount(q, 'lb'))).toEqual(['1\u20443 lb', '1 1\u20448 lb', '2 lb', '1\u20446 lb']);
  });
  it('writes that weight the same way in the recipe, and as a fraction once it is scaled', () => {
    expect(amountText(1.05, 'lb')).toBe('1.05 lb');
    expect(amountText(1.4, 'pounds')).toBe('1.4 pounds');
    expect(amountText(1.05, 'lb', 2)).toBe('2 1\u20448 lb');
  });
  it('has one cup, not one cups, when it reads as one', () => {
    expect(storedAmount(1.02, 'cups')).toBe('1 cup');
    expect(amountText(1.02, 'cups')).toBe('1 cup');
  });
  it('keeps metric amounts in decimals, and the plural', () => {
    expect(storedAmount(0.25, 'kg')).toBe('0.25 kg');
    expect(storedAmount(1.5, 'cup')).toBe('1 ½ cups');
    expect(amountText(1.1, 'kg')).toBe('1.1 kg');
    expect(amountText(1.3, 'kg', 0.5)).toBe('0.65 kg');
  });
});
