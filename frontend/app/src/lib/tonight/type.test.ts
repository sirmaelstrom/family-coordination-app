import { describe, expect, it } from 'vitest';
import { fitName, typeset } from './type.ts';

describe('dish names', () => {
  it('keeps a short compound together and lets a long one break', () => {
    expect(typeset('Two-bean chili')).toBe('Two\u2011bean chili');
    expect(typeset('Slow-cooker-pulled-pork')).toBe('Slow-cooker-pulled-pork');
  });

  it('breaks a word too long for its line with a hyphen, between syllables', () => {
    const broken = (name: string, line: number): string => typeset(name, line).replaceAll('\u00ad', '|');
    expect(broken('Strawberries and cream', 6)).toBe('Straw|ber|ries and cream');
    expect(broken('Butterscotch', 6)).toBe('But|ter|scotch');
    expect(broken('Marshmallows', 6)).toBe('Marsh|mal|lows');
    expect(broken('Cheeseburgers', 6)).toBe('Cheese|bur|gers');
    expect(broken('Sandwiches', 5)).toBe('Sand|wiches');
    expect(broken('Two-bean chili', 3)).toBe('Two-bean chili');
    expect(broken('Strawberries and cream', 20)).toBe('Strawberries and cream');
    expect(broken('Donaudampfschifffahrt', 11)).toContain('|');
  });

  it('measures the letters, not only how many there are', () => {
    expect(fitName('Grandma', 124, 400, 12)).toBeLessThan(fitName('Fillets', 124, 400, 12));
    // "Grandma" is 4.62 ems wide in Literata at 650.
    expect(fitName('Grandma', 124, 400, 12) * 4.62).toBeLessThanOrEqual(100);
  });

  it('shrinks for a low box, a long word and a long name', () => {
    const tall = fitName('Buttery mashed potatoes', 160, 400);
    expect(fitName('Buttery mashed potatoes', 160, 64)).toBeLessThan(tall);
    expect(fitName('Butterscotch', 160, 400)).toBeLessThan(fitName('Curry', 160, 400));
    expect(fitName('A name that goes on and on because somebody pasted a whole sentence', 340, 400)).toBeLessThan(
      fitName('Curry', 340, 400),
    );
  });
});
