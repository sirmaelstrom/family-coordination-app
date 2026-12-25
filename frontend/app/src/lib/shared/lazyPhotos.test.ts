import { describe, expect, it } from 'vitest';

const SOURCES = import.meta.glob('/src/lib/**/*.svelte', { query: '?raw', import: 'default', eager: true }) as Record<
  string,
  string
>;
const read = (file: string) => SOURCES[`/src/lib/${file}`];

// These lists draw one photo per recipe or per upload, with no upper bound. Without loading="lazy" opening one
// downloads every photo the household has ever stored, before the member has scrolled.
describe('photo lists that grow with the household', () => {
  it('the image picker loads only the photos near the screen', () => {
    const photos = read('recipes/lib/components/ImagePickerDialog.svelte').match(/<img\s[^>]*src=\{smallPhoto\(image\)\}[^>]*>/g) ?? [];
    expect(photos).toHaveLength(1);
    expect(photos[0]).toContain('loading="lazy"');
  });

  it('a dish asked to wait for its turn waits', () => {
    expect(read('tonight/Dish.svelte')).toContain("loading={lazy ? 'lazy' : 'eager'}");
  });

  it('the recipe wall asks every dish to wait', () => {
    const dishes = read('recipes/lib/components/RecipeTile.svelte').match(/<Dish\s[^>]*>/g) ?? [];
    expect(dishes).toHaveLength(1);
    expect(dishes[0]).toMatch(/\slazy\s/);
  });

  it('the picker loads the first rows at once and the rest as they come near', () => {
    const picker = read('meal-plan/lib/components/Picker.svelte');
    expect(picker.match(/<Dish\s[^>]*>/g)).toEqual([expect.stringMatching(/\{lazy\}/)]);
    expect(picker.match(/render tile\([^)]*\)/g)).toEqual([
      'render tile(r, true)',
      'render tile(m.recipe, true, m.ingredient)',
      'render tile(r, i > inRow)',
      'render tile(r, true)',
    ]);
  });
});

// A phone photo is several megabytes. Whatever shows one small asks for the small copy; these show it large.
describe('the size each photo is asked for', () => {
  const tags = (tag: RegExp) =>
    Object.entries(SOURCES).flatMap(([file, text]) => (text.match(tag) ?? []).map((found) => ({ file: file.replace('/src/lib/', ''), found })));

  it('every dish is a thumb or a tile, but for the one a page is about', () => {
    const large = tags(/<Dish\s[^]*?\/>/g).filter((d) => !/\s(thumb|tile)\b(?!=\{glimpse\})/.test(d.found));
    expect(large.map((d) => d.file).sort()).toEqual([
      'dashboard/App.svelte',
      'meal-plan/lib/components/Dinner.svelte',
      'recipes/RecipeApp.svelte',
    ]);
  });

  it('every other stored photo is a small copy, but for the lightbox and the one being edited', () => {
    const large = tags(/<img\s[^]*?\/>/g).filter((i) => !/src=\{(smallPhoto\(|pictureUrl)/.test(i.found));
    expect(large.map((i) => i.file).sort()).toEqual([
      'chores/lib/components/PhotoLightbox.svelte',
      'chores/lib/components/RoomEditSheet.svelte',
      'chores/lib/components/RoomEditSheet.svelte',
      'recipes/lib/components/ImageSection.svelte',
      'recipes/lib/components/ImportDialog.svelte',
      'tonight/Dish.svelte',
      'tonight/Dish.svelte',
    ]);
  });
});
