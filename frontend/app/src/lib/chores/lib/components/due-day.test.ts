import { render } from 'svelte/server';
import { afterEach, describe, expect, it } from 'vitest';
import board from '../../../../../../../tests/FamilyCoordinationApp.Tests/Fixtures/ChoreBoard/board.json';
import ChoreCard from './ChoreCard.svelte';
import type { ChoreDto } from '../types';

// The repo has no Node types; TZ is the one thing needed from the process.
const { env } = (globalThis as unknown as { process: { env: Record<string, string | undefined> } }).process;
const home = env.TZ;
afterEach(() => {
  if (home === undefined) delete env.TZ;
  else env.TZ = home;
});

describe('the due day on a chore card', () => {
  // The fifth chore in the fixture is due on June 20 in the household's zone (Central).
  it.each(['America/Chicago', 'America/New_York', 'America/Denver', 'America/Los_Angeles', 'Pacific/Honolulu'])(
    'is the household day on a phone set to %s',
    (zone) => {
      env.TZ = zone;
      const chore = board.chores[4] as unknown as ChoreDto;
      const html = render(ChoreCard, { props: { chore, currentUserId: 100 } }).body;
      expect(html).toContain('Jun 20');
      expect(html).not.toContain('Jun 19');
    },
  );
});
