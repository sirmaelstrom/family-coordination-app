import { untrack } from 'svelte';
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

/**
 * Makes Back (the button, or an iPhone's edge swipe) close what is open instead of leaving the page. Call it once
 * while the component is set up. Opening adds a history step at the same address, marked in `page.state.open`.
 * Back removes the step, which calls `close`. Closing any other way removes the step, so the next Back is not
 * spent on it. If `close` refuses (a send is running), the step is put back.
 *
 * A step whose sheet is gone, reached by Forward or a reload, is stepped over. A link followed from an open sheet
 * replaces the step, so no page is ever stranded behind one.
 */
export function backCloses(name: string, isOpen: () => boolean, close: () => void): void {
  let phase: Phase = 'closed';
  const marked = () => page.state.open === name;

  function update(): void {
    const [next, act] = nextPhase(phase, isOpen(), marked());
    phase = next;
    if (act === 'remove') history.back();
    if (act === 'add') {
      const added = goto(location.href, { shallow: true, persistState: true, state: { open: name } });
      // Not added (another navigation won): the sheet still works, and the next opening tries again.
      void added.catch(() => {}).then(() => {
        if (phase === 'opening' && !marked()) phase = 'closed';
      });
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
    if (phase !== 'open' || nav.shallow || nav.willUnload || nav.type === 'popstate' || !nav.to) return;
    phase = 'leaving';
    nav.cancel();
    void goto(nav.to.url, { replace: true });
  });
}
