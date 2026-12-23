/**
 * While the on-screen keyboard is up, tell the page how much of the screen is left: `--screen` on <html>, and
 * `data-typing` so the dock steps aside. Phones don't shrink `dvh` for the keyboard, so a bar at the bottom of a
 * full-height page would otherwise sit behind it.
 */
export function trackKeyboard(): () => void {
  const view = window.visualViewport;
  if (!view) return () => {};
  const root = document.documentElement;
  const update = (): void => {
    const typing = view.scale === 1 && window.innerHeight - view.height > 120;
    root.toggleAttribute('data-typing', typing);
    if (typing) root.style.setProperty('--screen', `${view.height}px`);
    else root.style.removeProperty('--screen');
  };
  view.addEventListener('resize', update);
  update();
  return () => view.removeEventListener('resize', update);
}
