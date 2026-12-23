import { describe, expect, it } from 'vitest';
import { annotateSteps, byLink, parseSteps, type StepIngredient } from './steps.ts';

const CHICKEN: StepIngredient = { ingredientId: 1, name: 'Chicken thighs', quantity: 2, unit: 'lb' };
/** One step as it is shown, each link written {label -> address}. */
const shown = (markdown: string, factor = 1, ingredients: StepIngredient[] = []): string =>
  annotateSteps(parseSteps(markdown), ingredients, factor)
    .flatMap((runs) => byLink(runs))
    .map(({ href, runs }) => {
      const text = runs.map((r) => (r.kind === 'amount' ? ` ${r.text}` : r.text)).join('');
      return href ? `{${text} -> ${href}}` : text;
    })
    .join('');

describe('links in a step', () => {
  it('can be tapped, with the words around them as they were', () => {
    expect(shown('1. Make [this roux](https://example.com/roux) first.')).toBe('Make {this roux -> https://example.com/roux} first.');
    expect(shown('See <https://example.com/video>.')).toBe('See {https://example.com/video -> https://example.com/video}.');
    expect(shown('[One](https://a.example/) or [two](http://b.example/x "Title")')).toBe(
      '{One -> https://a.example/} or {two -> http://b.example/x}',
    );
  });
  it('keep an address that looks like markdown or has brackets in it', () => {
    expect(shown('Fold **[the _dough_](https://example.com/_a_/*b*?q=(c)&d=__e__)** twice.')).toBe(
      'Fold {the dough -> https://example.com/_a_/*b*?q=(c)&d=__e__} twice.',
    );
  });
  it('go to web pages only; anything else is its words', () => {
    expect(shown('[Tap](javascript:alert(1)) [me](/settings) [or](data:text/html,x) [write](mailto:a@example.com).')).toBe('Tap me or write.');
    expect(shown('![A photo](https://example.com/p.jpg) Stir.')).toBe('Stir.');
  });
  it('keep the amounts beside and inside them right at every scale', () => {
    expect(shown('Brown the [chicken thighs](https://example.com/c) in 2 [cups](https://example.com/u) of stock.', 1, [CHICKEN])).toBe(
      'Brown the {chicken thighs -> https://example.com/c} 2 lb in {2 cups -> https://example.com/u} of stock.',
    );
    expect(shown('Brown the [chicken thighs](https://example.com/c) in 2 [cups](https://example.com/u) of stock.', 2, [CHICKEN])).toBe(
      'Brown the {chicken thighs -> https://example.com/c} 4 lb in {4 cups -> https://example.com/u} of stock.',
    );
  });
  it('are not read for ingredients in the address itself', () => {
    expect(shown('See <https://example.com/chicken-thighs>. Brown the chicken thighs.', 1, [CHICKEN])).toBe(
      'See {https://example.com/chicken-thighs -> https://example.com/chicken-thighs}. Brown the chicken thighs 2 lb.',
    );
  });
  it('are one link each, with an ingredient and its amount inside', () => {
    const [runs] = annotateSteps(parseSteps('Try [crisp chicken thighs with 1 cup of rice](https://example.com/x) tonight.'), [CHICKEN], 1);
    expect(byLink(runs).map((part) => [part.href != null, part.runs.map((r) => r.text).join('|')])).toEqual([
      [false, 'Try '],
      [true, 'crisp |chicken thighs|2 lb| with 1 cup of rice'],
      [false, ' tonight.'],
    ]);
  });
});
