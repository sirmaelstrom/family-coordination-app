// ─────────────────────────────────────────────────────────────────────────
// Board store — the SINGLE source of truth for the chores island.
//
// One `ChoreBoardDto` is fetched (App.svelte) and held here. Every view is a
// CLIENT-SIDE grouping of that one payload (M11) — switching never refetches.
// The derived groupings below (the attention-sectioned board — filtered to
// Up-for-grabs / Mine / All — plus the Rooms organizer) all read the same
// `board` and recompute reactively.
//
// ⚠ Svelte 5 rune rule (global CORRECTION): never `export` a reassigned
// `$state`/`$derived` from a module. We wrap the mutable state in a class
// instance and export the instance — the runes live as `$state`/`$derived`
// fields on the object, which is the supported pattern.
//
// ⚠ M5/M6: this store NEVER recomputes dueness/decay. `colorTier`/`dueState`
// are taken straight from the server DTO. No `new Date('YYYY-MM-DD')` anywhere.
// ─────────────────────────────────────────────────────────────────────────

import { loadProblem } from '#lib/shared/load-problem.ts';
import type {
  ChoreBoardDto,
  ChoreDto,
  ChoreSubtaskDto,
  ChoreEquityDto,
  ChoreRecapDto,
  ChoreLedgerDto,
  EquityWindow,
  CapacityTier,
  RoomRollupDto,
  MemberDto,
  ChoreLensId,
  DueState,
  EffortTier,
  RosterState,
} from './types';
import { CHORE_LENSES } from './types';
import { showsFitsMe, fitsCapacity } from './capacity-fit';
import {
  ApiError,
  getBoard,
  claimChore,
  takeChore,
  dropChore,
  completeChore,
  snoozeChore,
  handOffChore,
  assignRoster,
  commitRoster,
  leaveRoster,
  createChore,
  deleteChore,
  updateChore,
  createSubtask,
  updateSubtask,
  deleteSubtask,
  reorderSubtasks,
  seedStarter as apiSeedStarter,
  setDefaultView,
  setCapacity,
  getEquity,
  getRecap,
  getLedger,
  type CreateChoreRequest,
  type UpdateChoreRequest,
  type CompleteRequest,
} from './api';
import { showToast } from '#lib/shared/toast-store.svelte.ts';
import { classifyFailure, Resource, type MutationOutcome } from '#lib/data/resource.svelte.ts';
import { newRequestId, openAddAttempt, type AddAttempt } from '#lib/data/addRequest.ts';

const REJECTED_MESSAGE = "That didn't go through — the board has been refreshed.";
const FAILED_MESSAGE = 'Something went wrong. Please try again.';

/** One attention bucket of the unified board (Falling behind / Due now / Coming up). */
export interface NeedsAttentionSection {
  id: 'falling-behind' | 'due-now' | 'coming-up';
  title: string;
  chores: ChoreDto[];
}

/** A room with its rollup metadata + the chores that belong to it. */
export interface RoomGroup {
  rollup: RoomRollupDto;
  chores: ChoreDto[];
}

/**
 * Rank a chore for "dirtiest-first" ordering WITHIN a section. We order by the
 * server-computed `dueState` (overdue first), then by `nextDueAt` soonest, then
 * by id for stability. We do NOT recompute dueness — we only sort on the
 * server's verdict (M5).
 */
const DUE_STATE_RANK: Record<DueState, number> = {
  overdue: 0,
  dueToday: 1,
  scheduled: 2,
  notDue: 3,
};

function sortDirtiestFirst(a: ChoreDto, b: ChoreDto): number {
  const r = DUE_STATE_RANK[a.dueState] - DUE_STATE_RANK[b.dueState];
  if (r !== 0) return r;
  // Soonest next-due first; nulls sort last. Compare ISO strings lexically —
  // ISO-8601 UTC strings are lexically ordered, so this is safe WITHOUT parsing
  // them into Date objects (M5 — never construct dates for logic).
  const an = a.nextDueAt;
  const bn = b.nextDueAt;
  if (an !== bn) {
    if (an == null) return 1;
    if (bn == null) return -1;
    return an < bn ? -1 : 1;
  }
  return a.id - b.id;
}

/**
 * Effort-weight rank for the "Quick first" ordering (Phase 15 R4′ WP-01, D2). The
 * ONLY chore input this feature reads — the chore's declared weight, already on
 * every ChoreDto. Never a per-person signal (VD.1 / MN1).
 */
const EFFORT_RANK: Record<EffortTier, number> = {
  Quick: 0,
  Standard: 1,
  BigJob: 2,
};

/**
 * "Quick first" ordering: ascending effort weight (Quick → Standard → BigJob) as
 * the PRIMARY key, then the shipped dirtiest-first as the tiebreak. Applied only
 * to the up-for-grabs pile when the Quick-first toggle is on (WP-01 D2). It NEVER
 * recomputes dueness — the tiebreak defers to `sortDirtiestFirst`, which keys on
 * the server `dueState` (M5/M7). Bucketing into attention sections is a stable
 * partition, so sorting the whole set with this composite comparator yields
 * effort-primary order WITHIN each section without flattening the sections.
 */
function sortQuickFirst(a: ChoreDto, b: ChoreDto): number {
  const r = EFFORT_RANK[a.effortTier] - EFFORT_RANK[b.effortTier];
  if (r !== 0) return r;
  return sortDirtiestFirst(a, b);
}

class BoardStore {
  /** The one fetched payload. null until the first load resolves. */
  board = $state<ChoreBoardDto | null>(null);
  loading = $state(true);
  /** Human-readable error message; null when healthy. */
  error = $state<string | null>(null);

  /** The active lens (ViewSwitcher). Defaults to Up-for-grabs. */
  lens = $state<ChoreLensId>('up-for-grabs');

  // ── Up-for-grabs pile controls (Phase 15 R4′ — capacity-fit) ───────────────
  //
  // Two self-only, session-only toggles on the up-for-grabs pile. BOTH are
  // default-OFF, reset on lens-switch and first board load, and PERSIST NOWHERE
  // (D4/M4 — not server, not localStorage). Both read ONLY the chore's declared
  // weight (effortTier) × the viewer's OWN self-set tier — never any per-person
  // share / history / gap signal (M1/M6/MN1). Reset is imperative (in setLens /
  // first setBoard), NOT a $effect (M9 — no setup-effect loop). The state lives as
  // $state FIELDS on this class instance, never an exported reassigned rune (M9).
  //
  //   "Quick first" (WP-01) — a PRESENTATION sort: orders each attention section
  //   effort-ascending (D2). Symmetric — identical for every member.
  //   "Fits me" (WP-03) — a self-only FILTER: narrows the pile to the tiers that
  //   fit the viewer's own capacity (Minimal→Quick; Reduced→Quick+Standard). The
  //   chip renders only for a Reduced/Minimal caller (whitelist gate). Runs
  //   BEFORE sectioning (filter-before-section, D3); Quick-first sorts within.

  /** "Quick first" pile ordering toggle (up-for-grabs only). Default-off; session-only. */
  pileQuickFirst = $state(false);

  /** "Fits me" pile filter toggle (up-for-grabs, Reduced/Minimal callers only). Default-off; session-only. */
  pileFitsMe = $state(false);

  /** This household member's userId — set once on init from the shell context. */
  currentUserId = $state(0);

  /**
   * The persisted roaming default lens (per-user, server-stored on
   * `User.ChoresDefaultView`). Mirrors `board.userDefaultView` (null ⇒
   * Up-for-grabs). Kept as a local field so the "set as default" affordance
   * reflects success immediately without a board refetch.
   */
  defaultView = $state<ChoreLensId | null>(null);
  /** True while a `setDefaultView` PATCH is in flight (disables the control). */
  savingDefaultView = $state(false);
  /** Guards `initLensFromDefault` so the landing lens is set only on first load. */
  private defaultViewInitialized = false;

  /**
   * True while a `setCapacity` PATCH is in flight (disables the self-only capacity selector). The caller's
   * CURRENT tier is read off `equity?.callerCapacityTier` (no separate state) — Phase 15 WP-06, P4.
   */
  savingCapacity = $state(false);

  /**
   * A chore create whose outcome is unknown: still on the wire, or failed with no board load since that would show
   * it. `mark` counts the board loads started before the failure; Infinity until it fails.
   */
  unsettledCreate: (AddAttempt & { mark: number }) | null = null;
  #fetchSeq = 0;

  /**
   * The attempt a quick-add sheet starts from when it opens. `kept` is the attempt the sheet last sent when it
   * reopens holding that same text (it was closed with Back or Esc): the same submission, so the same id, whatever
   * the board has shown since. Tapping Add on it after a lost answer is a retry, and an edit still gets a new id.
   * A clean sheet keeps the id of a create still unsettled (retyping it is a retry), and otherwise starts fresh,
   * so a second identical chore typed from scratch is saved.
   */
  openCreateAttempt(kept: AddAttempt | null, newId: () => string = newRequestId): AddAttempt {
    if (kept) return kept;
    if (this.unsettledCreate) return { requestId: this.unsettledCreate.requestId, sent: this.unsettledCreate.sent };
    return openAddAttempt(newId);
  }

