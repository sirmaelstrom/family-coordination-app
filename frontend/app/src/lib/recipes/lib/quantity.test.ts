import { describe, expect, it } from 'vitest';
import { formatScaledQuantity } from './quantity';

describe('formatScaledQuantity', () => {
  it.each([
    [2, '2'],
    [0.125, '1\u20448'],
    [1.125, '1 1\u20448'],
    [1 / 6, '1\u20446'],
    [0.375, '3\u20448'],
    [0.38, '3\u20448'],
    [1.625, '1 5\u20448'],
    [2.83, '2 5\u20446'],
    [1.25, '1 ¼'],
    [1 / 3, '1\u20443'],
    [1.5, '1 ½'],
    [2 / 3, '2\u20443'],
    [2.75, '2 ¾'],
    [1.875, '1 7\u20448'],
    [1.2 / 2.5, '½'],
    [0.95, '0.95'],
  ])('shows %f as %s', (qty, text) => {
    expect(formatScaledQuantity(qty)).toBe(text);
  });
});
