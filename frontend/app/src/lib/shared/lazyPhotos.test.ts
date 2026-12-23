import { describe, expect, it } from 'vitest';

const SOURCES = import.meta.glob('/src/lib/**/*.svelte', { query: '?raw', import: 'default', eager: true }) as Record<
  string,
  string
>;

// These lists draw one full-size photo per recipe or per upload, with no upper bound. Without loading="lazy" opening
// one downloads every photo the household has ever stored, before the member has scrolled.
const LISTS = [
  'meal-plan/lib/components/RecipePickerSheet.svelte',
  'recipes/lib/components/ImagePickerDialog.svelte',
  'recipes/lib/components/RecipeCard.svelte',
];

describe('photo lists that grow with the household', () => {
  it.each(LISTS)('%s loads only the photos near the screen', (file) => {
    const photos = SOURCES[`/src/lib/${file}`].match(/<img\s[^>]*src=\{(?:recipe\.imagePath|image)\b[^>]*>/g) ?? [];
    expect(photos).toHaveLength(1);
    expect(photos[0]).toContain('loading="lazy"');
  });
});
