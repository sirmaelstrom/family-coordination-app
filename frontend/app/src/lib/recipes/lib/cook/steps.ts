// Turns a recipe's markdown into cooking steps, and writes the amount each step needs into its sentence.
// Rune-free so vitest reaches it.

import { amountText, isUnit, unitFor } from './units.ts';
import { formatScaledQuantity } from '../quantity.ts';

export interface StepIngredient {
  ingredientId: number;
  name: string;
  quantity: number | null;
  unit: string | null;
}

/** A run of a step's sentence. `amount` runs are written by the app, not by the recipe. */
export type Run =
  | { kind: 'text'; text: string }
  | { kind: 'ingredient'; text: string }
  | { kind: 'amount'; text: string }
  | { kind: 'scaled'; text: string };

const LIST_ITEM = /^\s{0,3}(?:\d+[.)]|[-*+])\s+(.*)$/;
const HEADING = /^#{1,6}\s+(.*)$/;

function plain(markdown: string): string {
  return markdown
    .replace(/!\[[^\]]*\]\([^)]*\)/g, '')
    .replace(/\[([^\]]+)\]\([^)]*\)/g, '$1')
    .replace(/(\*\*|__)(.+?)\1/g, '$2')
    .replace(/(^|[^\w*])\*([^*\n]+)\*/g, '$1$2')
    .replace(/(^|[^\w_])_([^_\n]+)_(?!\w)/g, '$1$2')
    .replace(/`([^`]+)`/g, '$1')
    .replace(/\\([\\`*_{}[\]()#+.!-])/g, '$1')
    .replace(/\s+/g, ' ')
    .trim();
}

/** One entry per step: list items, or paragraphs when the recipe has no list, or lines when it is one block. */
export function parseSteps(markdown: string | null): string[] {
  const lines = (markdown ?? '').replace(/\r\n?/g, '\n').split('\n');
  if (lines.some((l) => LIST_ITEM.test(l))) {
    const steps: string[] = [];
    let open = false;
    for (const line of lines) {
      const item = LIST_ITEM.exec(line);
      if (item) {
        steps.push(item[1]);
        open = true;
      } else if (!line.trim() || HEADING.test(line)) {
        open = open && !HEADING.test(line);
      } else if (open || /^\s{2,}/.test(line)) {
        steps[steps.length - 1] = `${steps.at(-1) ?? ''} ${line.trim()}`;
      } else {
        steps.push(line);
      }
    }
    return steps.map(plain).filter(Boolean);
  }
  const body = lines.filter((l) => !HEADING.test(l)).join('\n');
  const paragraphs = body.split(/\n\s*\n/).filter((p) => p.trim());
  const parts = paragraphs.length > 1 ? paragraphs : body.split('\n');
  return parts.map(plain).filter(Boolean);
}

/** Words that describe an ingredient without naming it: on their own they match the wrong thing in a step. */
const DESCRIBING = new Set(
  (
    'a an and of or the with for in to fresh dried ground grated chopped diced sliced crushed minced shredded frozen cooked ' +
    'raw ripe whole half large medium small extra virgin light dark heavy sour sweet hot cold warm plain unsalted salted ' +
    'red yellow white black green gold brown baby cherry top round boneless skinless lean smoked roasted toasted rolled ' +
    'powder fillets fillet thighs thigh breast breasts roast leaves leaf sauce paste juice sticks crusts buns balls cube cubes ' +
    'all purpose baking bell stewing sheet style quality good pie pizza'
  ).split(' '),
);

function singular(word: string): string {
  if (word.length <= 3) return word;
  if (/(oes|ches|shes|sses|xes)$/.test(word)) return word.slice(0, -2);
  if (word.endsWith('ies') && word.length > 5) return `${word.slice(0, -3)}y`;
  return word.endsWith('s') && !word.endsWith('ss') ? word.slice(0, -1) : word;
}

