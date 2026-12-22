// A generated list reads one Monday–Sunday meal-plan week (the server's GetWeekStartDate), so a range that runs
// past the start week's Sunday would drop meals. The dialog checks this before submit; the server refuses it too.

const DAY_MS = 86_400_000;
const DAY_NAMES = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

function parse(iso: string): number | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  return m ? Date.UTC(+m[1], +m[2] - 1, +m[3]) : null;
}

function label(ms: number): string {
  const d = new Date(ms);
  return `${DAY_NAMES[d.getUTCDay()]} ${d.toISOString().slice(0, 10)}`;
}

/** "Fri … to Sun …", or just the day when the range is a single day. */
function span(from: number, to: number): string {
  return from === to ? label(from) : `${label(from)} to ${label(to)}`;
}

export interface CrossWeek {
  /** Last valid end date for this list: the start week's Sunday (YYYY-MM-DD). */
  firstEnd: string;
  /** Monday–Sunday weeks the chosen range touches (2 or more). */
  weeks: number;
  message: string;
}

/** null when the range stays inside the start date's Monday–Sunday week (or is incomplete/invalid). */
export function crossWeek(startDate: string, endDate: string): CrossWeek | null {
  const start = parse(startDate);
  const end = parse(endDate);
  if (start == null || end == null || end < start) return null;
  const monday = start - ((new Date(start).getUTCDay() + 6) % 7) * DAY_MS;
  const sunday = monday + 6 * DAY_MS;
  if (end <= sunday) return null;
  const weeks = Math.floor((end - monday) / (7 * DAY_MS)) + 1;
  const later =
    weeks === 2
      ? `then a second list for ${span(sunday + DAY_MS, end)}`
      : `then one list for each of the ${weeks - 1} later Monday–Sunday weeks, starting ${label(sunday + DAY_MS)}`;
  return {
    firstEnd: new Date(sunday).toISOString().slice(0, 10),
    weeks,
    message:
      `This range spans ${weeks} meal-plan weeks, but a list covers one Monday–Sunday week, so later meals would be left out. ` +
      `Generate ${span(start, sunday)} first, ${later}.`,
  };
}
