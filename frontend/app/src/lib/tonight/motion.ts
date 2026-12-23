import type { Attachment } from 'svelte/attachments';

/** `smooth` unless the person asked for less motion. Read at each use: the setting can change under an open page. */
export function glide(): ScrollBehavior {
  return matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth';
}

/** The slide nearest the middle of a sideways strip. */
export function centred(strip: HTMLElement): number {
  const middle = strip.scrollLeft + strip.clientWidth / 2;
  let best = 0;
  let distance = Infinity;
  for (let i = 0; i < strip.children.length; i++) {
    const slide = strip.children[i] as HTMLElement;
    const away = Math.abs(slide.offsetLeft + slide.offsetWidth / 2 - middle);
    if (away < distance) [best, distance] = [i, away];
  }
  return best;
}

/** Bring a slide to the middle of its strip. The strip must be the slides' offset parent. */
export function centreOn(strip: HTMLElement, index: number, behavior: ScrollBehavior): void {
  const slide = strip.children[index] as HTMLElement | undefined;
  if (!slide) return;
  const left = slide.offsetLeft + slide.offsetWidth / 2 - strip.clientWidth / 2;
  if (Math.abs(left - strip.scrollLeft) > 1) strip.scrollTo({ left, behavior });
}

/**
 * Which way a tap on a strip points, or 0. The slides at its edges are inert, so a tap on one lands on the strip
 * itself; a tap on the slide in the middle does not.
 */
export function edgeTapped(e: MouseEvent): -1 | 0 | 1 {
  const strip = e.currentTarget as HTMLElement;
  if (e.target !== strip) return 0;
  return e.clientX - strip.getBoundingClientRect().left < strip.clientWidth / 2 ? -1 : 1;
}

const IDLE_MS = 140;

/**
 * A sideways strip with one slide in the middle, moved by a finger or by the page. It reports where a finger left it,
 * and stays quiet about moves the page made itself: a report half way through one would send it back.
 */
export class Deck {
  #strip: HTMLElement | null = null;
  /** Where the page is sending it; null while a finger has it or it is at rest. */
  #aim: number | null = null;
  #placed = false;
  readonly #onSettle: (index: number) => void;
  readonly #onNear: (index: number) => void;

  constructor(onSettle: (index: number) => void, onNear: (index: number) => void = () => {}) {
    this.#onSettle = onSettle;
    this.#onNear = onNear;
  }

  readonly attach: Attachment<HTMLElement> = (strip) => {
    this.#strip = strip;
    this.#placed = false;
    let idle: ReturnType<typeof setTimeout> | undefined;
    const settle = (): void => {
      const byPage = this.#aim !== null;
      this.#aim = null;
      if (!byPage && this.moves) this.#onSettle(centred(strip));
    };
    const scroll = (): void => {
      this.#onNear(this.#aim ?? centred(strip));
      if ('onscrollend' in window) return;
      clearTimeout(idle);
      idle = setTimeout(settle, IDLE_MS);
    };
    const grab = (): void => {
      this.#aim = null;
    };
    strip.addEventListener('scroll', scroll, { passive: true });
    strip.addEventListener('scrollend', settle);
    strip.addEventListener('pointerdown', grab, { passive: true });
    strip.addEventListener('wheel', grab, { passive: true });
    return () => {
      clearTimeout(idle);
      this.#strip = null;
      strip.removeEventListener('scroll', scroll);
      strip.removeEventListener('scrollend', settle);
      strip.removeEventListener('pointerdown', grab);
      strip.removeEventListener('wheel', grab);
    };
  };

  /** False where the slides are laid out side by side and nothing scrolls. */
  get moves(): boolean {
    return this.#strip != null && this.#strip.scrollWidth > this.#strip.clientWidth + 1;
  }

  /** Forget the place: the next `show` jumps instead of gliding. */
  reset(): void {
    this.#placed = false;
  }

  show(index: number): void {
    if (!this.#strip) return;
    const how = this.#placed ? glide() : 'instant';
    this.#placed = true;
    if (!this.moves || centred(this.#strip) === index) return;
    this.#aim = index;
    centreOn(this.#strip, index, how);
  }
}
