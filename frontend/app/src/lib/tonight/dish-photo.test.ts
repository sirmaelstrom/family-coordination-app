import { describe, expect, it, vi } from 'vitest';
import { render } from 'svelte/server';
import board from '../../../../../tests/FamilyCoordinationApp.Tests/Fixtures/ChoreBoard/board.json';
import ChoreCard from '#lib/chores/lib/components/ChoreCard.svelte';
import type { ChoreDto } from '#lib/chores/lib/types.ts';
import Dish from './Dish.svelte';
import { profileOf } from './focal.ts';

vi.mock('$app/paths', () => ({ resolve: (path: string) => path }));

const photosIn = (html: string): string[] => [...html.matchAll(/<img[^>]*src="([^"]*)"/g)].map((m) => m[1]);
const dish = (imagePath: string, props: object = {}): string[] =>
  photosIn(render(Dish, { props: { name: 'Leek soup', seed: 1, imagePath, ...props } }).body);
/** What the browser does once a photo has loaded. */
const shown = (src: string): void => void profileOf({ getAttribute: () => src, naturalWidth: 0 } as unknown as HTMLImageElement);

describe('which photo a dish asks for', () => {
  it('the small copy as a thumb or a tile, the full one on its own page', () => {
    expect(dish('/uploads/1/a.jpg', { thumb: true })).toEqual(['/uploads/1/a.jpg?size=small']);
    expect(dish('/uploads/1/a.jpg', { tile: true })).toEqual(['/uploads/1/a.jpg?size=small']);
    expect(dish('/uploads/1/a.jpg')).toEqual(['/uploads/1/a.jpg']);
  });

  it('a photo on another site is asked for as it is', () => {
    expect(dish('https://example.test/soup.jpg', { tile: true })).toEqual(['https://example.test/soup.jpg']);
  });

  it('opened from a list, shows the copy already here while the full one loads', () => {
    expect(dish('/uploads/1/b.jpg')).toEqual(['/uploads/1/b.jpg']);
    shown('/uploads/1/b.jpg?size=small');
    expect(dish('/uploads/1/b.jpg')).toEqual(['/uploads/1/b.jpg?size=small', '/uploads/1/b.jpg']);
    expect(dish('/uploads/1/b.jpg', { tile: true })).toEqual(['/uploads/1/b.jpg?size=small']);
  });
});

it('a chore card shows the small copy of its photo', () => {
  const chore = board.chores[0] as unknown as ChoreDto;
  expect(chore.photoPath).toBe('/uploads/1/abc.jpg');
  expect(photosIn(render(ChoreCard, { props: { chore, currentUserId: 100 } }).body)).toEqual(['/uploads/1/abc.jpg?size=small']);
});
