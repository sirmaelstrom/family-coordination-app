import { tick, untrack } from 'svelte';
import { beforeNavigate, goto } from '$app/navigation';
import { page } from '$app/state';

type Phase = 'closed' | 'opening' | 'open' | 'leaving';

/** What to do when the sheet is `open` or not, and the current history step is `marked` as its own or not. */
export function nextPhase(phase: Phase, open: boolean, marked: boolean): [Phase, ('add' | 'remove' | 'close')?] {
  if (phase === 'opening' && !marked) return ['opening']; // the step is still being added
  if (phase === 'leaving' && marked) return ['leaving']; // the step is still being removed
  if (phase === 'open' && open && !marked) return ['closed', 'close']; // Back
  if (open) return marked ? ['open'] : ['opening', 'add'];
  return marked ? ['leaving', 'remove'] : ['closed'];
}

/** Steps are added and removed one at a time: the browser goes back a moment after it is asked to. */
let turn: Promise<void> = Promise.resolve();
const LANDED_MS = 16;
const GIVE_UP = 40;
/** A link followed from a sheet sets off up to this long after the sheet closes; it then takes the sheet's step. */
const LINK_MS = 120;

function inTurn(step: () => unknown, landed: () => boolean): void {
  turn = turn.then(async () => {
    await step();
    for (let i = 0; !landed() && i < GIVE_UP; i++) await new Promise((r) => setTimeout(r, LANDED_MS));
  });
}

/**
 * Makes Back (the button, or an iPhone's edge swipe) close what is open instead of leaving the page. Call it once
 * while the component is set up. Opening adds a history step at the same address, marked in `page.state.open`.
 * Back removes the step, which calls `close`. Closing any other way removes the step, so the next Back is not
 * spent on it. If `close` refuses (a send is running), the step is put back.
 *
 * Sheets can stack: `page.state.open` lists them from the bottom up ("manage-rooms/edit-room"), and only the top one
 * takes a Back or removes its step. One can also hand over to the next: the step of the one that closed goes first,
 * then the new one's is added.
 *
 * A step whose sheet is gone, reached by Forward or a reload, is stepped over. A link followed from an open sheet
 * replaces the step, so no page is ever stranded behind one.
 */
export function backCloses(name: string, isOpen: () => boolean, close: () => void): void {
  let phase: Phase = 'closed';
  /** Who takes the step away: the browser going back, or a link taking its place. */
  let taking: 'back' | 'link' | null = null;
  const stack = () => page.state.open?.split('/') ?? [];
  const marked = () => stack().includes(name);
  const onTop = () => stack().at(-1) === name;

  function update(): void {
    const [next, act] = nextPhase(phase, isOpen(), marked());
    if (act === 'remove' && !onTop()) return; // runs again when the step above has gone
    phase = next;
    if (act === 'remove') {
      taking = null;
      inTurn(
        async () => {
          await new Promise((r) => setTimeout(r, LINK_MS));
          if (taking) return;
          if (onTop()) {
            taking = 'back';
            history.back();
          } else if (marked()) phase = 'open'; // something opened over it first: wait for that one to go
        },
        () => !marked() || phase === 'open' || taking === 'link',
      );
    }
    if (act === 'add') {
      void tick().then(() =>
        inTurn(
          async () => {
            const state = { open: [...stack(), name].join('/') };
            if (isOpen()) await goto(location.href, { shallow: true, persistState: true, state }).catch(() => {});
            // Not added (another navigation won): the sheet still works, and the next opening tries again.
            if (!marked()) phase = 'closed';
          },
          () => marked() || phase === 'closed',
        ),
      );
    }
    if (act === 'close') {
      close();
      if (isOpen()) update();
    }
  }

  $effect(() => {
    isOpen();
    marked();
    untrack(update);
  });

  beforeNavigate((nav) => {
    if (!(phase === 'open' || (phase === 'leaving' && !taking)) || !onTop()) return;
    if (nav.shallow || nav.willUnload || nav.type === 'popstate' || !nav.to) return;
    phase = 'leaving';
    taking = 'link';
    nav.cancel();
    void goto(nav.to.url, { replace: true });
  });
}
