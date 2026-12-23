// ─────────────────────────────────────────────────────────────────────────
// Quantity formatting + servings-scaling math. Client-only (no endpoint).
//
// ⚠ TWO DISTINCT FORMATTERS — do NOT merge them (spec §6 / §11.10):
//   • formatScaledQuantity — the DRAWER's *scaled* values. Uses RANGE
//     thresholds (Recipes.razor FormatQuantity, :897-905) because a scaled
//     value is fuzzy (e.g. 0.333… → "⅓"). Unicode-fraction glyphs.
//   • formatExactQuantity — the ingredient-LIST display. Uses EXACT-equality
//     checks (IngredientList.razor FormatQuantity, :106-132) because entered
//     values are precise. ASCII "1/2"-style fractions + mixed numbers.
// They differ on purpose; porting from intuition diverges.
// ─────────────────────────────────────────────────────────────────────────

// Fractions used by the scaled formatter. The app's font has only ½, ¼ and ¾ as characters; it builds the
// others from its own digits when they are written with a fraction slash (U+2044).
const EIGHTH = '1\u20448';
const QUARTER = '¼'; // ¼
const THIRD = '1\u20443';
const HALF = '½'; // ½
const TWO_THIRDS = '2\u20443';
const THREE_QUARTERS = '¾'; // ¾
const SEVEN_EIGHTHS = '7\u20448';

/** Mirror C# "0.##": round to ≤2 decimals, trim trailing zeros. */
function formatDecimal(n: number): string {
  const rounded = Math.round(n * 100) / 100;
  return String(rounded);
}

/**
 * Format a SCALED quantity for the detail drawer (range thresholds — the value
 * is the product of user scaling, so it's approximate). Ports
 * Recipes.razor:887-912 exactly.
 */
export function formatScaledQuantity(qty: number): string {
  if (qty === Math.floor(qty)) {
    return String(Math.trunc(qty));
  }

  const fractionalPart = qty - Math.floor(qty);
  const wholePart = Math.floor(qty);

  let fraction: string | null = null;
  if (fractionalPart >= 0.115 && fractionalPart < 0.135) fraction = EIGHTH;
  else if (fractionalPart >= 0.2 && fractionalPart < 0.3) fraction = QUARTER;
  else if (fractionalPart >= 0.3 && fractionalPart < 0.4) fraction = THIRD;
  else if (fractionalPart >= 0.45 && fractionalPart < 0.55) fraction = HALF;
  else if (fractionalPart >= 0.6 && fractionalPart < 0.7) fraction = TWO_THIRDS;
  else if (fractionalPart >= 0.7 && fractionalPart < 0.8) fraction = THREE_QUARTERS;
  else if (fractionalPart >= 0.865 && fractionalPart < 0.885) fraction = SEVEN_EIGHTHS;

  if (fraction != null) {
    return wholePart > 0 ? `${wholePart} ${fraction}` : fraction;
  }

  return formatDecimal(qty);
}

/**
 * Format an EXACT entered quantity for the ingredient list (exact-equality
 * fractions + mixed numbers). Ports IngredientList.razor:106-132 exactly.
 */
export function formatExactQuantity(qty: number): string {
  // Common fractions (exact).
  if (qty === 0.25) return '1/4';
  if (qty === 0.5) return '1/2';
  if (qty === 0.75) return '3/4';
  if (qty === 0.33 || qty === 1 / 3) return '1/3';
  if (qty === 0.67 || qty === 2 / 3) return '2/3';

  // Mixed fractions.
  const whole = Math.trunc(qty);
  const frac = qty - whole;

  if (frac === 0) return formatDecimal(whole);

  if (whole > 0) {
    if (frac === 0.25) return `${whole} 1/4`;
    if (frac === 0.5) return `${whole} 1/2`;
    if (frac === 0.75) return `${whole} 3/4`;
    if (frac === 0.33 || Math.abs(frac - 1 / 3) < 0.01) return `${whole} 1/3`;
    if (frac === 0.67 || Math.abs(frac - 2 / 3) < 0.01) return `${whole} 2/3`;
  }

  // Decimal fallback.
  return formatDecimal(qty);
}
