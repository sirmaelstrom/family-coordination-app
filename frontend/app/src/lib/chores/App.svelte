<script lang="ts">
  import { untrack } from 'svelte';
  import type { ChoreDto, ShellContext } from './lib/types';
  import { uploadChorePhoto, createSubtask, ApiError } from './lib/api';
  import { boardStore } from './lib/state.svelte';
  import { startLiveness, type LivenessHandle } from '#lib/liveness.ts';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import { wide } from '#lib/shared/viewport.ts';
  import Reach from '#lib/shell/Reach.svelte';
  import Icon from '#lib/shell/Icon.svelte';
  import PageHead from '#lib/shell/PageHead.svelte';
  import ViewSwitcher from './lib/components/ViewSwitcher.svelte';
  import PileControls from './lib/components/PileControls.svelte';
  import NeedsAttentionBoard from './lib/components/NeedsAttentionBoard.svelte';
  import RoomsDashboard from './lib/components/RoomsDashboard.svelte';
  import EquityBoard from './lib/components/EquityBoard.svelte';
  import RecapBoard from './lib/components/RecapBoard.svelte';
  import LedgerBoard from './lib/components/LedgerBoard.svelte';
  import QuickAddSheet, { type QuickAddValue } from './lib/components/QuickAddSheet.svelte';
  import EditChoreSheet from './lib/components/EditChoreSheet.svelte';
  import HandOffPicker from './lib/components/HandOffPicker.svelte';
  import CompleteDialog from './lib/components/CompleteDialog.svelte';
  import DigestSettings from './lib/components/DigestSettings.svelte';
  import PhotoLightbox from './lib/components/PhotoLightbox.svelte';
  import { assignableMembers } from './lib/assignable';
  import { nextAttemptFor, openAddAttempt, type AddAttempt } from '#lib/data/addRequest.ts';

  // ───────────────────────────────────────────────────────────────────────
  // Root of the chores island. Fetches the ONE board payload into the shared
  // store, then renders the view control + the active view. Model A board IA
  // (Phase 14): a single attention-sectioned board with a PRIMARY filter
  // (Up for grabs / Mine / All — lens ids up-for-grabs / mine / needs-attention)
  // plus two on-demand ORGANIZERS (Rooms / Equity). Every view is a CLIENT-SIDE
  // grouping of that one payload (M11) — switching never refetches. All
  // dueness/decay is SERVER-computed (M5/M6): this component never derives
  // dueness and never builds a Date from 'YYYY-MM-DD'.
  //
  // WP-11 wired the mutation handlers (shared by every view via ChoreCard).
  // The roaming per-user default view: the store opens onto `board.userDefaultView`
  // on first load (null ⇒ Up for grabs) and persists changes via PATCH
  // /api/chores/me/default-view (server-stored on User.ChoresDefaultView so it
  // roams across devices — NOT localStorage).
  // ───────────────────────────────────────────────────────────────────────

  interface Props {
    ctx: ShellContext;
  }

  let { ctx }: Props = $props();

  const store = boardStore;

  /** A phone's title row has room for one switch, not for two. */
  const pileOnBar = $derived(wide.current || store.showFitsMeChip);

  let liveness: LivenessHandle | null = null;

  // ── Quick-add + hand-off + edit + digest-settings dialog state ───────────
  let quickAddOpen = $state(false);
  let quickAddSubmitting = $state(false);
  let createAttempt: AddAttempt = openAddAttempt();
  let handOffOpen = $state(false);
  let handOffChore = $state<ChoreDto | null>(null);
  // The shared member picker serves both "hand off / reassign" (held chores) and
  // "assign" (up-for-grabs chores). The mode only changes copy + whether the
  // "Leave for anyone" pile row shows — both call store.handOff on select.
  let pickerMode = $state<'handoff' | 'assign'>('handoff');
  let completeOpen = $state(false);
  let completeChore = $state<ChoreDto | null>(null);
  let editOpen = $state(false);
  let editChore = $state<ChoreDto | null>(null);
  let digestSettingsOpen = $state(false);

  // History lens ("Look back") sub-view. C-leads: default to the ledger; the logbook
  // (the evolved recap) loads lazily on first toggle. COMPONENT-LOCAL state — not the
  // store, and not a new lens id (the canonical lens stays `recap`; WP-09 relabels
  // the display only, so ChoreLens.All is not churned).
  let historySubview = $state<'ledger' | 'logbook'>('ledger');

  // The board loader lives in the STORE (store.loadBoard — a Resource, quest 41337b6f): a newer load
  // supersedes an older one, no load is dispatched while a chore write is pending (it is owed and runs
  // once at settle), and a GET already in flight when a write starts is retired — so a pre-mutation
  // snapshot can never land after the write and undo it, in either response order.
  function loadBoard() {
    // A load never rejects for a failed GET (that sets store.error); only a throwing callback — a
    // programming error — rejects. Report it rather than leave an unhandled rejection (council r6).
    store.loadBoard().catch((e) => console.error('chores: the board load threw', e));
  }

  // ── Card action handlers (optimistic mutations live in the store) ─────────
  // The store owns the optimistic update + xmin-409 reconciliation; these are
  // thin pass-throughs so any lens (WP-12) can reuse the same handlers.
  function handleClaim(chore: ChoreDto) {
    store.claim(chore.id);
  }
  function handleDrop(chore: ChoreDto) {
    store.drop(chore.id);
  }
  function handleCommit(chore: ChoreDto) {
    store.commit(chore.id);
  }
  function handleLeave(chore: ChoreDto) {
    store.leave(chore.id);
  }
  function handleComplete(chore: ChoreDto) {
    // Multi-person (co-sign) chore → open the participant dialog so the present
    // member can record who's marking it done (D7). Single-person chore → keep
    // the exact one-tap Done (unchanged): complete immediately, no dialog.
    if (chore.requiredCount > 1) {
      completeChore = chore;
      completeOpen = true;
    } else {
      store.complete(chore.id);
    }
  }
  function handleCompleteSubmit(participantUserIds: number[]) {
    const chore = completeChore;
    completeOpen = false;
    completeChore = null;
    if (chore) store.complete(chore.id, { participantUserIds });
  }
  function handleHandOff(chore: ChoreDto) {
    pickerMode = 'handoff';
    handOffChore = chore;
    handOffOpen = true;
  }
  /**
   * Assign an up-for-grabs chore to a chosen member. Opens the SAME member picker
   * in "assign" mode; selecting a member runs store.handOff (a member target lands
   * a deliberate Assigned server-side — see ChoreService.HandOffAsync). No new
   * endpoint: assigning from the pile is just a hand-off with no current holder.
   */
  function handleAssign(chore: ChoreDto) {
    pickerMode = 'assign';
    handOffChore = chore;
    handOffOpen = true;
  }
  function handleHandOffSelect(targetUserId: number | null) {
    const chore = handOffChore;
    handOffOpen = false;
    handOffChore = null;
    if (chore) store.handOff(chore.id, targetUserId);
  }
  function handleTake(chore: ChoreDto) {
    // Take a chore currently held by someone else — grab it as a self-claim in
    // one tap (covering for someone out/sick). No coordination with the holder
    // needed; lands a Claimed (not a sticky assignment), so a recurring chore
    // returns to the pile after this user completes it.
    store.take(chore.id);
  }

  /** Open the edit sheet for a chore. */
  function handleEdit(chore: ChoreDto) {
    editChore = chore;
    editOpen = true;
  }

  /**
   * Snooze / un-snooze a chore (board quick-snooze). Thin pass-through to the
   * store's optimistic snooze; the server resolves the floor date in the household
   * timezone (MN4). `request.days` = N days from today; `request.until` = explicit
   * "YYYY-MM-DD"; both omitted ⇒ un-snooze.
   */
  function handleSnooze(chore: ChoreDto, request: { days?: number; until?: string | null }) {
    store.snooze(chore.id, request);
  }

  /** Seed the starter set (shown only when the board is empty). */
  async function handleSeedStarter() {
    await store.seedStarter();
  }

  // ── Quick-add (create → optional two-step photo upload, council C2) ───────
  async function handleQuickAdd(value: QuickAddValue) {
    quickAddSubmitting = true;
    const before = createAttempt;
    try {
      // 1. POST the create JSON (no file in the body).
      const attempt = (createAttempt = nextAttemptFor(createAttempt, value.request));
      const created = await store.create(value.request, attempt);
      createAttempt = openAddAttempt();
      // 2. Checklist items: a new chore has no id until now, so create each item
      //    against the returned id (versionless). One bad item shouldn't block.
      for (const title of value.subtasks) {
        try {
          await createSubtask(created.id, { title });
        } catch {
          // Skip a failed item; the chore + the rest still land.
        }
      }
      // 3. If a photo was chosen, upload it to the dedicated /photo route.
      if (value.photo) {
        try {
          await uploadChorePhoto(created.id, value.photo);
        } catch {
          // The chore exists; only the photo failed. Don't block the create.
          showToast({ message: "Chore added, but the photo didn't upload.", kind: 'info' });
        }
      }
      // Refetch once so the new checklist + photo render (store.create's reconcile
      // was dispatched BEFORE these follow-on writes, so it may not carry them; this
      // newer load supersedes it).
      if (value.subtasks.length > 0 || value.photo) {
        await store.loadBoard();
      }
      quickAddOpen = false;
      showToast({ message: `Added “${created.name}”.`, kind: 'success' });
    } catch (e) {
      // Create rejected — keep the sheet open so the user can fix + retry.
      if (e instanceof ApiError && e.isConflict) {
        createAttempt = openAddAttempt();
        showToast({ message: e.message, kind: 'error' });
      } else if (e instanceof ApiError && e.isClientRejection) {
        // Refused outright, so nothing was saved: the sheet's send before it keeps its id, for the text it was sent with.
        createAttempt = before;
        showToast({ message: "That chore couldn't be added — check the details.", kind: 'error' });
      } else {
        showToast({ message: 'Something went wrong adding the chore.', kind: 'error' });
      }
    } finally {
      quickAddSubmitting = false;
    }
  }

  $effect(() => {
    // One-time mount setup. MUST run exactly once — `loadBoard()` synchronously
    // reads `store.board` (the spinner-on-first-load check) and its async
    // `setBoard` REWRITES it, so WITHOUT untrack the effect would subscribe to the
    // very state it updates → an infinite fetch→setBoard→re-run loop (~tens of
    // req/s). `untrack` gives the body no reactive deps; liveness drives refreshes.
    untrack(() => {
      // Seed the viewing user's id once mounted (drives the Mine lens + "You").
      store.currentUserId = ctx.userId;
      // The store owns the loader (liveness, Retry and the post-write reconcile share it).
      loadBoard();
      // Liveness: ~20s poll while visible + immediate refetch on refocus; pauses
      // while hidden. NOT Blazor DataNotifier/PollingService (MN2).
      liveness = startLiveness(loadBoard);
    });
    return () => {
      liveness?.stop();
      liveness = null;
    };
  });

  // ── Equity fetch-on-open (the ONLY non-board fetcher — M11) ───────────────
  // Load the equity payload when the Equity lens is open and the cache is stale
  // (`!equityLoaded`). Reading `equityWindow` makes the effect re-run on a window
  // switch (which the store also marks stale via setEquityWindow). The four v1.0
  // lenses never trigger a fetch — they group the one board payload. A user who
  // defaulted onto Equity lands here on mount (the store opens onto their default
  // lens) and loads it the same way. The store guards re-entrancy + window races.
  $effect(() => {
    // Track the window so a switch re-runs this effect.
    const _window = store.equityWindow;
    void _window;
    // Guard on `!equityError` so a FAILED load does not auto-retry forever: on error
    // `equityLoaded` stays false, so without this the effect would re-fire the moment
    // `equityLoading` clears. The explicit Retry (and a window switch) clears the error.
    if (
      store.lens === 'equity' &&
      !store.equityLoaded &&
      !store.equityLoading &&
      !store.equityError
    ) {
      store.loadEquity();
    }
  });

  // ── Ledger fetch-on-open (C-leads — the history lens's default sub-view) ──
  // Load the ledger when the history lens ('recap') is open ON THE LEDGER sub-view
  // and the cache is stale. Gated on `historySubview === 'ledger'` so opening the
  // lens fetches ONLY the ledger (no double-fetch of the logbook). Same guarded
  // shape as the equity/recap effects (re-entrancy + no auto-retry loop, MN10).
  $effect(() => {
    if (
      store.lens === 'recap' &&
      historySubview === 'ledger' &&
      !store.ledgerLoaded &&
      !store.ledgerLoading &&
      !store.ledgerError
    ) {
      store.loadLedger();
    }
  });

  // ── Logbook (recap) fetch-on-open — now LAZY on the logbook sub-view ───────
  // The evolved recap loads only when the user toggles to the logbook sub-view (was:
  // on any 'recap' lens open, before C-leads). Guard expression copied verbatim from
  // the equity effect + the sub-view gate (MN10 — no state read the effect also writes;
  // it settles once loaded, and a FAILED load waits for the Retry button, not a loop).
  $effect(() => {
    if (
      store.lens === 'recap' &&
      historySubview === 'logbook' &&
      !store.recapLoaded &&
      !store.recapLoading &&
      !store.recapError
    ) {
      store.loadRecap();
    }
  });