  /**
   * The board's load + write ordering (quest 41337b6f — the loader moved here from App.svelte, and
   * with it the old beginLoad/isCurrentLoad/retireInFlightLoads token). Liveness, the initial load,
   * Retry, the room-admin reload and every post-write reconcile go through it. While ANY chore write
   * is pending no board GET is dispatched (it is owed and runs once at settle), and a GET already in
   * flight when a write starts is retired — so no GET that overlaps a write can commit, in either
   * response order (the fca#103 residual). Pending write keys (chore ids) drive per-card disabled
   * state + double-submit prevention (M-in-flight).
   */
  #resource = new Resource<{ board: ChoreBoardDto; seq: number }>({
    fetch: async () => {
      const seq = ++this.#fetchSeq;
      return { board: await getBoard(), seq };
    },
    commit: ({ board, seq }) => {
      if (this.unsettledCreate && seq > this.unsettledCreate.mark) this.unsettledCreate = null;
      this.setBoard(board);
    },
    onLoadStart: () => {
      // Keep the spinner only for the FIRST load; liveness refreshes are silent.
      if (this.board == null) this.loading = true;
      this.error = null;
    },
    onLoadError: (e) => {
      if (e instanceof ApiError) {
        console.warn(`Failed to load chore board (HTTP ${e.status}):`, e.message);
      }
      this.error = loadProblem(e, this.board != null, "Couldn't load the chore board right now.");
    },
    onLoadIdle: () => {
      // A FIRST load retired by a write (e.g. a default-view save during the initial load) leaves no
      // board and no error — keep the spinner until the owed load lands, rather than flash the
      // empty-board copy (council r6). A failed load has set `error`, so it stands the spinner down.
      if (this.board != null || this.error != null) this.loading = false;
    },
  });

  // ── Equity lens (the one non-board fetcher — M11) ─────────────────────────
  //
  // The Equity lens reads a SEPARATE cached payload (GET /api/chores/equity),
  // not the board. It is the only lens that fetches; the four v1.0 lenses group
  // the one board payload. The cached payload goes STALE when completions/chores
  // change, so any such action invalidates it (`equityLoaded = false`) and — if
  // the equity lens is currently open — reloads it immediately. App.svelte's
  // $effect performs the fetch-on-open (and on window change). All values are
  // server-computed; NO client date math (MN9).

  /** The cached equity payload. null until first loaded (or after invalidation+reload). */
  equity = $state<ChoreEquityDto | null>(null);
  /** The reporting window. Switching it triggers a reload via the App effect. */
  equityWindow = $state<EquityWindow>('week');
  /** True while a `loadEquity()` fetch is in flight. */
  equityLoading = $state(false);
  /** Human-readable equity error; null when healthy. */
  equityError = $state<string | null>(null);
  /** True once a fetch for the CURRENT window has resolved successfully. The
   *  App effect loads when `lens === 'equity' && !equityLoaded`; invalidation
   *  flips this back to false so the next view (or the active lens) reloads. */
  equityLoaded = $state(false);
  /** An invalidation arrived while a fetch was in flight, so that fetch's response predates it and
   *  must not be committed as fresh. Without this the re-entrancy guard SILENTLY DROPS the
   *  invalidation and the stale response still sets `equityLoaded = true`. */
  private equityStale = false;

  // ── Recap lens (the second non-board fetcher — like equity, its own endpoint) ─
  //
  // The Recap lens reads a SEPARATE cached payload (GET /api/chores/recap): the
  // current week's digest content + the week-over-week trend. Same lifecycle as
  // equity — fetch-on-open (App.svelte $effect), and invalidated whenever a
  // completion/snooze/edit shifts the underlying data (folded into
  // `invalidateEquity`, since both caches go stale on the same events). All values
  // are server-computed; NO client date math (MN9).

  /** The cached recap payload. null until first loaded (or after invalidation+reload). */
  recap = $state<ChoreRecapDto | null>(null);
  /** True while a `loadRecap()` fetch is in flight. */
  recapLoading = $state(false);
  /** Human-readable recap error; null when healthy. */
  recapError = $state<string | null>(null);
  /** True once a recap fetch has resolved; invalidation flips it back so the App effect reloads. */
  recapLoaded = $state(false);
  /** Mirrors `equityStale` — see it for why the re-entrancy guard alone loses invalidations. */
  private recapStale = false;

  // ── Ledger lens (chore-history C surface — its own cached payload, like recap) ─
  //
  // GET /api/chores/ledger: the completion feed + weave scaffold + ghost rows +
  // gone-quiet band. Same lifecycle as recap — fetch-on-open (App.svelte $effect,
  // WP-09) + invalidated on the SAME completion/snooze/edit events (folded into
  // `invalidateEquity`). `loadLedger()` never varies `weeks`, so no per-request token is
  // needed — but a re-entrancy guard alone does NOT suffice: on its own it drops an
  // invalidation that arrives mid-flight, so `ledgerStale` carries that signal. All values
  // are server-computed; NO client date math.

  /** The cached ledger payload. null until first loaded (or after invalidation+reload). */
  ledger = $state<ChoreLedgerDto | null>(null);
  /** True while a `loadLedger()` fetch is in flight. */
  ledgerLoading = $state(false);
  /** Human-readable ledger error; null when healthy. */
  ledgerError = $state<string | null>(null);
  /** True once a ledger fetch has resolved; invalidation flips it back so the App effect reloads. */
  ledgerLoaded = $state(false);
  /** Mirrors `equityStale` — see it for why the re-entrancy guard alone loses invalidations. */
  private ledgerStale = false;

  // ── Lookups off the single payload ─────────────────────────────────────

  /** userId → member, for owner/assignee avatar rendering. */
  membersById = $derived.by(() => {
    const map = new Map<number, MemberDto>();
    for (const m of this.board?.members ?? []) map.set(m.userId, m);
    return map;
  });

  /**
   * roomId → room rollup, for the per-card room locator chip. REAL rooms only —
   * the virtual General group (roomId === null, roomless chores) is excluded so a
   * roomless card shows no chip rather than a noisy "General" tag.
   */
  roomsById = $derived.by(() => {
    const map = new Map<number, RoomRollupDto>();
    for (const r of this.board?.rooms ?? []) {
      if (r.roomId != null) map.set(r.roomId, r);
    }
    return map;
  });

  /** All board chores (empty when unloaded). */
  chores = $derived<ChoreDto[]>(this.board?.chores ?? []);

  /** id → chore, used to resolve `needsAttentionChoreIds` into chores. */
  choresById = $derived.by(() => {
    const map = new Map<number, ChoreDto>();
    for (const c of this.chores) map.set(c.id, c);
    return map;
  });

  // ── Rooms lens (grouping seam — full UI is WP-12) ────────────────────────
  //
  // Buckets the one payload by roomId against the server rollups, including the
  // virtual General group (roomId === null). WP-12 builds the rooms-drill UI;
  // this derived grouping is the seam it will consume.

  roomGroups = $derived.by<RoomGroup[]>(() => {
    const board = this.board;
    if (!board) return [];
    const byRoom = new Map<number | null, ChoreDto[]>();
    // Phase 13 (M:N): fan out — a chore appears under EACH of its rooms; empty roomIds → General (null).
    for (const c of this.chores) {
      if (c.roomIds.length === 0) {
        if (!byRoom.has(null)) byRoom.set(null, []);
        byRoom.get(null)!.push(c);
        continue;
      }
      for (const roomId of c.roomIds) {
        if (!byRoom.has(roomId)) byRoom.set(roomId, []);
        byRoom.get(roomId)!.push(c);
      }
    }
    // Server provides the rollups (incl. General) pre-sorted by sortOrder.
    return [...board.rooms]
      .sort((a, b) => a.sortOrder - b.sortOrder)
      .map((rollup) => ({
        rollup,
        chores: (byRoom.get(rollup.roomId ?? null) ?? []).slice().sort(sortDirtiestFirst),
      }));
  });

  // ── Up-for-grabs lens (grouping seam — full UI is WP-12) ─────────────────
  //
  // Unclaimed pile chores PLUS stale claims (isClaimStale — pile-eligible per
  // WP-04/05 stale-claim UX). Dirtiest-first. WP-12 builds the lane UI.

  upForGrabsChores = $derived.by<ChoreDto[]>(() => {
    const uid = this.currentUserId;
    return this.chores
      .filter((c) => {
        // A snoozed chore is NOT up-for-grabs — it carries no pressure until it
        // resumes (WP-04). Excluded from the pile regardless of assignment/roster.
        if (c.isSnoozed) return false;
        // Multi-person chores are up-for-grabs to anyone NOT yet on the roster —
        // they can join ("I'm in") or just do their part. Members already on the
        // roster (assigned / in / done) see it in Mine instead.
        if (c.requiredCount > 1 && c.completedCount < c.requiredCount) {
          return !c.roster.some((m) => m.userId === uid);
        }
        return c.assignmentKind === 'none' || c.isClaimStale;
      })
      .slice()
      .sort(sortDirtiestFirst);
  });

  // ── Mine lens (grouping seam — full UI is WP-12) ─────────────────────────
  //
  // Chores owned by OR actively claimed/assigned to the current user (excluding
  // stale claims, which are effectively back in the pile). Dirtiest-first.

  mineChores = $derived.by<ChoreDto[]>(() => {
    const uid = this.currentUserId;
    return this.chores
      .filter((c) => {
        // A multi-person chore is "mine" if I'm on its roster in any state
        // (assigned/in/done) — awaiting my confirm, my part, or done-and-waiting
        // on the others. If I'm not on the roster it's an up-for-grabs chore, not
        // mine. Multi-person chores aren't claimable, so the claim/owner rules
        // below don't apply to them.
        if (c.requiredCount > 1 && c.completedCount < c.requiredCount) {
          return c.roster.some((m) => m.userId === uid);
        }
        const heldByMe =
          c.assigneeUserId === uid && c.assignmentKind !== 'none' && !c.isClaimStale;
        const ownedByMe = c.ownerUserId === uid;
        return heldByMe || ownedByMe;
      })
      .slice()
      .sort(sortDirtiestFirst);
  });

  // ── Capacity-fit derived state (Phase 15 R4′ WP-03) ──────────────────────
  //
  // All derived from the board payload + the two toggles. Declared AFTER
  // upForGrabsChores (pileSetAsideCount reads it) and BEFORE boardSections (which
  // reads pileFitsMeActive + callerCapacityTier), per the class-$derived ordering
  // rule already noted on boardSections.

  /** The caller's OWN capacity tier off the board payload (null ⇒ Full). Drives the Fits-me chip + filter. */
  callerCapacityTier = $derived<CapacityTier | null>(this.board?.callerCapacityTier ?? null);

  /** Whether the "Fits me" chip renders — WHITELIST gate: Reduced/Minimal only (null/Full never — V1.3). */
  showFitsMeChip = $derived(showsFitsMe(this.callerCapacityTier));

  /** True when the Fits-me filter is actively narrowing the pile (up-for-grabs + toggle on + eligible tier). */
  pileFitsMeActive = $derived(this.lens === 'up-for-grabs' && this.pileFitsMe && this.showFitsMeChip);

  /** Count of up-for-grabs chores hidden by the active Fits-me filter — the "N bigger lifts set aside" row. */
  pileSetAsideCount = $derived(
    this.pileFitsMeActive
      ? this.upForGrabsChores.filter((c) => !fitsCapacity(c.effortTier, this.callerCapacityTier)).length
      : 0,
  );

  // ── Unified attention-sectioned board (Phase 14 — Model A board IA) ──────
  //
  // The board ALWAYS sections by attention (Falling behind / Due now / Coming
  // up). The active PRIMARY FILTER (lens) only picks WHICH chore set is sectioned:
  //   'up-for-grabs' ⇒ the pile (upForGrabsChores)
  //   'mine'         ⇒ what I hold (mineChores)
  //   'needs-attention' (relabeled "All") ⇒ every active chore (chores)
  // We order each set dirtiest-first (server `dueState`, then `nextDueAt`) and
  // bucket by the server `dueState` — NO client dueness recompute (M5/M11). The
  // Rooms / Equity organizers are reached via the secondary control, not here.
  //
  // Declared AFTER upForGrabsChores / mineChores: a class `$derived` field's
  // initializer runs in declaration order at construction, so it must follow the
  // fields it reads.

  boardSections = $derived.by<NeedsAttentionSection[]>(() => {
    // 1. Pick the lens's chore set.
    let set =
      this.lens === 'up-for-grabs'
        ? this.upForGrabsChores
        : this.lens === 'mine'
          ? this.mineChores
          : this.chores; // 'needs-attention' ⇒ All
    // 1b. WP-03 "Fits me" — the pre-section FILTER (filter-before-section, D3): narrow the up-for-grabs pile
    //     to the tiers that fit the viewer's OWN capacity (self-tier × chore-weight only; never a per-person
    //     share/gap — M1/M6/MN1). Active only for a Reduced/Minimal caller with the toggle on. The hidden
    //     ("set aside") chores stay one tap away via pileSetAsideCount + the board's escape-hatch row.
    if (this.pileFitsMeActive) {
      const tier = this.callerCapacityTier;
      set = set.filter((c) => fitsCapacity(c.effortTier, tier));
    }
    // 2. Order the set. On the up-for-grabs pile with "Quick first" ON, use the
    //    effort-primary comparator (D2 — Quick→Standard→BigJob, dirtiest-first
    //    tiebreak); everywhere else keep the shipped dirtiest-first. The bucketing
    //    below is a stable partition, so this yields effort-primary order WITHIN
    //    each attention section without recomputing dueness (M5/M7).
    const quickFirst = this.lens === 'up-for-grabs' && this.pileQuickFirst;
    const ordered = [...set].sort(quickFirst ? sortQuickFirst : sortDirtiestFirst);
    const fallingBehind: ChoreDto[] = [];
    const dueNow: ChoreDto[] = [];
    const comingUp: ChoreDto[] = [];
    for (const c of ordered) {
      // Snoozed chores are pressure-free: always "Coming up" (with the chip), never
      // Falling behind / Due now — even if a pre-snooze dueState briefly lingers in
      // the optimistic window before the server reports Scheduled (WP-04, MN4).
      if (c.isSnoozed) comingUp.push(c);
      else if (c.dueState === 'overdue') fallingBehind.push(c);
      else if (c.dueState === 'dueToday') dueNow.push(c);
      else comingUp.push(c); // scheduled / notDue pile chores
    }
    const sections: NeedsAttentionSection[] = [
      { id: 'falling-behind', title: 'Falling behind', chores: fallingBehind },
      { id: 'due-now', title: 'Due now', chores: dueNow },
      { id: 'coming-up', title: 'Coming up', chores: comingUp },
    ];
    return sections.filter((s) => s.chores.length > 0);
  });

  /** Count of the active filter's set BEFORE the section split (for the empty state). */
  boardTotalCount = $derived(
    this.lens === 'up-for-grabs'
      ? this.upForGrabsChores.length
      : this.lens === 'mine'
        ? this.mineChores.length
        : this.chores.length,
  );

  setBoard(next: ChoreBoardDto): void {
    // Capture BEFORE initLensFromDefault flips the guard — true only on the very
    // first board load of this store instance (a full page reload recreates the
    // singleton, so this fires again then, satisfying "off after reload").
    const firstLoad = !this.defaultViewInitialized;
    this.board = next;
    this.error = null;
    // Keep the local default mirror in sync with the authoritative payload, and
    // (on the FIRST load only) land on the user's roaming default lens.
    this.defaultView = coerceLens(next.userDefaultView);
    this.initLensFromDefault();
    // Pile controls are default-off on first load (D4/M4). We reset ONLY on first
    // load — never on the periodic liveness refetch, which also lands here and
    // would otherwise stomp an active in-session toggle every ~20s. Lens-switches
    // are handled separately in setLens().
    if (firstLoad) {
      this.pileQuickFirst = false;
      this.pileFitsMe = false;
    }
    // The board refetch path (loadBoard / setRefresh / liveness) may have
    // included a completion from another user, so the cached equity payload is
    // potentially stale. Invalidate (and reload if the equity lens is active).
    this.invalidateEquity();
  }

  setLens(next: ChoreLensId): void {
    this.lens = next;
    // Default-off, no sticky personalization of the shared pile (D4/M4): a lens
    // switch always resets BOTH pile controls. Imperative reset, NOT a $effect (M9).
    this.pileQuickFirst = false;
    this.pileFitsMe = false;
  }

  /** Toggle the up-for-grabs "Quick first" ordering (WP-01). Session-only, persists nowhere. */
  togglePileQuickFirst(): void {
    this.pileQuickFirst = !this.pileQuickFirst;
  }

  /** Toggle the up-for-grabs "Fits me" filter (WP-03). Session-only, persists nowhere. */
  togglePileFitsMe(): void {
    this.pileFitsMe = !this.pileFitsMe;
  }

  // ── Equity lens fetch + invalidation ──────────────────────────────────────

  /** Switch the reporting window. The window change drops the cache so the App
   *  effect reloads for the new window (it watches `equityWindow`). */
  setEquityWindow(next: EquityWindow): void {
    if (this.equityWindow === next) return;
    this.equityWindow = next;
    this.equityLoaded = false;
    // A window switch is a fresh attempt — clear any prior error so the App effect
    // (now guarded on `!equityError`) loads the new window instead of staying stuck.
    this.equityError = null;
  }

  /**
   * Fetch the equity payload for the CURRENT window. Called by App.svelte's
   * $effect when the equity lens is open and the cache is stale (fetch-once per
   * window). Sets `equityLoaded` on success so the effect doesn't refetch on
   * every reactive tick.
   */
  async loadEquity(): Promise<void> {
    // A request that arrives mid-flight is REMEMBERED, not dropped. The plain re-entrancy guard used
    // to just `return`, so an invalidateEquity() during a fetch was lost and the in-flight response —
    // which predates the change that invalidated it — was still committed with equityLoaded = true.
    if (this.equityLoading) {
      this.equityStale = true;
      return;
    }
    this.equityLoading = true;
    this.equityStale = false;
    this.equityError = null;
    const window = this.equityWindow;
    try {
      const result = await getEquity(window);
      if (this.equityWindow === window) {
        // Render what arrived — showing slightly-behind numbers beats an indefinite spinner. But
        // only call it FRESH if nothing invalidated it mid-flight; that one bit is the whole bug.
        // Marking a superseded payload `loaded` is what made stale data permanent, because nothing
        // refetches a cache that claims to be current.
        this.equity = result;
        this.equityLoaded = !this.equityStale;
      }
    } catch (e) {
      if (e instanceof ApiError) {
        console.warn(`Failed to load board load (HTTP ${e.status}):`, e.message);
      }
      this.equityError = "Couldn't load the board load right now.";
    } finally {
      // Deliberately NO self-retry here. App.svelte's fetch-on-open effect already re-fires when
      // `equityLoading` clears while `equityLoaded` is false, so re-running from this finally would
      // duplicate it — and, because every ~20s liveness board poll invalidates this cache, a fetch
      // slower than that interval would re-enter here forever and never commit.
      this.equityLoading = false;
    }
  }

  /**
   * Invalidate the cached equity payload — it's a separate cached read that goes
   * stale whenever completions/chores change (council MAJOR). Drops the cache and,
   * if the equity lens is currently open, reloads it immediately so the user
   * never sees a stale distribution. Called after `complete(...)` succeeds and
   * on every board refetch (`setBoard`). WP-10's `seedStarter()` calls this too.
   */
  invalidateEquity(): void {
    this.equityLoaded = false;
    // Mark BEFORE the reload attempt: any fetch already in flight now predates this change and must
    // not be committed as fresh, whether or not the equity lens is the one on screen.
    this.equityStale = true;
    if (this.lens === 'equity') {
      void this.loadEquity();
    }
    // The recap + ledger read the same completion-derived data, so they go stale on
    // the exact same events — cascade the invalidation (each reloads now if open).
    this.invalidateRecap();
    this.invalidateLedger();
  }

  // ── Recap lens fetch + invalidation (mirrors equity) ──────────────────────

  /**
   * Fetch the recap payload (current week + week-over-week trend). Called by
   * App.svelte's $effect when the recap lens is open and the cache is stale.
   * Sets `recapLoaded` on success so the effect doesn't refetch every tick.
   */
  async loadRecap(): Promise<void> {
    // See loadEquity: a mid-flight invalidation must be remembered, not dropped.
    if (this.recapLoading) {
      this.recapStale = true;
      return;
    }
    this.recapLoading = true;
    this.recapStale = false;
    this.recapError = null;
    try {
      const result = await getRecap();
      // See loadEquity: render it, but only mark it fresh if nothing invalidated it mid-flight.
      this.recap = result;
      this.recapLoaded = !this.recapStale;
    } catch (e) {
      if (e instanceof ApiError) {
        console.warn(`Failed to load look back (HTTP ${e.status}):`, e.message);
      }
      this.recapError = "Couldn't load the look back right now.";
    } finally {
      // No self-retry — App.svelte's effect owns that. See loadEquity.
      this.recapLoading = false;
    }
  }

  /** Drop the cached recap; reload immediately if the recap lens is open. */
  invalidateRecap(): void {
    this.recapLoaded = false;
    this.recapStale = true;
    if (this.lens === 'recap') {
      void this.loadRecap();
    }
  }

  // ── Ledger lens fetch + invalidation (mirrors recap) ──────────────────────

  /**
   * Fetch the ledger payload (feed + weave + ghosts + gone-quiet). Called by
   * App.svelte's $effect when the history lens is open on the ledger sub-view and
   * the cache is stale (WP-09). Re-entrancy-guarded so the effect doesn't refetch
   * every tick, and `ledgerStale` makes a mid-flight invalidation re-run instead of
   * being swallowed by that guard.
   */
  async loadLedger(): Promise<void> {
    // See loadEquity: a mid-flight invalidation must be remembered, not dropped.
    if (this.ledgerLoading) {
      this.ledgerStale = true;
      return;
    }
    this.ledgerLoading = true;
    this.ledgerStale = false;
    this.ledgerError = null;
    try {
      const result = await getLedger();
      // See loadEquity: render it, but only mark it fresh if nothing invalidated it mid-flight.
      this.ledger = result;
      this.ledgerLoaded = !this.ledgerStale;
    } catch (e) {
      if (e instanceof ApiError) {
        console.warn(`Failed to load chore history (HTTP ${e.status}):`, e.message);
      }
      this.ledgerError = "Couldn't load the chore history right now.";
    } finally {
      // No self-retry — App.svelte's effect owns that. See loadEquity.
      this.ledgerLoading = false;
    }
  }

  /**
   * Drop the cached ledger; reload immediately if the history lens is open. The
   * lens id stays `'recap'` (WP-09 relabels the DISPLAY only — the canonical id is
   * unchanged so `ChoreLens.All` isn't churned).
   */
  invalidateLedger(): void {
    this.ledgerLoaded = false;
    this.ledgerStale = true;
    if (this.lens === 'recap') {
      void this.loadLedger();
    }
  }

  // ── Roaming per-user default view (S10/D18) ───────────────────────────────
  //
  // The default lens is PER-USER and SERVER-PERSISTED (User.ChoresDefaultView),
  // so it roams across devices — NOT localStorage (D18). It arrives on the board
  // payload as `userDefaultView` (null ⇒ Up-for-grabs); no separate GET. The
  // PATCH allowlist validates against the SAME canonical lens ids (ChoreLens.All).

  /**
   * On the FIRST board load, open the lens the user pinned as their default
   * (null ⇒ Up-for-grabs). Runs once — later refetches (liveness, post-
   * mutation reconcile) must NOT yank the user off whatever lens they switched
   * to in-session.
   */
  private initLensFromDefault(): void {
    if (this.defaultViewInitialized) return;
    this.defaultViewInitialized = true;
    this.lens = this.defaultView ?? 'up-for-grabs';
  }

  /** Is the given lens the user's current persisted default? */
  isDefaultView(lens: ChoreLensId): boolean {
    return (this.defaultView ?? 'up-for-grabs') === lens;
  }

  /**
   * Pin a lens as the user's roaming default (persists via PATCH
   * /api/chores/me/default-view). The lens switch itself is local + instant
   * (M11 — no refetch); this only writes the preference. On an ApiError we keep
   * the local lens but surface a NON-BLOCKING toast — the switch still works,
   * only the persistence failed.
   */
  async saveDefaultView(lens: ChoreLensId): Promise<void> {
    if (this.savingDefaultView) return;
    // Already the default — no-op (the control renders as "current default").
    if (this.isDefaultView(lens)) return;
    this.savingDefaultView = true;
    const previous = this.defaultView;
    try {
      // Inside the board's write window (quest 41337b6f): the optimistic default rides on
      // `board.userDefaultView`, which every board load rewrites (setBoard) — a liveness GET that
      // overlapped this PATCH used to land after it and flip the default back.
      const outcome = await this.#resource.mutate({
        key: 'default-view',
        optimistic: () => {
          // Optimistic: reflect the new default at once.
          this.defaultView = lens;
          if (this.board) this.board.userDefaultView = lens;
          // Roll back the optimistic default; the lens stays switched (local only).
          return () => {
            this.defaultView = previous;
            if (this.board) this.board.userDefaultView = previous;
          };
        },
        call: () => setDefaultView(lens),
        // Server echoes the persisted value; reconcile to it.
        commit: (result) => {
          this.defaultView = coerceLens(result.view);
          if (this.board) this.board.userDefaultView = result.view;
        },
        reload: 'never',
        messages: {
          conflict: "Couldn't save your default view — it'll stay this session only.",
          rejected: "Couldn't save your default view — it'll stay this session only.",
          failed: "Couldn't save your default view right now.",
        },
      });
      if (outcome === 'ok') showToast({ message: 'This is now your default view.', kind: 'success' });
    } finally {
      this.savingDefaultView = false;
    }
  }

  // ── Self-only physical-capacity tier (Phase 15 WP-06, MN5/P4) ─────────────
  //
  // The capacity tier is PER-USER and SERVER-PERSISTED (User.PhysicalCapacityTier), so it roams across
  // devices like the default view — NOT localStorage. It arrives on every equity payload as
  // `callerCapacityTier` (null ⇒ Full); no separate GET (M7). The PATCH writes ONLY the caller's own row
  // (MN5 — no way to set another member's tier). On success we invalidate the equity cache so the
  // per-member EXPECTED references recompute with the new weighting (the fresh tier rides the reload).

  /**
   * Set the current user's OWN physical-capacity tier (PATCH /api/chores/me/capacity). Self-set only —
   * never another member's (MN5). On success: invalidate the cached equity so the expected references
   * recompute (and reload now if the equity lens is open). On an ApiError we surface a non-blocking toast;
   * the previously rendered tier stays until the next equity reload reconciles.
   */
  async saveCapacity(tier: CapacityTier): Promise<void> {
    if (this.savingCapacity) return;
    // No-op if it's already the caller's current tier (null ⇒ Full).
    if ((this.equity?.callerCapacityTier ?? 'Full') === tier) return;
    this.savingCapacity = true;
    try {
      await setCapacity(tier);
      // The new tier rides the next equity payload as `callerCapacityTier`; recompute expected refs.
      this.invalidateEquity();
    } catch (e) {
      const msg =
        e instanceof ApiError
          ? "Couldn't update your capacity right now — please try again."
          : "Couldn't update your capacity right now.";
      showToast({ message: msg, kind: 'info' });
    } finally {
      this.savingCapacity = false;
    }
  }

  // ─────────────────────────────────────────────────────────────────────────
  // Mutation layer (WP-11) — optimistic updates + xmin-409 reconciliation.
  //
  // MODEL (every action follows this shape via `runOptimistic`):
  //   1. OPTIMISTIC: immediately patch the matching chore in `board.chores` to
  //      the expected post-action state (e.g. claim → assigneeUserId=me,
  //      assignmentKind='claimed', claimedAt=now ISO). The card re-renders at
  //      once. We do NOT recompute dueness/decay (M5/M6) — `colorTier`/`dueState`
  //      stay as the server last reported until the authoritative response lands.
  //   2. SUCCESS: the server returns the updated `ChoreDto` (with the NEW xmin
  //      `version`). Replace the chore with it — the next mutation then carries a
  //      fresh version (avoids a self-inflicted 409). The authoritative
  //      tier/dueness come from THIS DTO, never a client recompute.
  //   3. 409 (ApiError.isConflict — the retryable xmin conflict): someone else
  //      changed the chore. Roll back the optimistic patch and REFETCH the board
  //      so the user sees the true state (e.g. claimed by someone else). We do
  //      NOT silently retry — that could clobber the other user's claim (MN8
  //      spirit). A brief "someone got there first — refreshed" notice explains it.
  //   4. OTHER 4xx (ApiError.isClientRejection — non-retryable: validation, an
  //      illegal transition, or a 404 for a chore someone else deleted): roll
  //      back, refetch to resync, surface a non-alarming toast. Not a crash.
  //   5. NETWORK / 5xx: roll back + error toast; the action can be retried.
  //
  // The runners are `Resource.mutate` (quest 41337b6f): the three-way branch goes through the
  // ApiError getters, the reconcile is ONE board load started when the last pending write settles
  // (not awaited by the write — a stalled GET must not hold its toast), and a conflicted chore stays
  // pending until that reconcile has landed, so a retry can't resend the stale version.
  // ─────────────────────────────────────────────────────────────────────────

  /** Load the board — the initial load, liveness, Retry. Deferred (and owed) while a write is pending. */
  async loadBoard(): Promise<void> {
    await this.#resource.load();
  }

  /**
   * Public board refetch for the room-admin surface (RoomEditSheet + the inline
   * new-room photo). A room create/edit/photo change is not a chore mutation, so
   * it has no optimistic path — after it succeeds we refetch the ONE board
   * payload so the updated rollup (name / icon / photoPath cover) renders
   * authoritatively. Shares the same loader as liveness + 409 reconcile.
   */
  async reloadBoard(): Promise<void> {
    await this.#resource.load();
  }

  /**
   * A non-chore write that changes the board payload (room create / edit / delete / reorder) — inside
   * the board's write window, then one board refetch, success or failure (run's reload 'always'). It
   * used to be call-the-API-then-reloadBoard() outside the window, so a liveness GET that overlapped the
   * write could land afterwards with the pre-write rooms (council r6). Rejects with the write's own
   * error only: a refetch problem can no longer read as "the write failed".
   */
  runBoardWrite<R>(call: () => Promise<R>): Promise<R> {
    return this.#resource.run({ call });
  }

  /** Resolves once the reconcile a write started has finished (tests and callers needing the truth). */
  settled(): Promise<void> {
    return this.#resource.settled();
  }

  /** Is a mutation in flight for this chore? (disable its controls). */
  isPending(choreId: number): boolean {
    return this.#resource.isPending(choreId);
  }

  /** Find a chore by id in the current board (null if the board is unloaded). */
  private choreById(choreId: number): ChoreDto | null {
    return this.board?.chores.find((c) => c.id === choreId) ?? null;
  }

  /** Replace the chore in `board.chores` with the authoritative server DTO. */
  private applyChore(updated: ChoreDto): void {
    const board = this.board;
    if (!board) return;
    const idx = board.chores.findIndex((c) => c.id === updated.id);
    if (idx >= 0) {
      board.chores[idx] = updated;
    }
  }

  /** Is this chore a multi-person (co-sign) chore per the CURRENT board? */
  private isMultiPerson(choreId: number): boolean {
    return (this.choreById(choreId)?.requiredCount ?? 1) > 1;
  }

  /**
   * Mutation runner for MULTI-PERSON (`requiredCount > 1`) chores. Unlike
   * `runOptimistic`, it applies NO optimistic patch: a single co-sign
   * (claim / drop / hand-off / partial complete) does NOT change the card to a
   * "done" state, and — critically — the single-chore mutation RESPONSE carries
   * `completedCount = 0` for the co-sign progress (the board GET is the only
   * authoritative source, see WP-07). So we fire the call, then `reconcile()`
   * (full board refetch) so the card reflects the true current-occurrence
   * progress (or drops off / resets if the count was just satisfied). The 409 /
   * other-4xx / network branches mirror `runOptimistic` exactly — refetch +
   * surface, never an auto-retry.
   *
   * The returned DTO is still applied first so the version stays fresh even in
   * the (rare) window before the reconcile lands; the reconcile then overwrites
   * the whole board with authoritative progress.
   *
   * `reload: 'always'` — authoritative co-sign progress comes only from the board GET (the
   * mutation response can't signal "X of N" — it returns completedCount=0), so it reloads after a
   * success as well as after any failure (incl. the D6 distinctness rejection, a non-409 4xx).
   */
  private async runMultiPersonMutation(
    choreId: number,
    call: (chore: ChoreDto) => Promise<ChoreDto>,
    conflictMessage: string,
  ): Promise<MutationOutcome> {
    if (this.isPending(choreId)) return 'skipped'; // double-submit guard (before the snapshot)
    const chore = this.choreById(choreId);
    if (!chore) return 'skipped';
    // The version the request carries is the pre-mutation one, captured here (spec §4.3).
    const snapshot: ChoreDto = { ...chore };
    return this.#resource.mutate({
      key: choreId,
      call: () => call(snapshot),
      // Take the response's fresh VERSION (and assignment fields), but keep the board's roster and
      // co-sign progress: the single-chore response carries an empty roster and completedCount=0, and
      // the write resolves before the reconcile lands (council r6) — so applying it whole would show
      // "0 of N" / an empty roster until the GET answers, or for good if that GET fails.
      commit: (updated) => {
        const current = this.choreById(choreId);
        this.applyChore(
          current ? { ...updated, roster: current.roster, completedCount: current.completedCount } : updated,
        );
      },
      reload: 'always',
      messages: { conflict: conflictMessage, rejected: REJECTED_MESSAGE, failed: FAILED_MESSAGE },
    });
  }

  /**
   * Core optimistic runner. Snapshots the chore, applies an optimistic patch,
   * fires the request, then commits the returned DTO or rolls back + reconciles
   * per the 409 / 4xx / network model documented above.
   *
   * @param choreId   the target chore
   * @param patch     fields to optimistically merge onto the chore
   * @param call      the API call (returns the authoritative ChoreDto)
   * @param conflictMessage  the "someone got there first" notice for a 409
   */
  private async runOptimistic(
    choreId: number,
    patch: Partial<ChoreDto>,
    call: (chore: ChoreDto) => Promise<ChoreDto>,
    conflictMessage: string,
  ): Promise<MutationOutcome> {
    // Double-submit guard: ignore if a mutation is already in flight (mutate's key check would skip it
    // too; checking first keeps the snapshot from being taken off an optimistic patch).
    if (this.isPending(choreId)) return 'skipped';
    const chore = this.choreById(choreId);
    if (!chore) return 'skipped';

    // The request carries the snapshot's version. The undo restores ONLY the fields this patch wrote
    // (council r6): an un-keyed subtask write may change the same chore's checklist meanwhile, and a
    // whole-object restore would resurrect a subtask that write deleted.
    const snapshot: ChoreDto = { ...chore };
    const before = Object.fromEntries(
      Object.keys(patch).map((k) => [k, snapshot[k as keyof ChoreDto]]),
    ) as Partial<ChoreDto>;
    return this.#resource.mutate({
      key: choreId,
      optimistic: () => {
        Object.assign(chore, patch);
        // Roll back the optimistic patch, regardless of failure mode (item- AND field-scoped).
        return () => {
          const current = this.choreById(choreId);
          if (current) Object.assign(current, before);
        };
      },
      call: () => call(snapshot),
      commit: (updated) => this.applyChore(updated),
      // 409 → refetch + non-alarming notice; other 4xx (e.g. a 404 for a chore already gone) → resync +
      // notice; network / 5xx → rolled back, error toast, retry allowed (the 'on-reject' default).
      messages: { conflict: conflictMessage, rejected: REJECTED_MESSAGE, failed: FAILED_MESSAGE },
    });
  }

  /** Claim an unclaimed (or stale-claimed) pile chore for the current user. */
  async claim(choreId: number): Promise<void> {
    const me = this.currentUserId;
    const call = (c: ChoreDto) => claimChore(c.id, c.version);
    // Multi-person: reconcile after so the card never shows a stale
    // `completedCount=0` from the single-chore response (WP-07). Assignment
    // isn't co-sign progress, but the response carries no live progress at all,
    // so we re-read the board for truth. Single-person path untouched.
    if (this.isMultiPerson(choreId)) {
      await this.runMultiPersonMutation(choreId, call, 'Someone got there first — board refreshed.');
      return;
    }
    await this.runOptimistic(
      choreId,
      {
        assigneeUserId: me,
        assignmentKind: 'claimed',
        claimedAt: new Date().toISOString(),
        isClaimStale: false,
      },
      call,
      'Someone got there first — board refreshed.',
    );
  }

  /**
   * Take a chore currently held by another member — grab it as a self-claim
   * ("covering" for someone out/sick). The server displaces the holder and
   * lands a Claimed (NOT a sticky Assigned), so a recurring chore returns to the
   * pile after the taker completes it. Optimistic end-state is the same as claim.
   */
  async take(choreId: number): Promise<void> {
    const me = this.currentUserId;
    const call = (c: ChoreDto) => takeChore(c.id, c.version);
    if (this.isMultiPerson(choreId)) {
      await this.runMultiPersonMutation(choreId, call, 'That chore changed — board refreshed.');
      return;
    }
    await this.runOptimistic(
      choreId,
      {
        assigneeUserId: me,
        assignmentKind: 'claimed',
        claimedAt: new Date().toISOString(),
        isClaimStale: false,
      },
      call,
      'That chore changed — board refreshed.',
    );
  }

  /** Drop a chore the current user holds (returns it to the pile). */
  async drop(choreId: number): Promise<void> {
    const call = (c: ChoreDto) => dropChore(c.id, c.version);
    if (this.isMultiPerson(choreId)) {
      await this.runMultiPersonMutation(choreId, call, 'That chore changed — board refreshed.');
      return;
    }
    await this.runOptimistic(
      choreId,
      { assigneeUserId: null, assignmentKind: 'none', claimedAt: null, isClaimStale: false },
      call,
      'That chore changed — board refreshed.',
    );
  }

  /**
   * Mark a chore done. `extra` may carry a note / already-uploaded photo path
   * and — for multi-person (co-sign) chores — the `participantUserIds` recorded
   * via the complete dialog (WP-07). The `api.ts` CompleteRequest already has
   * the field; we pass it straight through.
   *
   * SINGLE-PERSON (`requiredCount == 1`): the EXISTING optimistic path —
   * stamp `lastCompletedAt` then commit the returned DTO. Behaviorally identical
   * to before this WP.
   *
   * MULTI-PERSON (`requiredCount > 1`): no optimistic `{ lastCompletedAt }`
   * patch (a partial co-sign is NOT "done"); fire then reconcile so the card
   * shows the authoritative "X of N" (or drops off when the count is satisfied).
   * The mutation response can't signal progress (returns completedCount=0), so
   * the board refetch is the only correct source — see WP-07.
   */
  async complete(
    choreId: number,
    extra?: { note?: string | null; photoPath?: string | null; participantUserIds?: number[] },
  ): Promise<void> {
    const call = (c: ChoreDto) =>
      completeChore(c.id, {
        note: extra?.note ?? null,
        photoPath: extra?.photoPath ?? null,
        participantUserIds: extra?.participantUserIds,
        version: c.version,
      } satisfies CompleteRequest);

    if (this.isMultiPerson(choreId)) {
      await this.runMultiPersonMutation(choreId, call, 'That chore changed — board refreshed.');
    } else {
      const outcome = await this.runOptimistic(
        choreId,
        // Optimistically reflect "just completed" by stamping lastCompletedAt.
        // We do NOT recompute dueness/colorTier — the authoritative post-completion
        // tier (e.g. recurring chore's next dueness) comes from the returned DTO.
        { lastCompletedAt: new Date().toISOString() },
        call,
        'That chore changed — board refreshed.',
      );
      // A finished one-off is off the server's board. Left here until the next poll, its card still
      // offers Done, and a second tap would log the chore again.
      if (outcome === 'ok' && this.board && this.choreById(choreId)?.recurrenceMode === 'OneOff') {
        this.board.chores = this.board.chores.filter((c) => c.id !== choreId);
      }
    }
    // A completion shifts the distribution — invalidate the cached equity so it
    // reloads when next viewed (or now, if the equity lens is active). The
    // single-person happy path doesn't refetch the board, so this is its only
    // equity hook; the multi-person path already reconciled via setBoard (which
    // also invalidates), and a 409/4xx reconciled the same way.
    this.invalidateEquity();
  }

  /**
   * Snooze / set-next-due (the board quick-snooze). `request.days` snoozes N days from today; `request.until`
   * is an explicit "YYYY-MM-DD"; both omitted/null ⇒ un-snooze. The server resolves the floor in the household
   * timezone (MN4 — no client date math). Optimistic patch is just `{ isSnoozed }`: the section logic keys on
   * `isSnoozed` so the card moves to "Coming up" / out of the pile at once; the authoritative
   * `dueState`/`colorTier`/`nextDueAt`/`snoozedUntil` come from the returned DTO (the chip binds `nextDueAt`).
   * Multi-person chores take the reconcile path (the single-chore response carries no live co-sign progress).
   */
  async snooze(choreId: number, request: { days?: number; until?: string | null }): Promise<void> {
    const call = (c: ChoreDto) =>
      snoozeChore(
        c.id,
        request.days != null
          ? { days: request.days, version: c.version }
          : { until: request.until ?? null, version: c.version },
      );

    if (this.isMultiPerson(choreId)) {
      await this.runMultiPersonMutation(choreId, call, 'That chore changed — board refreshed.');
    } else {
      const isUnsnooze = request.days == null && (request.until ?? null) === null;
      await this.runOptimistic(
        choreId,
        { isSnoozed: !isUnsnooze },
        call,
        'That chore changed — board refreshed.',
      );
    }
    // Snooze shifts the up-for-grabs / falling-behind equity counts (WP-04) — invalidate the cached payload.
    this.invalidateEquity();
  }

  // ── Roster (multi-person named soft roster, rework) ───────────────────────
  // All three are multi-person-only and use the runMultiPersonMutation path
  // (fire → reconcile via the board GET; never auto-retry on 409/4xx — MN4).

  /**
   * Commit the current user to a multi-person chore's roster ("I'm in" — self-opt-in or confirming an
   * assignment). The single-chore response carries an empty roster, so we reconcile via the board GET.
   */
  async commit(choreId: number): Promise<void> {
    await this.runMultiPersonMutation(
      choreId,
      (c) => commitRoster(c.id, c.version),
      'That chore changed — board refreshed.',
    );
  }

  /** Leave a multi-person chore's roster (decline / "not me"). */
  async leave(choreId: number): Promise<void> {
    await this.runMultiPersonMutation(
      choreId,
      (c) => leaveRoster(c.id, null, c.version),
      'That chore changed — board refreshed.',
    );
  }

  /** Assign a named member to a multi-person chore's roster (Assigned — from the edit sheet). */
  async assign(choreId: number, subjectUserId: number): Promise<MutationOutcome> {
    return this.runMultiPersonMutation(
      choreId,
      (c) => assignRoster(c.id, subjectUserId, c.version),
      'That chore changed — board refreshed.',
    );
  }

  /**
   * Remove a NAMED member from a multi-person chore's roster. Server-guarded:
   * only the chore's creator or owner may remove someone else (anyone may remove
   * themselves via `leave`). A rejected remove reconciles + surfaces a notice.
   */
  async removeFromRoster(choreId: number, subjectUserId: number): Promise<MutationOutcome> {
    return this.runMultiPersonMutation(
      choreId,
      (c) => leaveRoster(c.id, subjectUserId, c.version),
      'That chore changed — board refreshed.',
    );
  }

  /**
   * Reconcile a multi-person chore's named roster to a chosen member set (the
   * edit sheet's "Assign people"). Diffs `selectedUserIds` against
   * `originalRoster` (the roster captured at edit time): assigns anyone newly
   * selected, removes anyone deselected who is still assigned/in. DONE members
   * are never removed — their contribution stands. Runs sequentially so each op
   * carries a fresh version (every roster mutation reconciles the board). Adding
   * is unguarded; removing OTHERS is creator/owner-only server-side, so a rejected
   * remove just surfaces a gentle notice and the board reconciles to the truth.
   *
   * A conflicted/rejected op keeps the chore's key pending until its reconcile lands (quest 41337b6f),
   * so the loop WAITS for that reconcile before the next op — which then carries the fresh version, as
   * the old awaited reconcile gave it — instead of being skipped silently (council r6). Returns 'ok'
   * when every op went through, else the first other outcome.
   */
  async applyRosterSelection(
    choreId: number,
    originalRoster: { userId: number; state: RosterState }[],
    selectedUserIds: number[],
  ): Promise<MutationOutcome> {
    const selected = new Set(selectedUserIds);
    const currentIds = new Set(originalRoster.map((m) => m.userId));
    const toAdd = selectedUserIds.filter((id) => !currentIds.has(id));
    const toRemove = originalRoster
      .filter((m) => m.state !== 'done' && !selected.has(m.userId))
      .map((m) => m.userId);
    const ops = [
      ...toAdd.map((id) => () => this.assign(choreId, id)),
      ...toRemove.map((id) => () => this.removeFromRoster(choreId, id)),
    ];
    let result: MutationOutcome = 'ok';
    for (const op of ops) {
      const outcome = await op();
      if (outcome === 'conflict' || outcome === 'rejected') await this.settled();
      if (outcome !== 'ok' && result === 'ok') result = outcome;
    }
    return result;
  }

  /**
   * Hand a chore off to another member, or back to the pile (targetUserId null).
   */
  async handOff(choreId: number, targetUserId: number | null): Promise<MutationOutcome> {
    const toPile = targetUserId == null;
    const call = (c: ChoreDto) => handOffChore(c.id, { targetUserId, version: c.version });
    if (this.isMultiPerson(choreId)) {
      return this.runMultiPersonMutation(choreId, call, 'That chore changed — board refreshed.');
    }
    return this.runOptimistic(
      choreId,
      toPile
        ? { assigneeUserId: null, assignmentKind: 'none', claimedAt: null, isClaimStale: false }
        : {
            // Hand-off to a member is a deliberate Assigned server-side
            // (SetAssigned) — reflect that optimistically so the taker doesn't
            // see a "Drop" flash (Drop is Claimed-only) before the board GET.
            assigneeUserId: targetUserId,
            assignmentKind: 'assigned',
            claimedAt: new Date().toISOString(),
            isClaimStale: false,
          },
      call,
      'That chore changed — board refreshed.',
    );
  }

  /**
   * Create a chore (quick-add). NOT optimistic — a new chore has no id/version
   * to reconcile against and the server-computed dueness/rollups are needed, so
   * we POST then refetch the whole board to render the new card authoritatively.
   * Returns the created chore so the caller can chain a photo upload if needed.
   * Throws on failure so the dialog can keep itself open + surface the error.
   */
  async create(body: CreateChoreRequest, attempt?: AddAttempt): Promise<ChoreDto> {
    const requestId = attempt?.requestId ?? body.requestId;
    // run() (reload 'always'): the board refetch starts when the write settles; it is not awaited.
    // Rejects with the call's error so the dialog can keep itself open.
    const created = await this.#resource.run({
      call: async () => {
        // The create unsettled before this send, this one's earlier send or another: a refusal saved nothing, so it stays.
        const earlier = this.unsettledCreate;
        if (attempt) this.unsettledCreate = { ...attempt, mark: Infinity };
        try {
          return await createChore(requestId ? { ...body, requestId } : body);
        } catch (e) {
          const failure = classifyFailure(e);
          if (attempt && failure === 'failed') {
            this.unsettledCreate = { ...attempt, mark: this.#fetchSeq };
          } else if (failure === 'rejected' && this.unsettledCreate?.requestId === requestId) {
            this.unsettledCreate = earlier;
          } else if (failure === 'conflict' && this.unsettledCreate?.requestId === requestId) {
            this.unsettledCreate = null;
          }
          throw e;
        }
      },
    });
    if (this.unsettledCreate?.requestId === requestId) this.unsettledCreate = null;
    return created;
  }

  /**
   * Edit a chore's metadata (name, description, room, recurrence, effort, owner,
   * photoPath) via PUT /api/chores/{id}. Optimistic — applies the expected updates
   * at once and reconciles on failure.
   *
   * Assignment is NOT editable here (v1.0 D6 — moves only via claim/handoff).
   * No client date math (MN9) — anchorDate/daysOfWeek/intervalDays come straight
   * from the caller (mapped in EditChoreSheet).
   *
   * On 409 (xmin conflict): roll back + reconcile + info toast.
   * On other 4xx: roll back + reconcile + info toast.
   * On network/5xx: roll back + error toast.
   *
   * The reconcile (loadBoard) path calls setBoard → invalidateEquity, so equity
   * cache invalidation is handled automatically there. On the happy path the
   * returned DTO replaces the chore in-place; equity is also invalidated (a name/
   * room/recurrence change could affect the board the digest reads, even if the
   * equity endpoint caches on completions).
   */
  async edit(choreId: number, body: UpdateChoreRequest): Promise<MutationOutcome> {
    // Optimistic patch: apply the editable fields we can preview before the
    // round-trip. We intentionally don't touch assignee/assignment fields (D6).
    const patch: Partial<ChoreDto> = {
      name: body.name,
      description: body.description ?? null,
      recurrenceMode: body.recurrenceMode,
      effortTier: body.effortTier,
      ownerUserId: body.ownerUserId ?? null,
    };
    // Phase 13: mirror the room membership set optimistically ONLY when the edit carries it
    // (undefined = preserve; the server keeps the existing memberships).
    if (body.roomIds !== undefined) patch.roomIds = body.roomIds;
    const lastDone = this.choreById(choreId)?.lastCompletedAt;
    const outcome = await this.runOptimistic(
      choreId,
      patch,
      (_snapshot) => updateChore(choreId, body),
      'Someone edited that chore at the same time — board refreshed.',
    );
    // Lowering the people needed can finish the chore. A finished one-off is off the server's board (see complete()).
    const saved = this.choreById(choreId);
    if (outcome === 'ok' && this.board && saved?.recurrenceMode === 'OneOff' && saved.lastCompletedAt !== lastDone) {
      this.board.chores = this.board.chores.filter((c) => c.id !== choreId);
    }
    // On the happy path `runOptimistic` replaced the chore with the returned DTO
    // but did NOT call setBoard, so invalidate equity manually here.
    this.invalidateEquity();
    // The edit sheet stops on anything but 'ok' (council r6): after a conflict the chore stays pending
    // until the reconcile lands, so a follow-on assignment would otherwise be skipped silently.
    return outcome;
  }

  /**
   * Seed the household with the starter chore set (POST /api/chores/seed-starter).
   * Idempotent server-side — safe to call repeatedly; `seeded: false` if already done.
   * On success: refetch the board (which calls setBoard → invalidateEquity) + success toast.
   * On failure: error toast (no board mutation to roll back).
   */
  async seedStarter(): Promise<void> {
    let result: { seeded: boolean };
    try {
      // Refetch the board so new chores appear (run's reload 'always'; setBoard calls invalidateEquity).
      // seeded=false is idempotent (already had chores) — the refetch still keeps the board fresh.
      result = await this.#resource.run({ call: () => apiSeedStarter() });
    } catch {
      showToast({ message: "Couldn't load starter chores. Please try again.", kind: 'error' });
      return;
    }
    // No toast for seeded=false, so there's no noise.
    if (result.seeded) showToast({ message: 'Starter chores added.', kind: 'success' });
  }

  /**
   * Delete a chore: optimistic removal; on ANY failure the card goes back at its index (item-scoped —
   * the old path appended it, and only on a network failure) and the board refetches ('on-error',
   * spec §5 row 10: remove keeps "reconcile on any error").
   */
  async remove(choreId: number): Promise<void> {
    if (this.isPending(choreId)) return;
    const board = this.board;
    if (!board) return;
    const idx = board.chores.findIndex((c) => c.id === choreId);
    if (idx < 0) return;
    const removed = board.chores[idx];

    await this.#resource.mutate({
      key: choreId,
      optimistic: () => {
        board.chores = board.chores.filter((c) => c.id !== choreId);
        return () => {
          const current = this.board;
          if (!current || current.chores.some((c) => c.id === choreId)) return;
          const restored = [...current.chores];
          restored.splice(Math.min(idx, restored.length), 0, removed);
          current.chores = restored;
        };
      },
      call: () => deleteChore(choreId, removed.version),
      reload: 'on-error',
      messages: {
        conflict: 'That chore changed — board refreshed.',
        rejected: 'That chore changed — board refreshed.',
        failed: FAILED_MESSAGE,
      },
    });
  }

  // ─────────────────────────────────────────────────────────────────────────
  // Checklist / subtasks (Phase 14) — VERSIONLESS / last-write-wins.
  //
  // These are deliberately NOT on the optimistic `runOptimistic`/xmin path: a
  // subtask carries no concurrency token, never gates completion, and a check
  // mid-conflict is not worth a 409 dance. The model is simpler: mutate
  // `board.chores[i].subtasks` IN PLACE (deep-reactive per M11), fire the
  // versionless API call, and on ANY error refetch the board (`reload: 'on-error'`)
  // + a toast. They are UN-KEYED writes (no `key`) — a subtask op must never
  // disable the whole card's chore controls (spec A4). They still open the board's
  // write window, so no board GET that overlaps them can commit (quest 41337b6f).
  // NO Date is built here.
  // ─────────────────────────────────────────────────────────────────────────

  /**
   * Add a checklist item to a chore. Add is infrequent, so we await then push
   * the server DTO (no temp id) — keeping the list sorted by sortOrder. A
   * blank/whitespace title is ignored client-side (no call).
   */
  async addSubtask(choreId: number, title: string): Promise<void> {
    if (!this.board) return;
    const chore = this.choreById(choreId);
    if (!chore) return;
    const trimmed = title.trim();
    if (!trimmed) return;
    const message = "Couldn't add that item — the list was refreshed.";
    await this.#resource.mutate({
      call: () => createSubtask(choreId, { title: trimmed }),
      commit: (created) => {
        const current = this.choreById(choreId);
        if (!current) return;
        current.subtasks = sortSubtasks([...current.subtasks, created]);
      },
      reload: 'on-error',
      messages: { conflict: message, rejected: message, failed: message },
    });
  }

  /**
   * Toggle a checklist item's done state — the HOT path, so it's optimistic:
   * flip `isDone` in place immediately, then PUT. Replace with the returned DTO
   * on success; roll back + reconcile + toast on error.
   */
  async toggleSubtask(choreId: number, subtaskId: number, isDone: boolean): Promise<void> {
    if (!this.board) return;
    const chore = this.choreById(choreId);
    if (!chore) return;
    const item = chore.subtasks.find((s) => s.id === subtaskId);
    if (!item) return;
    const previous = item.isDone;
    const previousActor = item.completedByUserId;
    const previousAt = item.completedAt;
    const message = "Couldn't update that item — the list was refreshed.";
    await this.#resource.mutate({
      optimistic: () => {
        // Optimistic — must feel instant. Show ME as the actor immediately on a tick; clear on untick.
        // completedAt stays null until the authoritative DTO swaps in (the store builds NO Date — MN).
        item.isDone = isDone;
        item.completedByUserId = isDone ? this.currentUserId : null;
        item.completedAt = null;
        // Roll back the optimistic flip + actor (the reconcile then resyncs to be safe).
        return () => {
          const cur = this.choreById(choreId)?.subtasks.find((s) => s.id === subtaskId);
          if (cur) {
            cur.isDone = previous;
            cur.completedByUserId = previousActor;
            cur.completedAt = previousAt;
          }
        };
      },
      call: () => updateSubtask(choreId, subtaskId, { isDone }),
      commit: (updated) => this.replaceSubtask(choreId, updated),
      reload: 'on-error',
      messages: { conflict: message, rejected: message, failed: message },
    });
  }

  /**
   * Re-order a chore's checklist (versionless). Apply the new order in place (set each
   * sortOrder to its index so the row order is stable), persist via the bulk reorder
   * endpoint, and reconcile + toast on error. Un-keyed: never disables the card.
   */
  async reorderSubtasks(choreId: number, orderedIds: number[]): Promise<void> {
    if (!this.board) return;
    const chore = this.choreById(choreId);
    if (!chore) return;
    const byId = new Map(chore.subtasks.map((s) => [s.id, s]));
    const reordered = orderedIds
      .map((id) => byId.get(id))
      .filter((s): s is ChoreSubtaskDto => s !== undefined);
    // Guard: if the id set doesn't line up (stale), just resync rather than risk dropping items.
    if (reordered.length !== chore.subtasks.length) {
      await this.#resource.load();
      return;
    }
    const message = "Couldn't save the new order — the list was refreshed.";
    const previousOrder = chore.subtasks.map((s) => [s.id, s.sortOrder] as const);
    await this.#resource.mutate({
      optimistic: () => {
        reordered.forEach((s, i) => (s.sortOrder = i)); // optimistic in-place
        chore.subtasks = reordered;
        // Undo puts the old order back on the items still present (council r6: if the refetch fails
        // too, the rejected order must not stay on screen); the refetch then brings server truth.
        return () => {
          const current = this.choreById(choreId);
          if (!current) return;
          const byIdNow = new Map(current.subtasks.map((s) => [s.id, s]));
          for (const [id, sortOrder] of previousOrder) {
            const s = byIdNow.get(id);
            if (s) s.sortOrder = sortOrder;
          }
          current.subtasks = sortSubtasks(current.subtasks);
        };
      },
      call: () => reorderSubtasks(choreId, orderedIds),
      reload: 'on-error', // and the refetch reconciles, as before
      messages: { conflict: message, rejected: message, failed: message },
    });
  }

  /**
   * Rename a checklist item (optimistic). A blank/whitespace title is ignored
   * client-side (no call). Replace with the server DTO on success; roll back +
   * reconcile + toast on error.
   */
  async renameSubtask(choreId: number, subtaskId: number, title: string): Promise<void> {
    if (!this.board) return;
    const chore = this.choreById(choreId);
    if (!chore) return;
    const item = chore.subtasks.find((s) => s.id === subtaskId);
    if (!item) return;
    const trimmed = title.trim();
    if (!trimmed) return; // ignore blank rename
    if (trimmed === item.title) return; // no-op
    const previous = item.title;
    const message = "Couldn't rename that item — the list was refreshed.";
    await this.#resource.mutate({
      optimistic: () => {
        item.title = trimmed; // optimistic
        return () => {
          const cur = this.choreById(choreId)?.subtasks.find((s) => s.id === subtaskId);
          if (cur) cur.title = previous;
        };
      },
      call: () => updateSubtask(choreId, subtaskId, { title: trimmed }),
      commit: (updated) => this.replaceSubtask(choreId, updated),
      reload: 'on-error',
      messages: { conflict: message, rejected: message, failed: message },
    });
  }

  /**
   * Remove a checklist item (optimistic splice). Reconcile + toast on error (the refetch restores it).
   */
  async removeSubtask(choreId: number, subtaskId: number): Promise<void> {
    if (!this.board) return;
    const chore = this.choreById(choreId);
    if (!chore) return;
    const item = chore.subtasks.find((s) => s.id === subtaskId);
    if (!item) return;
    const message = "Couldn't remove that item — the list was refreshed.";
    const index = chore.subtasks.findIndex((s) => s.id === subtaskId);
    await this.#resource.mutate({
      optimistic: () => {
        chore.subtasks = chore.subtasks.filter((s) => s.id !== subtaskId); // optimistic
        // Undo re-inserts the item at its index if it is still absent (council r6: if the refetch
        // fails too, the item must not stay deleted on screen).
        return () => {
          const current = this.choreById(choreId);
          if (!current || current.subtasks.some((s) => s.id === subtaskId)) return;
          const restored = [...current.subtasks];
          restored.splice(Math.min(index, restored.length), 0, item);
          current.subtasks = restored;
        };
      },
      call: () => deleteSubtask(choreId, subtaskId),
      reload: 'on-error',
      messages: { conflict: message, rejected: message, failed: message },
    });
  }

  /** Replace one subtask in a chore's list with the authoritative server DTO (kept sorted). */
  private replaceSubtask(choreId: number, updated: ChoreSubtaskDto): void {
    const chore = this.choreById(choreId);
    if (!chore) return;
    chore.subtasks = sortSubtasks(
      chore.subtasks.map((s) => (s.id === updated.id ? updated : s)),
    );
  }
}

