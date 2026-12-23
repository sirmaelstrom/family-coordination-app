// Setting dish names. They are the family's own words, from "Leftovers" to a sentence, and must always be readable in
// full, so the size comes from the box.

/** Literata's letters at this weight, in ems, rounded up. A letter that is not here counts as OTHER. */
const EMS = new Map(
  Object.entries({ 0.34: "ijl'\u2019-\u2011.,", 0.41: 'ftI', 0.53: 'crszJ', 0.61: 'abegovxyS', 0.68: 'dhknpquBCEFLPZ', 0.77: 'ADGKQORTUVXY', 0.83: 'HN', 0.9: 'w', 0.98: 'mM', 1.09: 'W' })
    .flatMap(([ems, letters]) => [...letters].map((c) => [c, Number(ems)] as const)),
);
const OTHER = 0.62;
const SPACE = 0.26;
const LEADING = 1.06;

const emsOf = (word: string): number => [...word].reduce((sum, c) => sum + (EMS.get(c) ?? OTHER), 0);

const VOWEL = /[aeiouyà-æè-ïò-öø-ý]/i;
const CONSONANT = /[b-df-hj-np-tv-xzçñß]/i;
/** Two consonants that start a syllable together, or are one sound. */
const TOGETHER = /^(?:[bcfgkp][lr]|[dt]r|[cgpst]h|wh|ck|s[cklmnpqtw]|qu|tw|ng)$/i;

/** A long word with soft hyphens where it may break: "straw-ber-ries", "chimi-changas". */
function softened(word: string): string {
  const letters = [...word];
  let out = '';
  let since = 0;
  letters.forEach((c, i) => {
    const [before, after, next] = [letters[i - 1] ?? '', letters[i + 1] ?? '', letters[i + 2] ?? ''];
    const starts = CONSONANT.test(c) && (VOWEL.test(after) || (TOGETHER.test(c + after) && VOWEL.test(next)));
    const ends = CONSONANT.test(before) ? since >= 3 && !TOGETHER.test(before + c) : since >= 5 && VOWEL.test(before);
    if (starts && ends && letters.length - i >= 3) {
      out += '\u00ad';
      since = 0;
    }
    out += c;
    since++;
  });
  return out;
}

/**
 * A dish name ready to be set in lines at least `line` ems wide. A short compound stays whole ("Two-bean chili" breaks
 * after "bean", not after its hyphen), and a word too long for the line breaks with a hyphen. The browser's own
 * hyphens leave capitalized words alone, and a dish starts with one.
 */
export function typeset(name: string, line = 11): string {
  return name.replace(/[^\s]+/g, (word) => {
    if (emsOf(word) > line) return word.split('-').map((part) => (emsOf(part) > line ? softened(part) : part)).join('-');
    return word.length <= 14 ? word.replaceAll('-', '\u2011') : word;
  });
}

/** How many lines words of these widths take, with `space` between them. */
function linesAt(words: number[], line: number, space: number): number {
  let lines = 1;
  let used = 0;
  for (const word of words) {
    if (used > 0 && used + space + word > line) {
      lines++;
      used = word;
    } else {
      used += (used > 0 ? space : 0) + word;
    }
  }
  return lines;
}

/** The size, in px, that makes a passage fill most of a box without breaking `tokens`, between two limits. */
export function fitText(tokens: string[], width: number, height: number, smallest: number, largest: number): number {
  const lengths = tokens.map((t) => t.length);
  const longest = Math.max(...lengths, 1);
  for (let px = largest; px > smallest; px--) {
    const perLine = Math.floor(width / (px * 0.5));
    if (longest <= perLine && linesAt(lengths, perLine, 1) * px * 1.32 <= height) return px;
  }
  return smallest;
}

/** The space around a card's words, in px. */
export const padOf = (width: number): number => Math.min(26, Math.max(12, width * 0.06));

/** The largest size, in px, at which the whole name fits a box without breaking a word. */
export function fitName(name: string, width: number, height: number, pad = padOf(width)): number {
  if (!width || !height) return 16;
  const [w, h] = [width - pad * 2, height - pad * 2];
  const words = typeset(name, Infinity).trim().split(/\s+/).map(emsOf);
  const longest = Math.max(...words);
  for (let px = Math.min(76, Math.round(width * 0.17)); px > 13; px--) {
    if (longest * px <= w && linesAt(words, w / px, SPACE) * px * LEADING <= h) return px;
  }
  return 13;
}
