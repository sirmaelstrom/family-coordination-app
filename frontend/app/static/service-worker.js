// Service worker for the de-Blazored SPA shell — root-scoped since the WP-12 flip
// (the Blazor app and its root worker are gone; this one owns /).
// A stable-per-deploy cache version is derived from the script URL so install
// never fails on a stale name.
const CACHE_VERSION = (() => {
  try {
    const u = new URL(self.location.href);
    return u.searchParams.get('v') || u.pathname;
  } catch {
    return 'v1';
  }
})();
const CACHE_NAME = `family-app-spa-${CACHE_VERSION}`;
// Pre-cache the app shell so the SPA works offline. Individual failures must not
// abort install. `no-cache` asks the server even when the browser holds a copy it thinks is fresh.
const APP_SHELL = ['/', '/manifest.json'].map((path) => new Request(path, { cache: 'no-cache' }));

// The addresses that answer with the app's own page (the MapFallbackToFile list in Program.cs).
const APP_PAGE = /^\/(dashboard|chores|shopping-list|meal-plan|recipes|settings)?(\/|$)/;

/** Keep only good answers. A missing build file is answered with a script that must not outlive its one use. */
const worthKeeping = (res) => res.ok && !/no-store/.test(res.headers.get('cache-control') ?? '');

// No skipWaiting: a page opened while Chrome swapped workers sometimes stayed blank. An earlier worker
// stays until every tab of the app is closed, and it can run the new version too.
self.addEventListener('install', (event) => {
  event.waitUntil(
    (async () => {
      const cache = await caches.open(CACHE_NAME);
      await Promise.allSettled(APP_SHELL.map((a) => cache.add(a)));
    })(),
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    (async () => {
      const names = await caches.keys();
      await Promise.all(names.filter((n) => n !== CACHE_NAME).map((n) => caches.delete(n)));
      // Earlier versions of this worker kept the file that names the current version. Pages wait until this is
      // done, so it does not go through every file kept: an error among them is passed over when it is asked for.
      await (await caches.open(CACHE_NAME)).delete('/_app/version.json');
      await self.clients.claim();
    })(),
  );
});

self.addEventListener('fetch', (event) => {
  const req = event.request;
  if (req.method !== 'GET') return;

  const url = new URL(req.url);
  if (url.origin !== location.origin) return;

  // Never cache the API — always network (auth + freshness); fall back to cache offline.
  if (url.pathname.startsWith('/api')) {
    event.respondWith(fetch(req).catch(() => caches.match(req)));
    return;
  }

  // Immutable, content-hashed SPA assets (/_app/immutable/* is fingerprinted per build): cache-first
  // FOREVER is correct — a new build changes the hash → new URL → cache miss → fetched fresh.
  // /_app/version.json is not one of them: SvelteKit reads it to learn that a new version is out.
  if (url.pathname.startsWith('/_app/immutable/')) {
    event.respondWith(
      caches.match(req).then((cached) =>
        cached?.ok
          ? cached
          : fetch(req).then((res) => {
              if (worthKeeping(res)) {
                const clone = res.clone();
                caches.open(CACHE_NAME).then((c) => c.put(req, clone));
              }
              return res;
            }),
      ),
    );
    return;
  }

  // Every address of the app answers with the same page, so the last one that loaded is the one to open offline.
  if (req.mode === 'navigate' && APP_PAGE.test(url.pathname)) {
    event.respondWith(
      fetch(req.url, { cache: 'no-cache', credentials: 'same-origin', redirect: 'manual' }).then(
        (res) => {
          if (worthKeeping(res)) {
            const clone = res.clone();
            caches.open(CACHE_NAME).then((c) => c.put('/', clone));
          }
          return res;
        },
        () => caches.match('/'),
      ),
    );
    return;
  }

  // Stable-NAMED assets (PWA icons): STALE-WHILE-REVALIDATE — serve the cached copy for speed,
  // but ALWAYS refetch in the background and update the cache so a deploy is picked up on the next
  // load. This is the fix for the never-rotating CACHE_VERSION (its `?v=` is never passed by the
  // registration, so the constant version means the activate purge never fires): a changed icon can
  // no longer be pinned to its first-ever copy, WITHOUT relying on a cache-name rotation. Offline: the
  // background refetch just fails and the cached copy stands. (Fingerprinted /_app/* above stays
  // cache-first; only stable-named assets needed this.)
  if (url.pathname.startsWith('/icons/') && /\.(png|svg|webp)$/.test(url.pathname)) {
    event.respondWith(
      caches.match(req).then((cached) => {
        const revalidate = fetch(req)
          .then((res) => {
            const clone = res.clone();
            caches.open(CACHE_NAME).then((c) => c.put(req, clone));
            return res;
          })
          .catch(() => cached);
        return cached || revalidate;
      }),
    );
    return;
  }

  // Network-first for navigations; fall back to the cached app shell offline.
  event.respondWith(
    fetch(req).catch(() => caches.match(req).then((c) => c || caches.match('/'))),
  );
});
