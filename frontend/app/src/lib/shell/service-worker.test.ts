import { beforeEach, describe, expect, it, vi } from 'vitest';
import source from '../../../static/service-worker.js?raw';

// Runs static/service-worker.js as shipped, with a small cache and network under it.
const ORIGIN = 'https://family.test';

type Answer = { status?: number; body?: string; headers?: Record<string, string> };
let server: Record<string, Answer | undefined>;
let online: boolean;
let asked: { path: string; cache?: string }[];
let kept: Map<string, Response>;
let on: Record<string, (event: unknown) => void>;
let skipWaiting: ReturnType<typeof vi.fn>;

const pathOf = (target: string | { url: string }) => new URL(typeof target === 'string' ? target : target.url, ORIGIN).pathname;
const ask = async (target: string | { url: string; cache?: string }, init?: RequestInit) => {
  asked.push({ path: pathOf(target), cache: init?.cache ?? (typeof target === 'string' ? undefined : target.cache) });
  if (!online) throw new TypeError('Failed to fetch');
  const answer = server[pathOf(target)] ?? { status: 404, body: 'not found' };
  return new Response(answer.body ?? '', { status: answer.status ?? 200, headers: answer.headers });
};
const cache = {
  match: async (target: string | { url: string }) => kept.get(pathOf(target))?.clone(),
  put: async (target: string | { url: string }, res: Response) => void kept.set(pathOf(target), res),
  delete: async (target: string | { url: string }) => kept.delete(pathOf(target)),
  keys: async () => [...kept.keys()].map((path) => ({ url: ORIGIN + path })),
  add: async (target: { url: string }) => {
    const res = await ask(target);
    if (!res.ok) throw new TypeError('bad status');
    kept.set(pathOf(target), res);
  },
};
const settle = () => new Promise((done) => setTimeout(done, 5));

async function send(type: string, event: Record<string, unknown> = {}) {
  let answer: Promise<Response | undefined> | undefined;
  const waits: Promise<unknown>[] = [];
  on[type]({ ...event, waitUntil: (p: Promise<unknown>) => waits.push(p), respondWith: (p: Promise<Response | undefined>) => (answer = p) });
  await Promise.all(waits);
  const res = await answer;
  await settle();
  return res;
}
const get = (path: string, mode = 'cors') => send('fetch', { request: { method: 'GET', url: ORIGIN + path, mode } });
const open = (path: string) => get(path, 'navigate');

beforeEach(() => {
  server = { '/': { body: 'page 1' }, '/manifest.json': { body: '{}' }, '/recipes': { body: 'page 1' } };
  online = true;
  asked = [];
  kept = new Map();
  on = {};
  skipWaiting = vi.fn(async () => {});
  const self = {
    location: { href: ORIGIN + '/service-worker.js' },
    addEventListener: (type: string, run: (event: unknown) => void) => (on[type] = run),
    skipWaiting,
    clients: { claim: vi.fn(async () => {}) },
  };
  class FakeRequest {
    url: string;
    cache?: string;
    constructor(path: string, init?: RequestInit) {
      this.url = ORIGIN + path;
      this.cache = init?.cache;
    }
  }
  const caches = { open: async () => cache, match: cache.match, keys: async () => ['family-app-spa-/service-worker.js'], delete: vi.fn() };
  new Function('self', 'location', 'caches', 'fetch', 'Request', source)(self, { origin: ORIGIN }, caches, ask, FakeRequest);
});

describe('service worker', () => {
  it('keeps a build file after the first time and never asks for it again', async () => {
    server['/_app/immutable/nodes/6.a.js'] = { body: 'code' };
    await get('/_app/immutable/nodes/6.a.js');
    online = false;
    expect(await (await get('/_app/immutable/nodes/6.a.js'))!.text()).toBe('code');
  });

  it('keeps no error and no answer that says not to be kept', async () => {
    server['/_app/immutable/nodes/6.gone.js'] = { body: 'throw 1', headers: { 'cache-control': 'no-store' } };
    server['/_app/immutable/nodes/7.busy.js'] = { status: 502 };
    await get('/_app/immutable/nodes/6.gone.js');
    await get('/_app/immutable/nodes/7.busy.js');
    await get('/_app/immutable/nodes/8.missing.js');
    expect([...kept.keys()]).toEqual([]);
  });

  it('always asks the server which version is out', async () => {
    server['/_app/version.json'] = { body: '1' };
    await get('/_app/version.json');
    server['/_app/version.json'] = { body: '2' };
    expect(await (await get('/_app/version.json'))!.text()).toBe('2');
  });

  it('opens a page from the server, past the copy the browser holds, and that page is the one that opens offline', async () => {
    await send('install');
    server['/recipes'] = { body: 'page 2' };
    expect(await (await open('/recipes'))!.text()).toBe('page 2');
    expect(asked.at(-1)).toEqual({ path: '/recipes', cache: 'no-cache' });
    online = false;
    expect(await (await open('/shopping-list/4'))!.text()).toBe('page 2');
  });

  it('does not keep the sign-in page or a failed one as the page to open offline', async () => {
    await send('install');
    server['/account/login'] = { body: 'sign in' };
    server['/chores'] = { status: 502, body: 'bad gateway' };
    await open('/account/login');
    await open('/chores');
    online = false;
    expect(await (await open('/chores'))!.text()).toBe('page 1');
  });

  it('leaves an earlier worker in charge until the app is closed, so no page is opened half by each', async () => {
    await send('install');
    expect(skipWaiting).not.toHaveBeenCalled();
  });

  it('asks again for a build file that an earlier worker kept as an error', async () => {
    kept.set('/_app/immutable/nodes/6.a.js', new Response('', { status: 404 }));
    server['/_app/immutable/nodes/6.a.js'] = { body: 'code' };
    expect(await (await get('/_app/immutable/nodes/6.a.js'))!.text()).toBe('code');
    expect(kept.get('/_app/immutable/nodes/6.a.js')!.status).toBe(200);
  });

  it('on taking over, drops the version an earlier worker kept, without reading every file it kept', async () => {
    for (let i = 0; i < 300; i++) kept.set(`/_app/immutable/nodes/${i}.js`, new Response('code'));
    kept.set('/_app/version.json', new Response('1'));
    const read = vi.spyOn(cache, 'match');
    await send('activate');
    expect(kept.has('/_app/version.json')).toBe(false);
    expect(kept.size).toBe(300);
    expect(read).not.toHaveBeenCalled();
  });
});