</script>

<div class="ch-container">
  <PageHead title="Chores">
    {#snippet actions()}
      {#if !pileOnBar}{@render pile()}{/if}
      <button type="button" class="ch-tool" aria-label="Digest settings" title="Digest settings" onclick={() => (digestSettingsOpen = true)}>
        <Icon name="settings" />
      </button>
      {#if wide.current}{@render adder()}{/if}
    {/snippet}
  </PageHead>

  <div class="ch-bar">
    <ViewSwitcher
      active={store.lens}
      defaultLens={store.defaultView ?? 'up-for-grabs'}
      saving={store.savingDefaultView}
      onSelect={(l) => store.setLens(l)}
      onSetDefault={(l) => store.saveDefaultView(l)}
    />
    {#if pileOnBar}{@render pile()}{/if}
  </div>

  {#if store.error}
    <div class="problem" role="alert">
      <span>{store.error}</span>
      <button type="button" class="b-text" onclick={loadBoard}>Retry</button>
    </div>
  {/if}

  {#if store.loading && !store.board}
    <p class="waiting">Loading the board…</p>
  {:else if store.board}
    <!--
      View routing (Model A board IA). The PRIMARY filters (Up for grabs / Mine /
      All) all render the SAME unified attention-sectioned board — only the
      filtered chore set differs (store.boardSections, driven by store.lens). The
      two ORGANIZERS (Rooms / Equity) render their own surfaces. Every view is a
      CLIENT-SIDE grouping of the ONE board payload — switching `store.lens` NEVER
      refetches (M11). All share the same optimistic card handlers.
    -->
    {#if store.lens === 'up-for-grabs' || store.lens === 'mine' || store.lens === 'needs-attention'}
      <NeedsAttentionBoard
        sections={store.boardSections}
        filterLens={store.lens}
        currentUserId={store.currentUserId}
        totalChores={store.boardTotalCount}
        isPending={(id) => store.isPending(id)}
        fitsMeActive={store.pileFitsMeActive}
        setAsideCount={store.pileSetAsideCount}
        onShowSetAside={() => store.togglePileFitsMe()}
        onClaim={handleClaim}
        onDrop={handleDrop}
        onComplete={handleComplete}
        onHandOff={handleHandOff}
        onTake={handleTake}
        onAssign={handleAssign}
        onCommit={handleCommit}
        onLeave={handleLeave}
        onEdit={handleEdit}
        onSnooze={handleSnooze}
      />
    {:else if store.lens === 'rooms'}
      <RoomsDashboard
        groups={store.roomGroups}
        currentUserId={store.currentUserId}
        isPending={(id) => store.isPending(id)}
        onClaim={handleClaim}
        onDrop={handleDrop}
        onComplete={handleComplete}
        onHandOff={handleHandOff}
        onTake={handleTake}
        onAssign={handleAssign}
        onCommit={handleCommit}
        onLeave={handleLeave}
        onEdit={handleEdit}
        onSnooze={handleSnooze}
      />
    {:else if store.lens === 'equity'}
      <!--
        Equity lens — the one lens with its own (separately cached) payload
        (store.equity via GET /api/chores/equity). The $effect above fetches it
        on open + on window change; completions/refetches invalidate it. NEUTRAL
        distribution, server values only (M12/MN9).
      -->
      <EquityBoard
        equity={store.equity}
        window={store.equityWindow}
        loading={store.equityLoading}
        error={store.equityError}
        onWindow={(w) => store.setEquityWindow(w)}
        onRetry={() => store.loadEquity()}
        onCapacity={(t) => store.saveCapacity(t)}
        savingCapacity={store.savingCapacity}
      />
    {:else if store.lens === 'recap'}
      <!--
        History lens ("Look back", Phase 15) — C-LEADS: opens on the LEDGER (the
        browsable completion ledger, GET /api/chores/ledger) with a sub-toggle to the
        LOGBOOK (the evolved recap, GET /api/chores/recap). Client-side switch only —
        no route change, no SPA fallback (M11). Each sub-view has its own cached
        payload + its own fetch-on-open $effect (above) + its own retry. The logbook
        loads lazily on first toggle. Server values only; NO client date math (MN9).
      -->
      <div class="ch-history">
        <div class="ch-history-toggle choices" role="tablist" aria-label="Look back view">
          <button
            type="button"
            role="tab"
            aria-selected={historySubview === 'ledger'}
            onclick={() => (historySubview = 'ledger')}
          >
            Ledger
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={historySubview === 'logbook'}
            onclick={() => (historySubview = 'logbook')}
          >
            Logbook
          </button>
        </div>
        {#if historySubview === 'ledger'}
          <LedgerBoard
            ledger={store.ledger}
            loading={store.ledgerLoading}
            error={store.ledgerError}
            onRetry={() => store.loadLedger()}
          />
        {:else}
          <RecapBoard
            recap={store.recap}
            loading={store.recapLoading}
            error={store.recapError}
            onRetry={() => store.loadRecap()}
          />
        {/if}
      </div>
    {/if}
  {:else if !store.loading && !store.error}
    <p class="waiting">No chore board data.</p>
  {/if}

  <!--
    Empty-board prompt: shown only when the board has loaded but has zero chores.
    Idempotent server-side — a second tap is a safe no-op.
  -->
  {#if store.board && store.board.chores.length === 0}
    <div class="nothing">
      <b>No chores yet. Want to start with a suggested set?</b>
      <button type="button" class="b-now" onclick={handleSeedStarter}>
        Load starter chores
      </button>
    </div>
  {/if}
</div>

<!-- They change the list, not which list it is, so they stand apart from the tabs and never slide out of sight. -->
{#snippet pile()}
  {#if store.lens === 'up-for-grabs' && store.board}
    <PileControls
      quickFirst={store.pileQuickFirst}
      onToggleQuickFirst={() => store.togglePileQuickFirst()}
      fitsMe={store.pileFitsMe}
      showFitsMe={store.showFitsMeChip}
      onToggleFitsMe={() => store.togglePileFitsMe()}
    />
  {/if}
{/snippet}

{#snippet adder()}
  <button type="button" class="b-plain ch-add" onclick={() => (quickAddOpen = true)} disabled={!store.board}>
    <Icon name="add" size={22} weight={2.3} /> Add a chore
  </button>
{/snippet}

{#if !wide.current}<Reach>{@render adder()}</Reach>{/if}

<QuickAddSheet
  open={quickAddOpen}
  submitting={quickAddSubmitting}
  members={store.board?.members ?? []}
  assignableUserIds={store.board?.assignableUserIds ?? []}
  rooms={store.board?.rooms ?? []}
  onClose={() => (quickAddOpen = false)}
  onSubmit={handleQuickAdd}
  onOpen={(kept) => (createAttempt = store.openCreateAttempt(kept ? createAttempt : null))}
/>

<HandOffPicker
  open={handOffOpen}
  choreName={handOffChore?.name ?? ''}
  members={assignableMembers(store.board?.members ?? [], store.board?.assignableUserIds ?? [])}
  mode={pickerMode}
  excludeUserId={pickerMode === 'assign' ? null : (handOffChore?.assigneeUserId ?? null)}
  onClose={() => {
    handOffOpen = false;
    handOffChore = null;
  }}
  onSelect={handleHandOffSelect}
/>

<CompleteDialog
  open={completeOpen}
  chore={completeChore}
  members={store.board?.members ?? []}
  currentUserId={store.currentUserId}
  onClose={() => {
    completeOpen = false;
    completeChore = null;
  }}
  onSubmit={handleCompleteSubmit}
/>

<EditChoreSheet
  open={editOpen}
  chore={editChore}
  members={store.board?.members ?? []}
  assignableUserIds={store.board?.assignableUserIds ?? []}
  rooms={store.board?.rooms ?? []}
  onClose={() => {
    editOpen = false;
    editChore = null;
  }}
/>

<DigestSettings
  open={digestSettingsOpen}
  onClose={() => (digestSettingsOpen = false)}
/>

<!-- Single shared tap-to-enlarge overlay; opened via showPhoto() from any surface. -->
<PhotoLightbox />

<style>
  .ch-container {
    padding: 6px 24px 32px;
  }
  .ch-bar {
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    align-items: start;
    gap: 22px;
  }
  .ch-tool {
    display: grid;
    place-items: center;
    width: 44px;
    height: 44px;
    padding: 0;
    border: 0;
    border-radius: 8px;
    background: none;
    color: inherit;
    cursor: pointer;
  }
  .ch-tool:hover {
    background: var(--recess);
  }
  .ch-history {
    display: flex;
    flex-direction: column;
    gap: 16px;
  }

  @media (max-width: 959.98px) {
    .ch-container {
      padding: 0 16px 80px;
    }
    .ch-bar {
      display: block;
    }
    .problem {
      margin-inline: -16px;
    }
    .ch-add {
      width: 100%;
      min-height: 50px;
    }
  }
</style>
