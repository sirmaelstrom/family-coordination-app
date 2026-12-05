// Architecture guard for the one-HTTP-boundary invariant (quest 79aa83e7,
// council round-1 amendment): raw fetch() lives ONLY in #lib/api/client.ts,
// and the on401 escape hatch is used only by its named policy owners.
// Comments (JS AND HTML — a .svelte prose comment saying "no new fetch (M7)"
// tripped the first version of this scan) and string literals are stripped
// before scanning; test files are excluded (mocks may do what production
// must not).
import { describe, expect, it } from 'vitest';

const SOURCES = import.meta.glob('/src/**/*.{ts,svelte}', {
  query: '?raw',
  import: 'default',
  eager: true,
}) as Record<string, string>;

const FETCH_ALLOWED = new Set(['src/lib/api/client.ts']);
const ON401_ALLOWED = new Set([
  'src/lib/api/client.ts',
  'src/lib/session.svelte.ts',
  'src/lib/presence.svelte.ts',
]);

const ME_FETCH_ALLOWED = new Set(['src/lib/session.svelte.ts']);

/** Strip comments only (keep string literals so URL/import guards can inspect them). */
function stripComments(src: string): string {
  return src
    .replace(/<!--[\s\S]*?-->/g, '')
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/\/\/[^\n]*/g, '');
}

/** Strip comments (JS + HTML) and string/template literals so prose can't trip the scan. */
function codeOnly(src: string): string {
  return stripComments(src)
    .replace(/`(?:\\.|[^`\\])*`/g, '``')
    .replace(/'(?:\\.|[^'\\\n])*'/g, "''")
    .replace(/"(?:\\.|[^"\\\n])*"/g, '""');
}

const API_ME_URL_RE = /['"`]\/api\/me(?:[/?#]|['"`])/;
const RETIRED_DOLLAR_LIB_RE = /\bfrom\s+['"]\$lib(?:\/|['"])/;
const RETIRED_APP_PATHS_BASE_RE = /\bimport\s*\{[^}]*\bbase\b[^}]*\}\s*from\s+['"]\$app\/paths['"]/;

describe('one HTTP boundary & M8/Kit-3 frontend contracts (architecture guard)', () => {
  const files = Object.entries(SOURCES)
    .filter(([path]) => !/\.test\.ts$/.test(path))
    .map(([path, src]) => ({
      rel: path.replace(/^\//, ''),
      code: codeOnly(src),
      noComments: stripComments(src),
    }));

  it('scans a real corpus (a guard over zero input would read as a pass)', () => {
    expect(files.length).toBeGreaterThan(100);
  });

  it('raw fetch() appears only in #lib/api/client.ts', () => {
    const offenders = files
      .filter((f) => !FETCH_ALLOWED.has(f.rel) && /(?<![.\w])fetch\s*\(/.test(f.code))
      .map((f) => f.rel);
    expect(offenders).toEqual([]);
  });

  it('the on401 escape hatch is used only by its named policy owners', () => {
    const offenders = files
      .filter((f) => !ON401_ALLOWED.has(f.rel) && /\bon401\s*:/.test(f.code))
      .map((f) => f.rel);
    expect(offenders).toEqual([]);
  });

  it('M8 session contract: only #lib/session.svelte.ts fetches /api/me', () => {
    const offenders = files
      .filter((f) => !ME_FETCH_ALLOWED.has(f.rel) && API_ME_URL_RE.test(f.noComments))
      .map((f) => f.rel);
    expect(offenders).toEqual([]);
    expect(
      files.some((f) => f.rel === 'src/lib/session.svelte.ts' && API_ME_URL_RE.test(f.noComments)),
      'guard the guard: session.svelte.ts must match the /api/me detector'
    ).toBe(true);
  });

  it('SvelteKit 3 contract: no retired $lib imports or base from $app/paths', () => {
    const dollarLib = files
      .filter((f) => RETIRED_DOLLAR_LIB_RE.test(f.noComments))
      .map((f) => f.rel);
    const appBase = files
      .filter((f) => RETIRED_APP_PATHS_BASE_RE.test(f.noComments))
      .map((f) => f.rel);
    expect(dollarLib).toEqual([]);
    expect(appBase).toEqual([]);
  });

  it('negative controls: detectors catch bad /api/me, $lib, and $app/paths base', () => {
    expect(API_ME_URL_RE.test(stripComments("apiFetch('/api/me')"))).toBe(true);
    expect(API_ME_URL_RE.test(stripComments("// apiFetch('/api/me')\napiFetch('/api/meal-plan')"))).toBe(false);
    expect(RETIRED_DOLLAR_LIB_RE.test(stripComments("import x from '$lib/foo';"))).toBe(true);
    expect(RETIRED_DOLLAR_LIB_RE.test(stripComments("import x from '#lib/foo.ts';"))).toBe(false);
    expect(RETIRED_APP_PATHS_BASE_RE.test(stripComments("import { base, resolve } from '$app/paths';"))).toBe(true);
    expect(RETIRED_APP_PATHS_BASE_RE.test(stripComments("import { resolve } from '$app/paths';"))).toBe(false);
  });
});
