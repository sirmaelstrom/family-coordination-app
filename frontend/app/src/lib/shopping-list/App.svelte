<script lang="ts">
  import { tick as drawn, untrack } from 'svelte';
  import { dndzone, type DndEvent } from 'svelte-dnd-action';
  import { MediaQuery, SvelteSet } from 'svelte/reactivity';
  import { resolve } from '$app/paths';
  import { goto } from '$app/navigation';
  import { page } from '$app/state';
  import type { ShellContext } from '#lib/session.svelte.ts';
  import { startLiveness } from '#lib/liveness.ts';
  import { addDays, mondayOf, todayStr } from '#lib/meal-plan/lib/dates.ts';
  import { getCategories, parseIngredient } from '#lib/recipes/lib/api.ts';
  import ConfirmDialog from '#lib/shared/ConfirmDialog.svelte';
  import PromptDialog from '#lib/shared/PromptDialog.svelte';
  import { dropReplayedClick } from '#lib/shared/dnd.ts';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import { pulse } from '#lib/shell/pulse.svelte.ts';
  import { centreOn, Deck, edgeTapped, glide } from '#lib/tonight/motion.ts';
  import { aisleFor, byAisle, nextAisle, splitItems, walkOrder, type Aisle } from './lib/aisles';
  import type { ClearCheckedSnapshot } from './lib/api';
  import { clearCheckedPrompt } from './lib/clearChecked.ts';
  import DatesSheet from './lib/components/DatesSheet.svelte';
  import Item from './lib/components/Item.svelte';
  import WaitingStatus from './lib/components/WaitingStatus.svelte';
  import ItemSheet, { type ItemFormValue } from './lib/components/ItemSheet.svelte';
  import ListSheet, { type ListAction } from './lib/components/ListSheet.svelte';
  import { QuickAdd } from './lib/quickAdd.ts';
  import { ShoppingListState } from './lib/shoppingListState.svelte';
  import type { ShoppingListItemDto } from './lib/types';

  // The shopping list, walked. On a phone one aisle fills the screen, in the order the shop is walked, and the last
  // tick in it hands over to the next. The other aisles are a strip under it. On a desktop every aisle is on screen
  // at once. The aisle someone is in sits on ink.

  interface Props {
    ctx: ShellContext;
  }

  let { ctx }: Props = $props();

  function syncUrl(listId: number): void {
    try {
      // A shallow history.replaceState, NOT goto(): goto would remount the route and lose the page's state.
      const path = resolve('/shopping-list/[listId]', { listId: String(listId) });
      if (location.pathname !== path) history.replaceState(history.state, '', path);
    } catch {
      // The address is a convenience here; the list is already right.
    }
  }

  // Loads and writes, and the order they may land in, are ShoppingListState's.
  let address = $state<number | null>(null);
  // svelte-ignore state_referenced_locally
  const sl = new ShoppingListState(ctx.listId, (id) => (address = id));
  $effect(() => {
    // Not while a sheet is open: its history step goes when it closes, and the new address would go with it.
    if (address !== null && !page.state.open) syncUrl(address);
  });
  const list = $derived(sl.list);

  // ── Aisles ────────────────────────────────────────────────────────────────
  let household = $state.raw<string[]>([]);
  const order = $derived(walkOrder(household));
  /** Ticked since arriving in this aisle: they keep their place, so a second tap undoes the first. */
  const held = new SvelteSet<number>();
  const aisles = $derived(byAisle(list?.items ?? [], order, held));
  const left = $derived((list?.items ?? []).filter((i) => !i.isChecked).length);
  const got = $derived((list?.items ?? []).filter((i) => i.isChecked));

  const deck = new Deck((i) => walkTo(aisles[i]?.name ?? null));
  /** The aisle someone is in; null is the end of the walk, where the cart is. */
  let here = $state<string | null | undefined>(undefined);
  const at = $derived.by(() => {
    const i = aisles.findIndex((a) => a.name === here);
    return here === null || i === -1 ? aisles.length : i;
  });

  // Arriving at a list, start at the first aisle with something left.
  let walked: number | null = null;
  $effect.pre(() => {
    if (!list || walked === list.id) return;
    walked = list.id;
    untrack(() => {
      held.clear();
      here = aisles.find((a) => a.left > 0)?.name ?? null;
      deck.reset();
    });
  });

  let map = $state<HTMLElement | null>(null);
  let handover: ReturnType<typeof setTimeout> | undefined;

  $effect(() => {
    if (here === undefined || !map) return;
    deck.show(at);
    centreOn(map, at, glide());
  });

  function walkTo(name: string | null): void {
    clearTimeout(handover);
    if (name === here) return;
    here = name;
    // On a phone the aisle just left is off screen: what was ticked in it can sink now. On a desktop it is still in
    // view, and rows must not move under the pointer.
    if (deck.moves) setTimeout(() => held.clear(), 400);
  }

  /** One aisle at a time: the ones at the edges only lead there. */
  const phone = new MediaQuery('max-width: 639.98px');

  function tapEdge(e: MouseEvent): void {
    const to = at + edgeTapped(e);
    if (to !== at && to >= 0 && to <= aisles.length) walkTo(aisles[to]?.name ?? null);
  }

  const HANDOVER_MS = 650;
  /** An aisle with more than this may run on into the next column on a desktop. */
  const LONG = 26;

  /** The last touch was a tick, so the walk may go on when the aisle is done. */
  let movingOn = false;
  function stay(): void {
    movingOn = false;
    clearTimeout(handover);
  }

  async function tick(item: ShoppingListItemDto): Promise<void> {
    const target = !item.isChecked;
    clearTimeout(handover);
    if (target) held.add(item.id);
    const from = (here = item.category || 'Other');
    const listId = list?.id ?? null;
    const { id, name } = item;
    movingOn = target;
    const tapped = performance.now();
    if ((await sl.setChecked(item, target)) !== 'ok') return;
    // Only once all of it is saved: a row that says "Not saved yet" stays in sight.
    const aisle = aisles.find((a) => a.name === from);
    if (!movingOn || here !== from || aisle?.left !== 0 || aisle.items.some((i) => sl.pendingIds.has(i.id))) return;
    handover = setTimeout(
      () => {
        walkTo(nextAisle(aisles, from));
        // The row goes out of sight with its aisle, and with it the second tap that would undo it.
        if (deck.moves) showToast({ message: `Checked ${name}.`, kind: 'success', actionLabel: 'Undo', durationMs: 4000, onAction: () => void sl.undoCheck({ listId, id, name }) });
      },
      Math.max(0, HANDOVER_MS - (performance.now() - tapped)),
    );
  }

  // ── Carrying an item ──────────────────────────────────────────────────────
  // Press and hold a row to carry it elsewhere in its aisle, or into another one.
  /** While one is held, each aisle shows exactly what the drag library put there, or the drop would be lost. */
  let carried = $state.raw<Record<string, ShoppingListItemDto[]> | null>(null);
  /** The aisles that start a column on a desktop: held there, so no aisle jumps across the page under the pointer. */
  let columnStarts = $state.raw<ReadonlySet<string>>(new Set());
  let walk = $state<HTMLElement | null>(null);

  function carry(aisle: string, items: ShoppingListItemDto[]): void {
    if (!carried) {
      const sections = [...(walk?.children ?? [])] as HTMLElement[];
      columnStarts = new Set(aisles.filter((_, i) => i > 0 && sections[i].offsetLeft > sections[i - 1].offsetLeft).map((a) => a.name));
    }
    carried = { ...(carried ?? Object.fromEntries(aisles.map((a) => [a.name, a.items]))), [aisle]: items };
  }

  async function drop(aisle: string, items: ShoppingListItemDto[]): Promise<void> {
    const all = { ...(carried ?? Object.fromEntries(aisles.map((a) => [a.name, a.items]))), [aisle]: items };
    items.forEach((item, i) => {
      item.category = aisle;
      item.sortOrder = i;
    });
    if (list) list.items = Object.values(all).flat();
    carried = null;
    columnStarts = new Set();
    await sl.reorder(aisle, items);
  }

  /** One place up or down its aisle, from the keyboard. Another aisle is chosen in its edit sheet. */
  async function shift(aisle: Aisle, item: ShoppingListItemDto, by: -1 | 1): Promise<void> {
    const from = aisle.items.indexOf(item);
    const other = aisle.items[from + by];
    // Past the end, over the line between what is left and what is in the cart, or before the last one is saved: stay.
    if (!other || other.isChecked !== item.isChecked || aisle.items.some((i) => sl.pendingIds.has(i.id))) return;
    const focused = document.activeElement;
    void drop(aisle.name, aisle.items.with(from, other).with(from + by, item));
    await drawn();
    if (focused instanceof HTMLElement) focused.focus();
  }

  // ── Adding ────────────────────────────────────────────────────────────────
  let text = $state('');
  let latest = $state<{ listId: number; words: string; ids: number[] } | null>(null);
  /** Item ids repeat from list to list, so what was added is only spoken of, and undone, on the list it went to. */
  const said = $derived(latest?.listId === list?.id && list?.id === sl.currentListId ? latest : null);
  let hush: ReturnType<typeof setTimeout> | undefined;
  let adding: Promise<void> = Promise.resolve();

  /** What this batch put on the list, for the line that says so. */
  let fresh: ShoppingListItemDto[] = [];

  const box = new QuickAdd({
    read: async (words) => {
      const parsed = await parseIngredient(words).catch(() => null);
      const name = parsed?.name || words;
      return {
        // "milk (lactose free)": what is said about it is part of what to buy.
        name: parsed?.notes ? `${name} (${parsed.notes})` : name,
        quantity: parsed?.quantity ?? null,
        unit: parsed?.unit ?? null,
        category: aisleFor(name, parsed?.suggestedCategory ?? 'Other', order, list?.items ?? []),
      };
    },
    send: async (value, attempt) => {
      const before = new Set(list?.items.map((i) => i.id));
      const outcome = await sl.addItem(value, attempt);
      if (outcome === 'ok') fresh.push(...(list?.items ?? []).filter((i) => !before.has(i.id)));
      return outcome;
    },
    shown: () => (list?.id === sl.currentListId ? sl.currentListId : null),
    unsettled: () => sl.unsettledAdd,
  });

  function onAdd(e: SubmitEvent): void {
    e.preventDefault();
    const items = splitItems(text);
    const listId = sl.currentListId;
    if (!items.length || listId === null) return;
    text = '';
    // One batch after another: someone types faster than the server answers.
    adding = adding.then(() => addAll(listId, items));
  }

  async function addAll(listId: number, items: string[]): Promise<void> {
    fresh = [];
    const back = await box.add(listId, items);
    if (back.length) text = [...back, text.trim()].filter(Boolean).join(', ');
    if (!fresh.length) return;
    here ??= fresh[0].category;
    latest = { listId, words: `Added ${fresh.map((i) => `${i.name} to ${i.category}`).join(', ')}`, ids: fresh.map((i) => i.id) };
    clearTimeout(hush);
    hush = setTimeout(() => (latest = null), 6000);
  }

  async function undoAdd(): Promise<void> {
    const added = said;
    latest = null;
    for (const id of added?.ids ?? []) {
      if (list?.id !== added?.listId || list?.id !== sl.currentListId) return;
      const item = list?.items.find((i) => i.id === id);
      if (item) await sl.deleteItem(item);
    }
  }

  // ── One item ──────────────────────────────────────────────────────────────
  let openId = $state<number | null>(null);
  let editing = $state.raw<ShoppingListItemDto | null>(null);
  let saving = $state(false);

  async function saveItem(value: ItemFormValue): Promise<void> {
    if (!editing) return;
    saving = true;
    try {
      const outcome = await sl.editItem(editing, value);
      // On a 409 (someone else changed it since this opened) close too: the list refreshes to their version.
      if (outcome === 'ok' || outcome === 'conflict') {
        editing = null;
        openId = null;
      } else if (outcome === 'skipped') {
        showToast({ message: 'That item is still saving — try again in a moment.', kind: 'info' });
      }
    } finally {
      saving = false;
    }
  }

  // ── The list ──────────────────────────────────────────────────────────────
  let listsOpen = $state(false);
  let confirmDeleteOpen = $state(false);
  let pendingDelete = $state<ShoppingListItemDto | null>(null);
  let confirmClearOpen = $state(false);
  let clearSnapshot = $state<ClearCheckedSnapshot | null>(null);
  let confirmArchiveOpen = $state(false);
  let confirmRegenerateOpen = $state(false);
  let renameOpen = $state(false);
  let renameSubmitting = $state(false);
  let newListOpen = $state(false);
  let newListSubmitting = $state(false);
  let making = $state(false);

  /** From this week's plan, starting today: nobody shops for a dinner that has been eaten. */
  function restOfWeek(): { startDate: string; endDate: string } {
    const today = todayStr();
    return { startDate: today, endDate: addDays(mondayOf(today), 6) };
  }

  async function makeList(range = restOfWeek()): Promise<boolean> {
    if (making) return false;
    making = true;
    try {
      return await sl.generate(range);
    } finally {
      making = false;
    }
  }

  let datesOpen = $state(false);

  function act(action: ListAction): void {
    switch (action) {
      case 'new': newListOpen = true; break;
      case 'rename': renameOpen = true; break;
      case 'generate': datesOpen = true; break;
      case 'regenerate': confirmRegenerateOpen = true; break;
      case 'clear-checked': openClearChecked(); break;
      case 'favorite': void sl.toggleFavorite(); break;
      case 'archive': confirmArchiveOpen = true; break;
      case 'past-lists': void goto(resolve('/shopping-list/past')); break;
    }
  }

  function askDelete(item: ShoppingListItemDto): void {
    editing = null;
    pendingDelete = item;
    confirmDeleteOpen = true;
  }

  async function handleConfirmDelete(): Promise<void> {
    const item = pendingDelete;
    confirmDeleteOpen = false;
    pendingDelete = null;
    if (item) await sl.deleteItem(item);
  }

  async function handleConfirmRegenerate(): Promise<void> {
    confirmRegenerateOpen = false;
    await sl.regenerate();
  }

  async function handleRename(newName: string): Promise<void> {
    renameSubmitting = true;
    try {
      if (await sl.rename(newName)) renameOpen = false;
    } finally {
      renameSubmitting = false;
    }
  }

  async function handleCreateList(name: string): Promise<void> {
    newListSubmitting = true;
    try {
      if (await sl.createList(name)) newListOpen = false;
    } finally {
      newListSubmitting = false;
    }
  }

  /** Snapshot the checked rows the dialog is about: rows checked or changed after it opens are kept. */
  function openClearChecked(): void {
    if (!list || list.id !== sl.currentListId) return;
    clearSnapshot = { listId: list.id, items: got.map((i) => ({ itemId: i.id, version: i.version })) };
    confirmClearOpen = true;
  }

  async function handleConfirmClearChecked(): Promise<void> {
    confirmClearOpen = false;
    const snapshot = clearSnapshot;
    clearSnapshot = null;
    if (!snapshot) return;
    await sl.clearChecked(snapshot);
    here = aisles.find((a) => a.left > 0)?.name ?? null;
  }

  async function handleConfirmArchive(): Promise<void> {
    confirmArchiveOpen = false;
    await sl.archive();
  }

  // The bar's number is the list the Shopping link opens; this page knows it first.
  $effect(() => {
    if (list && list.id === sl.lists[0]?.id) pulse.sawList(left);
  });

  $effect(() => {
    // Untracked: the load reads and writes the state's runes, and this one-time setup must not subscribe to them.
    untrack(() => {
      void sl.load();
      getCategories().then(
        (all) => (household = all.map((c) => c.name)),
        () => {}, // the usual shop layout stands in
      );
    });
    // A poll during a pending write is deferred to its settle; a stale one is dropped.
    const liveness = startLiveness(() => void sl.load());
    return () => {
      liveness.stop();
      clearTimeout(handover);
      clearTimeout(hush);
    };
  });
