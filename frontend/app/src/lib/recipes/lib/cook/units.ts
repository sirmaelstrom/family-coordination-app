import { formatScaledQuantity } from '../quantity.ts';

/** Units written out in full, so they take a plural: "1 cup", "3 ½ cups". Abbreviations (lb, tbsp) do not. */
const PLURAL: Record<string, string> = {
  ball: 'balls',
  bottle: 'bottles',
  box: 'boxes',
  bunch: 'bunches',
  can: 'cans',
  carton: 'cartons',
  clove: 'cloves',
  cup: 'cups',
  head: 'heads',
  jar: 'jars',
  loaf: 'loaves',
  ounce: 'ounces',
  pack: 'packs',
  package: 'packages',
  pinch: 'pinches',
  pint: 'pints',
  pound: 'pounds',
  quart: 'quarts',
  roll: 'rolls',
  slice: 'slices',
  sprig: 'sprigs',
  stalk: 'stalks',
  stick: 'sticks',
  tablespoon: 'tablespoons',
  teaspoon: 'teaspoons',
  tub: 'tubs',
};
const SINGULAR = new Map(Object.entries(PLURAL).map(([one, many]) => [many, one]));

export const isUnit = (word: string): boolean => word.toLowerCase() in PLURAL || SINGULAR.has(word.toLowerCase());

/** The unit as it reads after `quantity`. A unit this list does not know is left as the person wrote it. */
export function unitFor(quantity: number, unit: string): string {
  const key = unit.toLowerCase();
  if (quantity > 1) return PLURAL[key] ?? unit;
  return SINGULAR.get(key) ?? unit;
}

/** Written the way quantity.ts writes them: the app's font draws an eighth only from its own digits. */
const EIGHTHS = ['', '1\u20448', '¼', '3\u20448', '½', '5\u20448', '¾', '7\u20448'];

const MEASURED = new Set(['cup', 'ounce', 'pint', 'pound', 'quart', 'tablespoon', 'teaspoon']);

const METRIC = new Set('g gram grams kg kilogram kilograms mg ml milliliter milliliters millilitre millilitres cl dl l liter liters litre litres'.split(' '));
/** Written in decimals: "1.1 kg". */
const isMetric = (unit: string | null): boolean => unit != null && METRIC.has(unit.toLowerCase());

const WEIGHED = new Set('lb lbs pound pounds oz ounce ounces'.split(' '));
/** Bought by the scale, which reads in hundredths: "1.05 lb". */
const isWeighed = (unit: string | null): boolean => unit != null && WEIGHED.has(unit.toLowerCase());

/** Cloves, cans and eggs are counted: "2 cloves" is what anyone does with 1 ⅞ of them. */
function isCounted(unit: string | null): boolean {
  if (!unit) return true;
  const one = SINGULAR.get(unit.toLowerCase()) ?? unit.toLowerCase();
  return one in PLURAL && !MEASURED.has(one);
}

/**
 * `formatScaledQuantity`, with its leftover decimals written as the nearest eighth ("1 1/8", not "1.13"). Something
 * counted goes to the nearest quarter, and a metric amount stays in decimals.
 */
function numberText(quantity: number, unit: string | null): string {
  if (isMetric(unit)) return String(Math.round(quantity * 100) / 100);
  const counted = isCounted(unit);
  const text = formatScaledQuantity(quantity);
  const leftover = counted ? /\.|\u2044[68]$/ : /\./;
  if (!leftover.test(text) || quantity < (counted ? 0.2 : 0.1)) return text;
  const eighths = counted ? Math.max(2, Math.round(quantity * 4) * 2) : Math.round(quantity * 8);
  const whole = Math.floor(eighths / 8);
  return [whole || '', EIGHTHS[eighths % 8]].filter(Boolean).join(' ');
}

const FRACTIONS: [number, string][] = [
  ...EIGHTHS.map((text, i): [number, string] => [i / 8, text]),
  [1, ''],
  [1 / 3, '1\u20443'],
  [2 / 3, '2\u20443'],
];
const WEIGHT_FRACTIONS: [number, string][] = [...FRACTIONS, [1 / 6, '1\u20446'], [5 / 6, '5\u20446']];

const withUnit = (number: string, quantity: number, unit: string | null): string =>
  unit ? `${number} ${unitFor(number === '1' ? 1 : quantity, unit)}` : number;

/**
 * An amount as it was stored, to buy by. One decimal is what somebody typed ("1.2 lb") and stays. Two or three are a
 * fraction the server rounded or a sum of them (0.63, 2.36), and read as the nearest one. A weight is only a fraction
 * when it is one to the hundredth: "1.05 lb" is on the packet.
 */
export function storedAmount(quantity: number, unit: string | null): string {
  const hundredths = Math.round(quantity * 100);
  const weighed = isWeighed(unit);
  const typed = !weighed && hundredths % 10 === 0 && hundredths % 100 !== 50;
  let number = String(hundredths / 100);
  if (!typed && quantity >= 0.1 && !isMetric(unit)) {
    const whole = Math.trunc(quantity);
    const off = ([value]: [number, string]): number => Math.abs(quantity - whole - value);
    const nearest = (weighed ? WEIGHT_FRACTIONS : FRACTIONS).reduce((best, f) => (off(f) < off(best) ? f : best));
    const [value, text] = nearest;
    if (!weighed || off(nearest) < 0.0105) number = [whole + Math.floor(value) || '', text].filter(Boolean).join(' ');
  }
  return withUnit(number, quantity, unit);
}

/** "3 ½ cups", "1 ⅞ lb", "12"; empty when there is no quantity. A weight nobody scaled stays as it was written. */
export function amountText(quantity: number | null, unit: string | null, factor = 1): string {
  if (quantity == null) return unit ?? '';
  if (factor === 1 && isWeighed(unit)) return storedAmount(quantity, unit);
  const scaled = quantity * factor;
  return withUnit(numberText(Math.round(scaled * 1000) / 1000, unit), scaled, unit);
}
