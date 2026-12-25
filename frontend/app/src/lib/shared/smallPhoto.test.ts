import { describe, expect, it } from 'vitest';
import { smallPhoto } from './smallPhoto.ts';

describe('smallPhoto', () => {
  it('asks for the small copy of a stored photo', () => {
    expect(smallPhoto('/uploads/1/a.jpg')).toBe('/uploads/1/a.jpg?size=small');
  });

  it.each(['https://example.test/uploads/1/a.jpg?w=2', '/images/recipe-placeholder.svg', '/uploads/1/a.jpg?size=small'])(
    'leaves %s alone',
    (path) => {
      expect(smallPhoto(path)).toBe(path);
    },
  );
});
