import { describe, expect, it } from 'vitest';
import { aisleFor, byAisle, nextAisle, splitItems, walkOrder } from './aisles.ts';
import type { ShoppingListItemDto } from './types';

const item = (id: number, name: string, category: string, isChecked = false): ShoppingListItemDto => ({
  id,
  name,
  category,
  isChecked,
  quantity: null,
  unit: null,
  checkedAt: null,
  sortOrder: 0,
  addedByName: null,
  addedByInitials: null,
  addedByPictureUrl: null,
  version: 1,
});

describe('walkOrder', () => {
  it('uses the shop layout until the household has set its own order', () => {
    const seeded = ['Meat', 'Produce', 'Dairy', 'Pantry', 'Spices', 'Frozen', 'Bakery', 'Beverages', 'Other'];
    expect(walkOrder(seeded)[0]).toBe('Produce');
    expect(walkOrder([])[0]).toBe('Produce');
    const own = ['Bakery', ...seeded.filter((s) => s !== 'Bakery')];
    expect(walkOrder(own)).toEqual(own);
  });
});

describe('aisleFor', () => {
  const aisles = ['Produce', 'Dairy', 'Pantry', 'Other'];
  it('keeps an item with others of its name', () => {
    expect(aisleFor('coffee Filters', 'Beverages', aisles, [item(1, 'Coffee filters', 'Pantry')])).toBe('Pantry');
  });
  it('maps a suggestion the household has no aisle for', () => {
    expect(aisleFor('Eggs', 'Eggs', aisles, [])).toBe('Dairy');
    expect(aisleFor('Milk', 'Dairy', aisles, [])).toBe('Dairy');
    expect(aisleFor('Bagels', 'Bread & Bakery', aisles, [])).toBe('Other');
  });
});

describe('byAisle and nextAisle', () => {
  const aisles = byAisle(
    [item(1, 'Milk', 'Dairy'), item(2, 'Limes', 'Produce', true), item(3, 'Kale', 'Produce'), item(4, 'Tape', 'Hardware')],
    ['Produce', 'Dairy'],
  );
  it('walks the known aisles in order, then the rest, with what is left first', () => {
    expect(aisles.map((a) => [a.name, a.left])).toEqual([['Produce', 1], ['Dairy', 1], ['Hardware', 1]]);
    expect(aisles[0].items.map((i) => i.name)).toEqual(['Kale', 'Limes']);
  });
  it('goes on to the next aisle with something left, wrapping round', () => {
    expect(nextAisle(aisles, 'Produce')).toBe('Dairy');
    expect(nextAisle(aisles, 'Hardware')).toBe('Produce');
    expect(nextAisle(byAisle([item(1, 'Milk', 'Dairy', true)], ['Dairy']), 'Dairy')).toBeNull();
  });
});

describe('splitItems', () => {
  it('splits a spoken or pasted run of items', () => {
    expect(splitItems('2 lb apples, milk\neggs, ')).toEqual(['2 lb apples', 'milk', 'eggs']);
    expect(splitItems('1,000 napkins')).toEqual(['1,000 napkins']);
  });
});