/** Stable ordering for a chore's checklist — by sortOrder, then id for ties. */
function sortSubtasks(items: ChoreSubtaskDto[]): ChoreSubtaskDto[] {
  return [...items].sort((a, b) => a.sortOrder - b.sortOrder || a.id - b.id);
}

/**
 * The single shared store instance. Components import this and read its
 * `$state`/`$derived` fields reactively. We export the INSTANCE (not the runes
 * themselves) so the CORRECTIONS rune-export rule is respected.
 */
export const boardStore = new BoardStore();

/** Resolve a member for avatar display; null when unknown/unassigned. */
export function memberFor(userId: number | null | undefined): MemberDto | null {
  if (userId == null) return null;
  return boardStore.membersById.get(userId) ?? null;
}

/**
 * Resolve a room rollup (name + icon) for a chore's roomId, for the per-card
 * room locator chip. null when the chore is roomless (the virtual General group)
 * or the roomId is unknown — callers render no chip in that case.
 */
export function roomFor(roomId: number | null | undefined): RoomRollupDto | null {
  if (roomId == null) return null;
  return boardStore.roomsById.get(roomId) ?? null;
}

/**
 * Coerce a persisted `userDefaultView` string to a canonical `ChoreLensId`.
 * null/blank/unknown ⇒ null (⇒ Up-for-grabs default). The server allowlist
 * is authoritative (ChoreLens.All), but we re-validate defensively so an
 * unexpected value never selects a non-existent lens.
 */
function coerceLens(view: string | null): ChoreLensId | null {
  if (!view) return null;
  return (CHORE_LENSES as readonly string[]).includes(view) ? (view as ChoreLensId) : null;
}
