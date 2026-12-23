import { describe, expect, it } from 'vitest';
import { cropTo, profileFrom } from './focal.ts';

/** A grey 24×24 picture with a red patch over the given columns and rows. */
function picture(cols: [number, number], rows: [number, number]): number[] {
  const px: number[] = [];
  for (let y = 0; y < 24; y++) {
    for (let x = 0; x < 24; x++) {
      const hit = x >= cols[0] && x < cols[1] && y >= rows[0] && y < rows[1];
      px.push(...(hit ? [210, 60, 30, 255] : [120, 120, 120, 255]));
    }
  }
  return px;
}

describe('cropTo', () => {
  it('slides a tall crop to the food', () => {
    const right = profileFrom(picture([16, 24], [6, 18]), 1.5);
    const [x, y] = cropTo(right, 0.5).split(' ');
    expect(parseInt(x)).toBeGreaterThan(75);
    expect(y).toBe('50%');
    expect(parseInt(cropTo(profileFrom(picture([0, 8], [6, 18]), 1.5), 0.5))).toBeLessThan(25);
  });
  it('slides a wide crop up or down, and centres what it can\'t read', () => {
    const low = profileFrom(picture([6, 18], [16, 24]), 0.7);
    expect(parseInt(cropTo(low, 2).split(' ')[1])).toBeGreaterThan(75);
    expect(cropTo(null, 1)).toBe('50% 50%');
  });
});