const words = (text: string): string[] =>
  text
    .toLowerCase()
    .replace(/\([^)]*\)/g, ' ')
    .split(/[^\p{L}’']+/u)
    .filter(Boolean)
    .map(singular);

interface Name {
  ingredient: StepIngredient;
  phrase: string[];
}

/**
 * The word sequences that mean each ingredient. A single word counts only when one ingredient alone owns it, or
 * when it is the last word of just one: "beef" is the stewing beef, not the beef stock.
 */
function namesOf(ingredients: StepIngredient[]): Name[] {
  const describing = new Set([...DESCRIBING].map(singular));
  const owners = new Map<string, Set<number>>();
  const split = ingredients.map((ingredient) => ({ ingredient, all: words(ingredient.name.split(',')[0]) }));
  for (const { ingredient, all } of split) {
    for (const w of new Set(all)) {
      const ids = owners.get(w) ?? new Set();
      owners.set(w, ids.add(ingredient.ingredientId));
    }
  }
  const names: Name[] = [];
  for (const { ingredient, all } of split) {
    if (all.length === 0) continue;
    names.push({ ingredient, phrase: all });
    if (all.length === 1) continue;
    for (let n = all.length - 1; n >= 2; n--) names.push({ ingredient, phrase: all.slice(-n) });
    for (const w of new Set(all)) {
      const heads = split.filter((s) => s.all.at(-1) === w);
      const mine = owners.get(w)?.size === 1 || (heads.length === 1 && heads[0].ingredient === ingredient);
      if (!describing.has(w) && mine) names.push({ ingredient, phrase: [w] });
    }
  }
  return names.sort((a, b) => b.phrase.length - a.phrase.length);
}

/** Longest edible form of a count: "×6" beside a plain "eggs", so it can't be read as part of the sentence. */
function writtenAmount(ingredient: StepIngredient, factor: number): string | null {
  const { quantity, unit } = ingredient;
  if (quantity == null) return null;
  if (unit) return amountText(quantity, unit, factor);
  const count = quantity * factor;
  return count === 1 ? null : `×${amountText(quantity, null, factor)}`;
}

const MEASURE = 'cups?|tablespoons?|teaspoons?|tbsp|tsp|pounds?|lbs?|ounces?|oz|quarts?|pints?|liters?|litres?|ml|kg|g';
const NUMBER = '\\d+\\s+\\d+\\/\\d+|\\d+\\/\\d+|\\d*\\.\\d+|\\d+';
const MEASURED = new RegExp(`(?<![\\w/.-])(${NUMBER})\\s+(${MEASURE})(?![\\w-])`, 'gi');

function toNumber(text: string): number {
  return text
    .trim()
    .split(/\s+/)
    .reduce((sum, part) => {
      const [a, b] = part.split('/').map(Number);
      return sum + (b ? a / b : a);
    }, 0);
}

const DRAWN: Record<string, string> = { '1/2': '½', '1/4': '¼', '3/4': '¾' };
/** The same number, with its fraction drawn as one: "2 1/4" is "2 ¼", and "1.2" stays. */
const drawn = (number: string): string => number.replace(/\d+\/\d+$/, (f) => DRAWN[f] ?? f.replace('/', '\u2044'));

/** Amounts the recipe itself wrote into the sentence ("2 1/4 cups of water") move with the scale too. */
function scaleWritten(text: string, factor: number): Run[] {
  if (factor === 1) return [{ kind: 'text', text: text.replace(MEASURED, (_, n: string, unit: string) => `${drawn(n)} ${unit}`) }];
  const runs: Run[] = [];
  let at = 0;
  for (const m of text.matchAll(MEASURED)) {
    if (m.index > at) runs.push({ kind: 'text', text: text.slice(at, m.index) });
    runs.push({ kind: 'scaled', text: amountText(toNumber(m[1]), m[2], factor) });
    at = m.index + m[0].length;
  }
  if (at < text.length) runs.push({ kind: 'text', text: text.slice(at) });
  return runs;
}

const IN_WORDS = ['zero', 'one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten', 'eleven', 'twelve'];
const COUNT = `${NUMBER}|${IN_WORDS.slice(1).join('|')}`;
/** "2 ", "2 to 3 large ", "two cans of ", right before an ingredient. */
const COUNTED = new RegExp(`(?<![\\w/.-])(?:(${COUNT})(\\s*(?:to|or|-|–)\\s*))?(${COUNT})(?:\\s+([\\p{L}]+))?\\s+(?:of\\s+)?(?:the\\s+)?$`, 'iu');
/** A number before one of these counts something else, or nothing. */
const NOT_COUNTED = new RegExp(`^(?:${MEASURE}|minutes?|mins?|hours?|hrs?|seconds?|days?|degrees?|inch(?:es)?|cm|times?|sides?|parts?|layers?|batch(?:es)?|people|and|or|to|then|with|in|into|for|at|on|the)$`, 'i');

const countOf = (text: string): number => (IN_WORDS.indexOf(text.toLowerCase()) + 1 || toNumber(text) + 1) - 1;

function plural(word: string): string {
  if (/[^aeiou]y$/i.test(word)) return `${word.slice(0, -1)}ies`;
  return word + (/(s|x|z|ch|sh|o)$/i.test(word) ? 'es' : 's');
}

/** A count the recipe wrote before an ingredient: where it starts, and how it reads at this scale. */
interface Count {
  start: number;
  text: string;
  /** What the ingredient's last word becomes: "1 egg" for two is "2 eggs". */
  name: (word: string) => string;
}

function countBefore(step: string, start: number, end: number, factor: number): Count | null {
  const before = step.slice(0, start);
  const m = COUNTED.exec(before);
  if (!m || (m[4] && NOT_COUNTED.test(m[4])) || /^\s+at a time/i.test(step.slice(end))) return null;
  const [all, low, range = '', high, middle] = m;
  const was = countOf(high);
  const now = was * factor;
  const container = middle != null && isUnit(middle);
  const rest = all.slice((low ?? '').length + range.length + high.length);
  return {
    start: m.index,
    text:
      (low ? formatScaledQuantity(countOf(low) * factor) + range : '') +
      formatScaledQuantity(now) +
      (container ? rest.replace(middle, unitFor(now, middle)) : rest),
    name: (word) => {
      if (container || was > 1 === now > 1) return word;
      return now > 1 ? plural(word) : singular(word);
    },
  };
}

/**
 * Each step as runs, with an amount after the first mention of every ingredient. No amount is written where it
 * would be wrong or already there: "the rest of the butter", "the other lime", "2 tablespoons of oil". "Half the
 * butter" gets half of it.
 */
export function annotateSteps(steps: string[], ingredients: StepIngredient[], factor: number): Run[][] {
  const names = namesOf(ingredients);
  const told = new Set<number>();
  return steps.map((step) => {
    const tokens = [...step.matchAll(/[\p{L}’']+/gu)].map((m) => ({
      word: singular(m[0].toLowerCase()),
      start: m.index,
      end: m.index + m[0].length,
    }));
    const hits: { start: number; end: number; amount: string | null; count: Count | null }[] = [];
    for (let i = 0; i < tokens.length; i++) {
      const name = names.find(({ phrase }) => phrase.every((w, k) => tokens[i + k]?.word === w));
      if (!name) continue;
      const last = tokens[i + name.phrase.length - 1];
      const before = step.slice(Math.max(0, tokens[i].start - 40), tokens[i].start).toLowerCase();
      const { ingredientId } = name.ingredient;
      const rest = /\b(rest of|remaining|other|more|extra|some|little)\s+(the\s+)?([\p{L}]+\s+)?$/u.test(before);
      const counted = /(\d|½|¼|¾|⅓|⅔)\s*([\p{L}]+\s+)?(of\s+)?(the\s+)?([\p{L}]+\s+)?$/u.test(before);
      const count = countBefore(step, tokens[i].start, last.end, factor);
      const half = /\bhalf\s+(of\s+)?(the\s+)?([\p{L}]+\s+)?$/u.test(before);
      let amount: string | null = null;
      if (!rest && !counted && !count && !told.has(ingredientId)) {
        amount = writtenAmount(name.ingredient, half ? factor / 2 : factor);
      }
      if (!half || rest) told.add(ingredientId);
      hits.push({ start: tokens[i].start, end: last.end, amount, count: factor === 1 ? null : count });
      i += name.phrase.length - 1;
    }
    const runs: Run[] = [];
    let at = 0;
    for (const hit of hits) {
      const upTo = hit.count?.start ?? hit.start;
      if (upTo > at) runs.push(...scaleWritten(step.slice(at, upTo), factor));
      if (hit.count) runs.push({ kind: 'scaled', text: hit.count.text });
      const name = step.slice(hit.start, hit.end);
      runs.push({ kind: 'ingredient', text: hit.count ? name.replace(/[\p{L}’']+$/u, hit.count.name) : name });
      if (hit.amount) runs.push({ kind: 'amount', text: hit.amount });
      at = hit.end;
    }
    if (at < step.length) runs.push(...scaleWritten(step.slice(at), factor));
    return runs;
  });
}