</script>

<svelte:head><title>{list?.name ?? 'Shopping'}</title></svelte:head>

<div class="shop">
  <header>
    <h1>
      <button type="button" aria-haspopup="dialog" onclick={() => (listsOpen = true)}>
        <span>{list?.name ?? 'Shopping List'}</span>
        <svg viewBox="0 0 20 20" aria-hidden="true"><path d="m5 7.500 5 5 5-5" /></svg>
        <span class="sr-only">, List options</span>
      </button>
    </h1>
    {#if list && list.items.length}
      <div class="tally">
        <p class="left" aria-live="polite">{left || phone.current ? `${left} left` : 'Everything is in the cart'}</p>
        {#if got.length && !phone.current}
          {#if left}<span>{got.length} in cart</span>{/if}
          <button type="button" class={left ? 'b-plain' : 'b-now'} onclick={openClearChecked}>Clear checked</button>
        {/if}
      </div>
    {/if}
  </header>

  <WaitingStatus />

  {#if sl.error}
    <div class="problem" role="alert">
      <span>{sl.error}</span>
      <button type="button" class="b-text" onclick={() => sl.load()}>Retry</button>
    </div>
  {/if}

  {#if list && list.items.length}
    <!-- The map under this does the same from a keyboard. -->
    <!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
    <div class="aisles" bind:this={walk} {@attach deck.attach} onpointerdown={stay} onclick={tapEdge}>
      {#each aisles as aisle, i (aisle.name)}
        <section class:here={i === at} class:done={aisle.left === 0} class:long={aisle.items.length > LONG} class:column={columnStarts.has(aisle.name)} inert={phone.current && i !== at} aria-label={aisle.name}>
          <h2><span>{aisle.name}</span> <span class="n">{aisle.left ? `${aisle.left} left` : 'In cart'}</span></h2>
          <ul
            use:dndzone={{
              items: carried?.[aisle.name] ?? aisle.items,
              type: 'shopping-items',
              flipDurationMs: 0,
              dropTargetStyle: {},
              dropTargetClasses: ['here-too'],
              delayTouchStart: 250,
              zoneTabIndex: -1,
              zoneItemTabIndex: -1,
            }}
            onclickcapture={dropReplayedClick}
            onconsider={(e: CustomEvent<DndEvent<ShoppingListItemDto>>) => carry(aisle.name, e.detail.items)}
            onfinalize={(e: CustomEvent<DndEvent<ShoppingListItemDto>>) => drop(aisle.name, e.detail.items)}
          >
            {#each carried?.[aisle.name] ?? aisle.items as item (item.id)}
              <Item
                {item}
                pending={sl.pendingIds.has(item.id)}
                open={openId === item.id}
                onTick={() => tick(item)}
                onShift={(by) => shift(aisle, item, by)}
                onOpen={() => (openId = openId === item.id ? null : item.id)}
                onQuantity={(delta) => sl.setQuantity(item, delta)}
                onEdit={() => (editing = item)}
                onDelete={() => askDelete(item)}
              />
            {/each}
          </ul>
        </section>
      {/each}
      {#if phone.current}
        <section class="end" class:here={at === aisles.length} inert={at !== aisles.length} aria-label="In cart">
          {#if left === 0}
            <h2><span>Everything is in the cart</span></h2>
            <p>Clear checked items to start fresh.</p>
          {:else}
            <h2><span>In cart</span> <span class="n">{got.length}</span></h2>
            {#if got.length}<p>{got.map((i) => i.name).join(', ')}</p>{/if}
          {/if}
          {#if got.length}
            <button type="button" class={left === 0 ? 'b-now' : 'b-plain'} onclick={openClearChecked}>Clear checked</button>
          {/if}
        </section>
      {/if}
    </div>

    <nav class="map slides" aria-label="Aisles" bind:this={map}>
      {#each aisles as aisle, i (aisle.name)}
        <button
          type="button"
          class:here={i === at}
          class:done={aisle.left === 0}
          aria-current={i === at ? 'location' : undefined}
          aria-label="{aisle.name}, {aisle.left ? `${aisle.left} left` : 'in cart'}"
          onclick={() => walkTo(aisle.name)}
        >
          {aisle.name}
          {#if aisle.left}<b>{aisle.left}</b>{:else}
            <svg viewBox="0 0 20 20" aria-hidden="true"><path d="m4 10.500 4 4 8-9" /></svg>
          {/if}
        </button>
      {/each}
      <button type="button" class:here={at === aisles.length} onclick={() => walkTo(null)}>
        In cart {#if got.length}<b>{got.length}</b>{/if}
      </button>
    </nav>
  {:else if list}
    <div class="empty">
      <h2>Your list is empty</h2>
      <p>{!phone.current ? 'Type an item above or add ingredients from this week’s meal plan.' : 'Type an item below or add ingredients from this week’s meals.'}</p>
      <button type="button" class="b-plain" disabled={making} onclick={() => makeList()}>Make shopping list</button>
    </div>
  {:else if sl.loading}
    <p class="waiting">Loading…</p>
  {:else if !sl.error}
    <div class="empty">
      <h2>No active shopping lists.</h2>
      <div>
        <button type="button" class="b-plain" disabled={making} onclick={() => makeList()}>Make shopping list</button>
        <button type="button" class="b-plain" onclick={() => (newListOpen = true)}>Create a list</button>
      </div>
    </div>
  {/if}

  {#if list}
    <div class="add">
      {#if said}
        <div class="said" role="status">
          <span>{said.words}</span>
          <button type="button" class="b-text" onclick={undoAdd}>Undo</button>
        </div>
      {/if}
      <form onsubmit={onAdd}>
        <input
          type="text"
          bind:value={text}
          oninput={() => box.edited(text)}
          placeholder="Add an item, like 2 lb apples"
          aria-label="Add an item, like 2 lb apples"
          autocomplete="off"
          enterkeyhint="done"
        />
        <button type="submit" aria-label="Add" disabled={!text.trim()}>
          <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12M10 4v12" /></svg>
        </button>
      </form>
    </div>
  {/if}
</div>

<ListSheet
  open={listsOpen}
  lists={sl.lists}
  {list}
  onClose={() => (listsOpen = false)}
  onSelect={(id) => sl.selectList(id)}
  onAction={act}
/>

<DatesSheet
  open={datesOpen}
  submitting={making}
  onClose={() => (datesOpen = false)}
  onSubmit={async (range) => {
    if (await makeList(range)) datesOpen = false;
  }}
/>

<ItemSheet
  item={editing}
  aisles={order}
  submitting={saving}
  onClose={() => (editing = null)}
  onSubmit={saveItem}
  onDelete={askDelete}
/>

<ConfirmDialog
  open={confirmDeleteOpen}
  title="Delete Item"
  message={pendingDelete ? `Delete ${pendingDelete.name} from the shopping list?` : ''}
  confirmLabel="Delete"
  danger
  onCancel={() => { confirmDeleteOpen = false; pendingDelete = null; }}
  onConfirm={handleConfirmDelete}
/>

<ConfirmDialog
  open={confirmClearOpen}
  title="Clear Checked Items"
  message={clearCheckedPrompt(clearSnapshot?.items.length ?? 0)}
  confirmLabel="Clear"
  onCancel={() => { confirmClearOpen = false; clearSnapshot = null; }}
  onConfirm={handleConfirmClearChecked}
/>

<ConfirmDialog
  open={confirmArchiveOpen}
  title="Archive List"
  message={list ? `Archive ${list.name}?` : ''}
  confirmLabel="Archive"
  onCancel={() => (confirmArchiveOpen = false)}
  onConfirm={handleConfirmArchive}
/>

<ConfirmDialog
  open={confirmRegenerateOpen}
  title="Regenerate List"
  message="Rebuild this list from the whole week of its meal plan? Items you added yourself stay as they are. Rebuilt items use names, categories and units from the meal plan. Items from the same recipe ingredients keep their check marks and any quantity changes made in the same unit."
  confirmLabel="Regenerate"
  onCancel={() => (confirmRegenerateOpen = false)}
  onConfirm={handleConfirmRegenerate}
/>

<PromptDialog
  open={renameOpen}
  title="Rename List"
  label="Name"
  initial={list?.name ?? ''}
  confirmLabel="Save"
  submitting={renameSubmitting}
  onClose={() => (renameOpen = false)}
  onSubmit={handleRename}
/>

<PromptDialog
  open={newListOpen}
  title="Create New List"
  label="Name"
  initial="Shopping List"
  confirmLabel="Create"
  submitting={newListSubmitting}
  onClose={() => (newListOpen = false)}
  onSubmit={handleCreateList}
/>

<style>
  .shop {
    display: flex;
    flex-direction: column;
    height: calc(var(--screen, 100dvh) - var(--dock-now, 0px));
    min-height: 320px;
  }
  header {
    flex: none;
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    min-height: 52px;
    padding: 0 16px 0 8px;
  }
  h1 {
    margin: 0;
    min-width: 0;
  }
  h1 button {
    display: flex;
    align-items: center;
    gap: 6px;
    max-width: 100%;
    min-height: 48px;
    padding: 0 8px;
    border: 0;
    border-radius: 8px;
    background: none;
    color: inherit;
    font: 650 1.1875rem/1.15 var(--dish);
    letter-spacing: -0.01em;
    text-align: left;
    cursor: pointer;
  }
  h1 svg {
    flex: none;
    width: 18px;
    height: 18px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.2;
    stroke-linecap: round;
    stroke-linejoin: round;
  }
  .tally {
    flex: none;
  }
  .left {
    margin: 0;
    font: 650 1.0625rem/1 var(--ui);
  }

  /* The walk */
  .aisles {
    position: relative;
    flex: 1;
    min-height: 0;
    display: flex;
    gap: 6px;
    padding: 0 24px;
    overflow-x: auto;
    overflow-y: hidden;
    overscroll-behavior-x: contain;
    scroll-snap-type: x mandatory;
    scrollbar-width: none;
  }
  section {
    flex: none;
    display: flex;
    flex-direction: column;
    width: 100%;
    min-height: 0;
    scroll-snap-align: center;
    scroll-snap-stop: always;
  }
  h2 {
    flex: none;
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 12px;
    margin: 0;
    /* Wider than the glimpse of the next aisle, so no cut-off letters show at the edge. */
    padding: 13px 20px 12px;
    background: var(--recess);
    font: 650 1.625rem/1.1 var(--dish);
    letter-spacing: -0.015em;
    transition:
      background-color var(--glide),
      color var(--glide);
  }
  .n {
    flex: none;
    font: 600 1.0625rem/1 var(--ui);
    letter-spacing: 0;
  }
  .here h2 {
    background: var(--now);
    color: var(--on-now);
  }
  ul {
    list-style: none;
    flex: 1;
    min-height: 0;
    margin: 0;
    padding: 0;
    overflow-y: auto;
    overscroll-behavior-y: contain;
    background: color-mix(in srgb, var(--paper) 45%, var(--ground));
  }
  .end {
    background: color-mix(in srgb, var(--paper) 45%, var(--ground));
    overflow-y: auto;
  }
  .end p {
    margin: 14px 20px;
    line-height: 1.5;
  }
  .end button {
    margin: 4px 20px;
    align-self: flex-start;
  }

  /* The map */
  .map {
    position: relative;
    flex: none;
    display: flex;
    gap: 3px;
    padding: 6px 16px 0;
  }
  .map button {
    flex: none;
    display: flex;
    align-items: center;
    gap: 7px;
    min-height: 46px;
    padding: 0 12px;
    border: 0;
    background: var(--recess);
    color: var(--text);
    font: 500 1rem/1 var(--ui);
    white-space: nowrap;
    cursor: pointer;
    touch-action: manipulation;
  }
  .map b {
    font-weight: 700;
  }
  .map .done {
    color: var(--text-soft);
  }
  .map .here {
    background: var(--now);
    color: var(--on-now);
    font-weight: 650;
  }
  .map button:focus-visible {
    outline-offset: -3px;
  }
  .map svg {
    width: 16px;
    height: 16px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.6;
    stroke-linecap: round;
    stroke-linejoin: round;
  }

  /* Adding */
  .add {
    position: relative;
    flex: none;
    padding: 8px 16px 10px;
  }
  form {
    display: flex;
    background: var(--paper);
    border: 1.5px solid var(--color-line-strong);
    border-radius: 8px;
  }
  form:focus-within {
    border-color: var(--focus);
    box-shadow: 0 0 0 1.5px var(--focus);
  }
  input {
    flex: 1;
    min-width: 0;
    height: 50px;
    padding: 0 0 0 14px;
    border: 0;
    outline: none;
    background: none;
    color: var(--text);
    font: 500 1.0625rem/1 var(--ui);
  }
  input::placeholder {
    color: var(--text-soft);
  }
  form button {
    display: grid;
    place-items: center;
    width: 52px;
    border: 0;
    background: none;
    color: inherit;
    cursor: pointer;
  }
  form button:disabled {
    color: var(--text-soft);
  }
  form svg {
    width: 22px;
    height: 22px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2.4;
    stroke-linecap: round;
  }
  .said {
    position: absolute;
    inset: auto 16px calc(100% - 2px);
    z-index: 2;
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    min-height: 48px;
    padding: 4px 4px 4px 16px;
    border-radius: 8px;
    background: var(--now-raised);
    color: var(--on-now);
    box-shadow: var(--shade);
    font: 500 1rem/1.3 var(--ui);
  }
  .said .b-text {
    text-decoration: underline;
    text-underline-offset: 3px;
  }

  .empty {
    flex: 1;
    display: flex;
    flex-direction: column;
    align-items: flex-start;
    justify-content: center;
    gap: 10px;
    padding: 20px;
  }
  .empty h2 {
    padding: 0;
    background: none;
    box-shadow: none;
    font-size: 2rem;
  }
  .empty p {
    max-width: 34ch;
    margin: 0 0 10px;
    line-height: 1.5;
    color: var(--text-soft);
  }
  .waiting {
    flex: 1;
    padding: 20px;
  }
  .problem {
    flex: none;
  }

  @media (min-width: 640px) {
    /* Whole aisles, set in columns like a page. The heading and the box to add with stay as the page scrolls. */
    .shop {
      --box: 46vw;
      display: grid;
      grid-template-columns: minmax(0, 1fr) var(--box);
      grid-template-rows: auto auto 1fr;
      height: auto;
      min-height: calc(var(--screen, 100dvh) - var(--dock-now, 0px));
      padding: 0 24px;
    }
    .shop > * {
      grid-column: 1 / -1;
      grid-row: 3;
    }
    .shop > header {
      position: sticky;
      top: 0;
      z-index: 1;
      grid-row: 1;
      flex-wrap: wrap;
      align-items: baseline;
      align-content: center;
      justify-content: flex-start;
      gap: 0 16px;
      min-height: 60px;
      margin: 0 -24px;
      padding: 0 calc(var(--box) + 48px) 0 24px;
      background: var(--ground);
    }
    .shop > .add {
      position: sticky;
      top: 4px;
      z-index: 2;
      grid-row: 1;
      grid-column: 2;
      align-self: start;
      margin-top: 4px;
      padding: 0;
    }
    .shop > .problem {
      grid-row: 2;
      margin-bottom: 8px;
    }
    .tally {
      display: flex;
      align-items: baseline;
      gap: 14px;
    }
    .tally button {
      min-height: 40px;
      white-space: nowrap;
    }
    .said {
      inset: calc(100% + 4px) 0 auto;
    }
    h1 button {
      max-width: calc(100% + 8px);
      margin-left: -8px;
      font-size: 1.375rem;
    }
    .aisles {
      display: block;
      columns: 4 300px;
      column-gap: 18px;
      padding: 2px 0 20px;
      overflow: visible;
    }
    section {
      display: block;
      margin-bottom: 14px;
      break-inside: avoid;
    }
    section.column {
      break-before: column;
    }
    section.long {
      break-inside: auto;
    }
    section h2,
    .here h2 {
      padding: 7px 8px 6px;
      color: inherit;
      font-size: 1.1875rem;
      background: none;
      box-shadow: inset 0 -2px 0 var(--color-line-strong);
      break-after: avoid;
    }
    .n {
      font-size: 0.875rem;
      font-weight: 500;
    }
    .empty {
      justify-content: flex-start;
      padding: 72px 0 20px;
    }
    ul {
      overflow: visible;
      background: none;
    }
    .map {
      display: none;
    }
  }
  @media (min-width: 1100px) {
    h1 button {
      font-size: 1.875rem;
      letter-spacing: -0.02em;
    }
  }
  @media (min-width: 960px) {
    .shop {
      --box: min(430px, 37vw);
      min-height: calc(100dvh - var(--shell-appbar-height));
    }
  }
  @media (min-width: 960px) and (pointer: fine) {
    .aisles {
      columns: 5 230px;
    }
  }
</style>
