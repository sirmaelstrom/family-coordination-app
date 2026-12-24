// ─────────────────────────────────────────────────────────────────────────
// Canonical toast store for the SvelteKit shell — the ONE copy every island
// route imports (orchestrator M8/P3). Module-level singleton: one toast region
// for the whole app.
//
// This is the UNION of every island's toast API, so it's drop-in for all callers:
//   • shopping-list style:  showToast({ message, kind, actionLabel, onAction })
//                           + triggerToastAction(id)
//   • admin/recipes/settings style: showToast({ message, kind, action: { label, onClick } })
//   • chores/connections/dashboard/meal-plan style: showToast({ message, kind, durationMs })
// All action shapes normalise to the internal `action` field.
//
// ⚠ Svelte 5 rune rule: the list lives inside a module-private $state object;
// callers read it via the `toasts()` accessor and mutate only through the
// exported functions (never a re-exported reassigned $state).
// ─────────────────────────────────────────────────────────────────────────

export type ToastKind = 'info' | 'success' | 'error';

/** Normalised inline action (e.g. undo). */
export interface ToastAction {
  label: string;
  onClick: () => void;
}

export interface Toast {
  id: number;
  message: string;
  kind: ToastKind;
  durationMs: number;
  action?: ToastAction;
}

/** The union of every caller's showToast argument shape. */
export interface ShowToastInput {
  message: string;
  kind: ToastKind;
  durationMs?: number;
  /** admin/recipes/settings convention. */
  action?: ToastAction;
  /** shopping-list convention (normalised into `action`). */
  actionLabel?: string;
  /** shopping-list convention (normalised into `action`). */
  onAction?: () => void;
}

const DEFAULT_DURATION_MS = 3500;

let nextId = 1;
const store = $state<{ items: Toast[] }>({ items: [] });

/** The live toast list (reactive — read inside markup). */
export function toasts(): readonly Toast[] {
  return store.items;
}

/** Push a toast. Goes by itself after `durationMs` on screen (default 3.5s; 0 = sticky). */
export function showToast(toast: ShowToastInput): number {
  const id = nextId++;
  const action: ToastAction | undefined =
    toast.action ??
    (toast.actionLabel
      ? { label: toast.actionLabel, onClick: toast.onAction ?? (() => {}) }
      : undefined);

  const full: Toast = {
    id,
    message: toast.message,
    kind: toast.kind,
    durationMs: toast.durationMs ?? DEFAULT_DURATION_MS,
    action,
  };
  // The same failure again is one message, with its time started over.
  const same = (t: Toast) => t.kind === 'error' && full.kind === 'error' && t.message === full.message && !t.action && !action;
  store.items = [...store.items.filter((t) => !same(t)), full];
  startClocks();
  return id;
}

/**
 * What is on screen: the latest message, and above it the oldest failure still to be read. A failure is never covered
 * by better news, and the next one waits its turn.
 */
export function shownToasts(): readonly Toast[] {
  const latest = store.items.at(-1);
  const failure = store.items.find((t) => t.kind === 'error');
  return store.items.filter((t) => t === failure || (t === latest && t.kind !== 'error'));
}

/** When each message's time started. */
const ticking = new Map<number, number>();
/** A failure's time starts when it is on screen; any other message's starts at once. */
function startClocks(): void {
  const shown = shownToasts();
  for (const t of store.items) {
    if (ticking.has(t.id) || (t.kind === 'error' && !shown.includes(t))) continue;
    ticking.set(t.id, Date.now());
    if (t.durationMs > 0) setTimeout(() => dismissToast(t.id), t.durationMs);
  }
}

/** The open sheets that can show a message, the front one last. Everything behind the front one is out of reach. */
let sheets = $state.raw<readonly symbol[]>([]);

/** A sheet is open, in front of everything else. Returns what to call when it closes. */
export function sheetOpened(sheet: symbol): () => void {
  sheets = [...sheets, sheet];
  return () => {
    sheets = sheets.filter((s) => s !== sheet);
  };
}

/** The messages for one place, a sheet or the page (null). Only the place in front has any, or they are read twice. */
export function toastsIn(place: symbol | null): readonly Toast[] {
  return place === (sheets.at(-1) ?? null) ? shownToasts() : [];
}

const READ_MS = 1000;
/** Not yet up long enough to have been read out. One that is not news moves to another place without a word. */
export const isNews = (toast: Toast): boolean => Date.now() - (ticking.get(toast.id) ?? Date.now()) < READ_MS;

/**
 * For one place: which of its messages are to be read out, and which were read somewhere else and are only shown. A
 * message keeps its part for as long as this place has it.
 */
export function sorter(): (shown: readonly Toast[]) => { spoken: Toast[]; silent: Toast[] } {
  let news = new Map<number, boolean>();
  return (shown) => {
    news = new Map(shown.map((t) => [t.id, news.get(t.id) ?? isNews(t)]));
    return { spoken: shown.filter((t) => news.get(t.id)), silent: shown.filter((t) => !news.get(t.id)) };
  };
}

export function dismissToast(id: number): void {
  store.items = store.items.filter((t) => t.id !== id);
  ticking.delete(id);
  startClocks();
}

/** Run a toast's action then dismiss it (shopping-list convention). */
export function triggerToastAction(id: number): void {
  const t = store.items.find((x) => x.id === id);
  if (!t) return;
  try {
    t.action?.onClick();
  } finally {
    dismissToast(id);
  }
}
