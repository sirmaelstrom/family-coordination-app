// ─────────────────────────────────────────────────────────────────────────
// Dashboard island TS contract. MIRRORS the server DTOs in
// src/FamilyCoordinationApp/Services/Dtos/DashboardDtos.cs — kept in lockstep
// with tests/.../Fixtures/Dashboard/dashboard.json (DashboardDtoContractTests
// is the tripwire). A field rename / casing change here means the same change
// in that DTO + fixture (M9).
//
// ⚠ CASING: MealType is a real enum on the server DTO → it arrives as a
//   camelCase string ("breakfast"/"lunch"/"dinner"/"snack"). `today` is a
//   DateOnly → "YYYY-MM-DD"; format it for DISPLAY at noon-UTC, never
//   `new Date("YYYY-MM-DD")` (UTC-midnight parse = wrong day in US tz).
// ─────────────────────────────────────────────────────────────────────────

import type { MealType } from '#lib/api/recipeType.ts';
export type { MealType };

/** The four Home chore-card counts (mirrors ChoreHomeStats.Result). */
export interface DashboardChoreSummaryDto {
  activeTotal: number;
  overdue: number;
  dueToday: number;
  upForGrabs: number;
}

/** What is left on the current list, the one the shopping page opens on. */
export interface DashboardShoppingSummaryDto {
  remaining: number;
  checked: number;
  total: number;
}

/** One of today's planned meals — type + resolved display name. */
export interface DashboardMealDto {
  mealType: MealType;
  displayName: string;
}

/** A one-off chore nobody has done in a long time: Home asks whether to keep or delete it. */
export interface OldChoreDto {
  id: number;
  name: string;
  icon: string;
  dueOn: string | null; // "YYYY-MM-DD"; null when it never had a due date
  addedOn: string; // "YYYY-MM-DD"
  version: number;
}

/** The whole dashboard read-aggregate (one round-trip). */
export interface DashboardDto {
  greetingName: string;
  householdName: string;
  today: string; // "YYYY-MM-DD"
  chores: DashboardChoreSummaryDto;
  shopping: DashboardShoppingSummaryDto;
  todaysMeals: DashboardMealDto[];
  oldChores: OldChoreDto[];
}

/** Shell context the Razor host hands the island via root data-attrs. */
// The canonical app-wide ShellContext (quest 76e6f169 collapsed the per-island copies).
export type { ShellContext } from '#lib/session.svelte.ts';
