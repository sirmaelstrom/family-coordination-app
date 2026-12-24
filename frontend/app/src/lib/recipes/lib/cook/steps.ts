// Turns a recipe's markdown into cooking steps, and writes the amount each step needs into its sentence.
// Rune-free so vitest reaches it.

import { amountText, isUnit, unitFor } from './units.ts';
import { formatScaledQuantity } from '../quantity.ts';
import { webAddress } from '../web-address.ts';

export interface StepIngredient {
  ingredientId: number;
  name: string;
  quantity: number | null;
  unit: string | null;
}

/** One step's words, without its markdown, and which of them the recipe made a link. */
export interface Step {
  text: string;
  links: { start: number; end: number; href: string }[];
}

/** A run of a step's sentence. `amount` runs are written by the app, not by the recipe. */
export interface Run {
  kind: 'text' | 'ingredient' | 'amount' | 'scaled';
  text: string;
  href?: string;
}

const LIST_ITEM = /^\s{0,3}(?:\d+[.)]|[-*+])\s+(.*)$/;
const HEADING = /^#{1,6}\s+(.*)$/;

/** `<https://...>`, or `[words](address "title")`, where the address may have a pair of brackets in it. */
const LINK = /<(https?:\/\/[^\s<>]+)>|\[([^\]]+)\]\(((?:[^()]|\([^()]*\))*)\)/gi;
/** Where a link starts and ends, while the rest of the markdown is taken off. */
const STARTS = '\uE000';
const ENDS = '\uE001';
/** Around the number of an address the step shows, whose _ and * are its own. */
const ADDRESS = '\uE002';
/** An address in the sentence, without the punctuation after it. */
const BARE = /https?:\/\/[^\s<>`\\\uE000-\uE002]*[^\s<>`\\*_~?!.,:;'")\]}\uE000-\uE002]/gi;
/** Emphasis. A * or _ right after an address may end it, but is never where it starts. */
const STRONG = /(?<!\uE002[^\s\w]{0,99})(\*\*|__)(.+?)\1/g;
const STARRED = /(?<![\w*]|\uE002[^\s\w]{0,99})\*([^*\n]+)\*/g;
const UNDERLINED = /(?<![\w_]|\uE002[^\s\w]{0,99})_([^_\n]+)_(?!\w)/g;

function plain(markdown: string): Step {
  const hrefs: string[] = [];
  const addresses: string[] = [];
  const keep = (address: string): string => ADDRESS + (addresses.push(address) - 1) + ADDRESS;
  const marked = markdown
    .replace(/[\uE000-\uE002]/g, '')
    .replace(/!\[[^\]]*\]\([^)]*\)/g, '')
    .replace(LINK, (_, address: string | undefined, label: string, target: string) => {
      const href = webAddress(address ?? target.trim().split(/\s/)[0].replace(/^<|>$/g, ''));
      const shown = address ? keep(address) : label;
      if (!href) return shown;
      hrefs.push(href);
      return STARTS + shown + ENDS;
    })
    .replace(BARE, keep)
    .replace(STRONG, '$2')
    .replace(STARRED, '$1')
    .replace(UNDERLINED, '$1')
    .replace(/`([^`]+)`/g, '$1')
    .replace(/\\([\\`*_{}[\]()#+.!-])/g, '$1')
    .replace(/\s+/g, ' ')
    .trim();
  const step: Step = { text: '', links: [] };
  let start = 0;
  for (const part of marked.split(/([\uE000\uE001])/)) {
    if (part === STARTS) start = step.text.length;
    else if (part === ENDS) step.links.push({ start, end: step.text.length, href: hrefs[step.links.length] });
    else step.text += part.replace(/\uE002(\d+)\uE002/g, (_, n: string) => addresses[Number(n)]);
  }
  return step;
}

/** One entry per step: list items, or paragraphs when the recipe has no list, or lines when it is one block. */
export function parseSteps(markdown: string | null): Step[] {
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
    return steps.map(plain).filter((step) => step.text);
  }
  const body = lines.filter((l) => !HEADING.test(l)).join('\n');
  const paragraphs = body.split(/\n\s*\n/).filter((p) => p.trim());
  const parts = paragraphs.length > 1 ? paragraphs : body.split('\n');
  return parts.map(plain).filter((step) => step.text);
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

/** Puts a step's runs together. Each says which stretch of the step it stands for, which is how a link finds it. */
class Sentence {
  readonly runs: Run[] = [];

  constructor(
    private readonly step: Step,
    private readonly factor: number,
  ) {}

  add(kind: Run['kind'], text: string, start: number, end: number): void {
    const href = this.step.links.find((l) => l.start < end && start < l.end)?.href;
    const last = this.runs.at(-1);
    if (kind === 'text' && last?.kind === 'text' && last.href === href) last.text += text;
    else this.runs.push(href ? { kind, text, href } : { kind, text });
  }

  /** The recipe's words, cut where a link starts or ends. */
  #words(from: number, to: number): void {
    const cuts = this.step.links.flatMap((l) => [l.start, l.end]).filter((at) => at > from && at < to);
    let start = from;
    for (const end of [...cuts, to]) {
      if (end > start) this.add('text', this.step.text.slice(start, end), start, end);
      start = end;
    }
  }

  /** The recipe's words, with any amount it wrote among them ("2 1/4 cups of water") moved with the scale. */
  write(from: number, to: number): void {
    let at = from;
    for (const m of this.step.text.slice(from, to).matchAll(MEASURED)) {
      const start = from + m.index;
      const end = start + m[0].length;
      this.#words(at, start);
      if (this.factor === 1) this.add('text', `${drawn(m[1])} ${m[2]}`, start, end);
      else this.add('scaled', amountText(toNumber(m[1]), m[2], this.factor), start, end);
      at = end;
    }
    this.#words(at, to);
  }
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
export function annotateSteps(steps: Step[], ingredients: StepIngredient[], factor: number): Run[][] {
  const names = namesOf(ingredients);
  const told = new Set<number>();
  return steps.map((written) => {
    const step = written.text;
    // An address is no place to find an ingredient: "example.com/chicken-thighs".
    const sentenceOnly = step.replace(/https?:\/\/\S+/gi, (address) => ' '.repeat(address.length));
    const tokens = [...sentenceOnly.matchAll(/[\p{L}’']+/gu)].map((m) => ({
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
    const sentence = new Sentence(written, factor);
    let at = 0;
    for (const hit of hits) {
      const upTo = hit.count?.start ?? hit.start;
      sentence.write(at, upTo);
      if (hit.count) sentence.add('scaled', hit.count.text, upTo, hit.start);
      const name = step.slice(hit.start, hit.end);
      sentence.add('ingredient', hit.count ? name.replace(/[\p{L}’']+$/u, hit.count.name) : name, hit.start, hit.end);
      if (hit.amount) sentence.add('amount', hit.amount, hit.end, hit.end);
      at = hit.end;
    }
    sentence.write(at, step.length);
    return sentence.runs;
  });
}

/** Runs next to each other in the same link, together: a label is one thing to tap, whatever is in it. */
export function byLink(runs: Run[]): { href?: string; runs: Run[] }[] {
  const parts: { href?: string; runs: Run[] }[] = [];
  for (const run of runs) {
    const last = parts.at(-1);
    if (last && last.href === run.href) last.runs.push(run);
    else parts.push({ href: run.href, runs: [run] });
  }
  return parts;
}
