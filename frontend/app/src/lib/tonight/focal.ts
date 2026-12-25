// Where the food is in a photo. A family's pictures are any shape with the plate anywhere in them, and the plan
// crops them hard: a tall column on a desktop, a small square in the week strip. This reads a 24-pixel copy of the
// picture and slides the crop to where the warm, colourful, detailed part is. Nothing leaves the page.

const N = 24;

export interface Profile {
  ratio: number;
  /** How much there is to look at in each of the N columns and rows. */
  x: number[];
  y: number[];
}

/** Interest per column and row from N×N RGBA pixels. */
export function profileFrom(pixels: ArrayLike<number>, ratio: number): Profile {
  const x = new Array<number>(N).fill(0);
  const y = new Array<number>(N).fill(0);
  const light = (i: number): number => (pixels[i * 4] + pixels[i * 4 + 1] + pixels[i * 4 + 2]) / 765;
  for (let row = 0; row < N; row++) {
    for (let col = 0; col < N; col++) {
      const i = row * N + col;
      const [r, g, b] = [pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2]];
      const max = Math.max(r, g, b);
      const saturation = max === 0 ? 0 : (max - Math.min(r, g, b)) / max;
      const warmth = r >= g && g >= b ? 1.5 : b === max ? 0.3 : 0.9;
      const right = col < N - 1 ? Math.abs(light(i) - light(i + 1)) : 0;
      const below = row < N - 1 ? Math.abs(light(i) - light(i + N)) : 0;
      const bright = Math.min(1, light(i) * 2.2);
      const centre = 1 - 0.35 * Math.hypot((col + 0.5) / N - 0.5, (row + 0.5) / N - 0.5);
      const interest = (saturation * saturation * warmth * bright + 1.4 * (right + below)) * centre;
      x[col] += interest;
      y[row] += interest;
    }
  }
  return { ratio, x, y };
}

/** Start of the window of `size` (0..1) that has the interest in its middle, as an object-position percentage. */
function slide(interest: number[], size: number): number {
  if (size >= 0.999) return 50;
  const width = Math.max(1, Math.round(size * N));
  let best = 0;
  let bestSum = -1;
  for (let start = 0; start + width <= N; start++) {
    let sum = 0;
    for (let i = 0; i < width; i++) {
      const off = Math.abs((i + 0.5) / width - 0.5) * 2;
      sum += interest[start + i] * (1 - 0.7 * off);
    }
    if (sum > bestSum) [best, bestSum] = [start, sum];
  }
  const percent = (best / Math.max(1, N - width)) * 100;
  return Math.round(percent * 0.9 + 50 * 0.1);
}

/** `object-position` for this photo in a box of the given width / height. */
export function cropTo(profile: Profile | null, boxRatio: number): string {
  if (!profile || !boxRatio) return '50% 50%';
  const wide = profile.ratio > boxRatio;
  const x = wide ? slide(profile.x, boxRatio / profile.ratio) : 50;
  const y = wide ? 50 : slide(profile.y, profile.ratio / boxRatio);
  return `${x}% ${y}%`;
}

const known = new Map<string, Profile | null>();

/** Whether a photo has been shown since the app opened, so the browser still has it. */
export const isRead = (path: string): boolean => known.has(path);

/** The profile of a loaded photo, read once per address. A photo from another site can't be read: null. */
export function profileOf(img: HTMLImageElement): Profile | null {
  const src = img.getAttribute('src') ?? '';
  const cached = known.get(src);
  if (cached !== undefined) return cached;
  let profile: Profile | null = null;
  try {
    const canvas = new OffscreenCanvas(N, N);
    const context = canvas.getContext('2d', { willReadFrequently: true });
    if (context && img.naturalWidth > 0) {
      context.drawImage(img, 0, 0, N, N);
      profile = profileFrom(context.getImageData(0, 0, N, N).data, img.naturalWidth / img.naturalHeight);
    }
  } catch {
    profile = null;
  }
  known.set(src, profile);
  return profile;
}
