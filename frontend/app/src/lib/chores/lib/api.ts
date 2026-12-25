import type {
  ChoreBoardDto,
  ChoreDto,
  ChoreSubtaskDto,
  ChoreEquityDto,
  ChoreRecapDto,
  ChoreLedgerDto,
  EquityWindow,
  CapacityTier,
  RoomDto,
  EffortTier,
  RecurrenceMode,
  DigestSettingsView,
  DigestSettingsUpdate,
} from './types';
import { ApiError, apiGet, apiSend, apiUpload } from '#lib/api/client.ts';

const CHORES_BASE = '/api/chores';
const ROOMS_BASE = '/api/rooms';

// Transport + error contract live in #lib/api/client (the one HTTP boundary,
// quest 79aa83e7). Re-exported so island-internal imports keep working.
// Chores semantics: any 4xx is a non-retryable rejection EXCEPT 409, the
// genuine xmin conflict (WP-11 refetches the board and retries on 409 only).
export { ApiError };

// ─── Mutation request/response shapes (typed now for WP-11) ─────────────────

/** Concurrency token echoed on every chore mutation (xmin from ChoreDto.version). */
export interface VersionRequest {
  version: number;
}

export interface CreateChoreRequest {
  name: string;
  description?: string | null;
  /** Phase 13: the chore's room memberships (was a single roomId). [] or omitted = General. */
  roomIds?: number[];
  recurrenceMode: RecurrenceMode;
  intervalDays?: number | null;
  /** ISO date "YYYY-MM-DD" (DateOnly server-side). */
  anchorDate?: string | null;
  /** camelCase [Flags] enum string, e.g. "monday, thursday"; null when not Fixed-weekly. */
  daysOfWeek?: string | null;
  dayOfMonth?: number | null;
  effortTier: EffortTier;
  ownerUserId?: number | null;
  assigneeUserId?: number | null;
  photoPath?: string | null;
  /** Optional emoji/short-code icon; "" or omitted = none. */
  icon?: string;
  /** Number of people required to satisfy the chore. Omit or 1 = normal single-person chore. */
  requiredCount?: number;
  /** Initial named roster for a multi-person chore (X>1) — each seeded as Assigned. Ignored for X=1. */
  assignedUserIds?: number[];
  /** ISO date "YYYY-MM-DD" — first-due floor at creation (null/omitted = due now). No client date math (MN4). */
  snoozedUntil?: string | null;
  /** One per quick-add submission, reused for retries, so a lost-answer retry is not saved twice. */
  requestId?: string;
}

/** No assignee — assignment never moves via edit. Carries the version. */
export interface UpdateChoreRequest {
  name: string;
  description?: string | null;
  /** Phase 13: room memberships (was a single roomId). [] clears to General; omit to preserve. */
  roomIds?: number[];
  recurrenceMode: RecurrenceMode;
  intervalDays?: number | null;
  anchorDate?: string | null;
  daysOfWeek?: string | null;
  dayOfMonth?: number | null;
  effortTier: EffortTier;
  ownerUserId?: number | null;
  version: number;
  /** council C4 — must round-trip so edit-photo works end-to-end. */
  photoPath?: string | null;
  /** Optional emoji/short-code icon; "" or omitted = none. */
  icon?: string;
  /** Number of distinct contributors required to satisfy the chore (WP-05). Omit or 1 = normal. */
  requiredCount?: number;
  /** ISO date "YYYY-MM-DD" — the next-due floor (snooze); null = no floor. Carried on the edit PUT (MN4). */
  snoozedUntil?: string | null;
}

/**
 * Body for PATCH /{id}/snooze — supply EXACTLY one of {days} / {until} (or {until:null} to un-snooze), plus
 * the xmin `version`. `version` MUST be in the body (the server binds it from JSON; omitting it binds 0 → a
 * spurious 409). The server resolves the floor date in the household timezone (MN4 — never client date math).
 */
export type SnoozeRequestBody =
  | { days: number; version: number }
  | { until: string | null; version: number };

export interface SeedStarterResponse {
  seeded: boolean;
}

/** targetUserId null ⇒ return-to-pile. */
export interface HandOffRequest {
  targetUserId?: number | null;
  version: number;
}

export interface CompleteRequest {
  note?: string | null;
  photoPath?: string | null;
  version: number;
  /** Co-signers for multi-person chores (WP-05); omit for single-person completions. */
  participantUserIds?: number[];
}

/** Add a named member to a multi-person chore's roster (Assigned). */
export interface AssignRosterRequest {
  subjectUserId: number;
  version: number;
}

/** Leave/remove from a roster. subjectUserId omitted/null ⇒ the caller leaves. */
export interface LeaveRosterRequest {
  subjectUserId?: number | null;
  version: number;
}

export interface PhotoUploadResponse {
  photoPath: string;
}

export interface DefaultViewResponse {
  view: string | null;
}

export interface ReorderRoomsRequest {
  orderedRoomIds: number[];
}

export interface RoomUpsertRequest {
  name: string;
  icon?: string | null;
  photoPath?: string | null;
}

// ─── Board read (the ONE payload all lenses group client-side, M11) ─────────

export async function getBoard(): Promise<ChoreBoardDto> {
  return apiGet<ChoreBoardDto>(`${CHORES_BASE}/board`);
}

// ─── Equity read (separate cached payload — the ONLY non-board fetcher, M11) ──
// The four v1.0 lenses group the one board payload client-side; the Equity lens
// is the sole lens with its own endpoint. credentials:include like getBoard.

export async function getEquity(
  window: EquityWindow = 'week',
): Promise<ChoreEquityDto> {
  return apiGet<ChoreEquityDto>(`${CHORES_BASE}/equity?window=${window}`);
}

// ─── Recap read (separate cached payload — like equity, its own endpoint) ─────
// The in-app weekly recap (current-week digest content + week-over-week trend).
// Read-only; `weeks` is the trend length (server clamps 1..26).

export async function getRecap(weeks = 8): Promise<ChoreRecapDto> {
  return apiGet<ChoreRecapDto>(`${CHORES_BASE}/recap?weeks=${weeks}`);
}

// ─── Ledger read (chore-history C surface — its own cached payload, like recap) ─
// The browsable completion ledger: feed + weave scaffold + ghost rows + gone-quiet
// band. Read-only; `weeks` is the weave length (default 12; server clamps 1..26).
// Server is authoritative on clamping — no client date math (MN9).

export async function getLedger(weeks = 12): Promise<ChoreLedgerDto> {
  return apiGet<ChoreLedgerDto>(`${CHORES_BASE}/ledger?weeks=${weeks}`);
}

// ─── Chore mutations (WP-11 wires these to optimistic UI + 409 retry) ───────

export async function createChore(body: CreateChoreRequest): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/`, 'POST', body);
}

export async function updateChore(
  choreId: number,
  body: UpdateChoreRequest,
): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}`, 'PUT', body);
}

export async function deleteChore(choreId: number, version: number): Promise<void> {
  await apiSend<void>(`${CHORES_BASE}/${choreId}`, 'DELETE', { version } satisfies VersionRequest);
}

export async function claimChore(choreId: number, version: number): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/claim`, 'POST', { version } satisfies VersionRequest);
}

/** Take a chore held by someone else — assign it to the caller as a self-claim (displaces the holder). */
export async function takeChore(choreId: number, version: number): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/take`, 'POST', { version } satisfies VersionRequest);
}

export async function dropChore(choreId: number, version: number): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/drop`, 'POST', { version } satisfies VersionRequest);
}

export async function handOffChore(
  choreId: number,
  body: HandOffRequest,
): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/handoff`, 'POST', body);
}

export async function completeChore(
  choreId: number,
  body: CompleteRequest,
): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/complete`, 'POST', body);
}

/**
 * Set or clear a chore's next-due floor (snooze). `{days}` snoozes N days from today; `{until}` is an explicit
 * "YYYY-MM-DD" (server validates it is > today); `{until:null}` un-snoozes. Returns the projected ChoreDto
 * (carrying the fresh `snoozedUntil` + `isSnoozed` + recomputed `dueState`/`nextDueAt`). Same ApiError/409
 * handling as the sibling mutations.
 */
export async function snoozeChore(choreId: number, body: SnoozeRequestBody): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/snooze`, 'PATCH', body);
}

/** Still wanted: Home stops asking about this old one-off chore for a while. The chore itself stays the same. */
export async function keepChore(choreId: number, version: number): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/keep`, 'POST', { version } satisfies VersionRequest);
}

// ─── Roster mutations (multi-person named soft roster, rework) ──────────────
// Each returns the projected ChoreDto; the store reconciles via the board GET
// for the authoritative roster (the single-chore response carries an empty one).

/** Assign a named member to a multi-person chore's roster (Assigned — a declinable pre-opt-in). */
export async function assignRoster(
  choreId: number,
  subjectUserId: number,
  version: number,
): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/roster/assign`, 'POST', { subjectUserId, version } satisfies AssignRosterRequest);
}

/** Commit the caller to a multi-person chore's roster ("I'm in" — self-opt-in or confirm). */
export async function commitRoster(choreId: number, version: number): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/roster/commit`, 'POST', { version } satisfies VersionRequest);
}

/** Leave/remove from a roster. `subjectUserId` null ⇒ the caller leaves. */
export async function leaveRoster(
  choreId: number,
  subjectUserId: number | null,
  version: number,
): Promise<ChoreDto> {
  return apiSend<ChoreDto>(`${CHORES_BASE}/${choreId}/roster/leave`, 'POST', { subjectUserId, version } satisfies LeaveRosterRequest);
}

// ─── Checklist / subtasks (Phase 14 — versionless / last-write-wins) ────────
// NO version field anywhere: these touch only the subtask row, never the chore's
// xmin. Create/Update return the affected ChoreSubtaskDto; Delete is 204 (no body).

export interface CreateSubtaskRequest {
  title: string;
}

export interface UpdateSubtaskRequest {
  title?: string;
  isDone?: boolean;
  sortOrder?: number;
}

/** Add a checklist item to a chore. POST .../{choreId}/subtasks → the new ChoreSubtaskDto. */
export async function createSubtask(
  choreId: number,
  body: CreateSubtaskRequest,
): Promise<ChoreSubtaskDto> {
  return apiSend<ChoreSubtaskDto>(`${CHORES_BASE}/${choreId}/subtasks`, 'POST', body);
}

/** Patch a checklist item (any subset of title/isDone/sortOrder). PUT → the updated ChoreSubtaskDto. */
export async function updateSubtask(
  choreId: number,
  subtaskId: number,
  body: UpdateSubtaskRequest,
): Promise<ChoreSubtaskDto> {
  return apiSend<ChoreSubtaskDto>(`${CHORES_BASE}/${choreId}/subtasks/${subtaskId}`, 'PUT', body);
}

/** Remove a checklist item. DELETE → 204 (no body). */
export async function deleteSubtask(choreId: number, subtaskId: number): Promise<void> {
  await apiSend<void>(`${CHORES_BASE}/${choreId}/subtasks/${subtaskId}`, 'DELETE');
}

/**
 * Re-order a chore's checklist — the full new order as a list of subtask ids. PUT → 204.
 * Versionless / atomic on the server (mirrors reorderRooms); SortOrder is set by list position.
 */
export async function reorderSubtasks(choreId: number, orderedSubtaskIds: number[]): Promise<void> {
  await apiSend<void>(`${CHORES_BASE}/${choreId}/subtasks/reorder`, 'PUT', { orderedSubtaskIds });
}

/** Upload a chore photo (multipart field name `file`) → { photoPath } to pass in create/complete. */
export async function uploadChorePhoto(
  choreId: number,
  file: File,
): Promise<PhotoUploadResponse> {
  const form = new FormData();
  form.append('file', file);
  // No Content-Type header — the browser sets the multipart boundary.
  return apiUpload<PhotoUploadResponse>(`${CHORES_BASE}/${choreId}/photo`, form);
}

/**
 * Seed the household with starter chores (WP-06 backfill endpoint).
 * Idempotent — a second call returns `{ seeded: false }` (no-op).
 */
export async function seedStarter(): Promise<SeedStarterResponse> {
  return apiSend<SeedStarterResponse>(`${CHORES_BASE}/seed-starter`, 'POST');
}

/** Persist the caller's roaming default lens (WP-12). null/blank clears to default. */
export async function setDefaultView(view: string | null): Promise<DefaultViewResponse> {
  return apiSend<DefaultViewResponse>(`${CHORES_BASE}/me/default-view`, 'PATCH', { view });
}

/**
 * Persist the caller's OWN physical-capacity tier (Phase 15 WP-05/WP-06; self-set only — MN5). Mirrors
 * `setDefaultView`. The input is NON-nullable (the UI always sends one of {Full, Reduced, Minimal} — there
 * is no clear-to-null path); the endpoint echoes the persisted `{ tier }` on 200. The fresh tier also rides
 * the next equity payload as `callerCapacityTier`, so the store invalidates equity after a successful PATCH.
 */
export async function setCapacity(tier: CapacityTier): Promise<{ tier: CapacityTier | null }> {
  return apiSend<{ tier: CapacityTier | null }>(`${CHORES_BASE}/me/capacity`, 'PATCH', { tier });
}

// ─── Digest settings (WP-11) ─────────────────────────────────────────────────
//
// ⚠ MN7 (write-only webhook): GET never returns the webhook URL — only
// hasWebhook + a masked hint. The PUT body carries the URL only when
// webhookAction is 'set'. Never log or render the URL client-side.

/**
 * Fetch the household's digest settings (safe view — no webhook URL).
 * Returns enabled state, cadence, day, hour, hasWebhook + hint, lastSentAt.
 */
export async function getDigestSettings(): Promise<DigestSettingsView> {
  return apiGet<DigestSettingsView>(`${CHORES_BASE}/digest-settings`);
}

/**
 * Persist digest settings. The tri-state `webhookAction` controls the secret:
 *   'keep'  → leave the stored URL unchanged (omit webhookUrl)
 *   'set'   → encrypt + store webhookUrl (include webhookUrl in body)
 *   'clear' → remove the stored URL (omit webhookUrl)
 * Returns the refreshed DigestSettingsView (no URL in response).
 * ⚠ Do NOT log `body.webhookUrl`; do NOT put it in a query string.
 */
export async function updateDigestSettings(
  body: DigestSettingsUpdate,
): Promise<DigestSettingsView> {
  return apiSend<DigestSettingsView>(`${CHORES_BASE}/digest-settings`, 'PUT', body);
}

// ─── Room admin (/api/rooms) ────────────────────────────────────────────────

export async function listRooms(): Promise<RoomDto[]> {
  return apiGet<RoomDto[]>(`${ROOMS_BASE}/`);
}

export async function getRoom(roomId: number): Promise<RoomDto> {
  return apiGet<RoomDto>(`${ROOMS_BASE}/${roomId}`);
}

export async function createRoom(body: RoomUpsertRequest): Promise<RoomDto> {
  return apiSend<RoomDto>(`${ROOMS_BASE}/`, 'POST', body);
}

export async function updateRoom(
  roomId: number,
  body: RoomUpsertRequest,
): Promise<RoomDto> {
  return apiSend<RoomDto>(`${ROOMS_BASE}/${roomId}`, 'PUT', body);
}

export async function deleteRoom(roomId: number): Promise<void> {
  await apiSend<void>(`${ROOMS_BASE}/${roomId}`, 'DELETE');
}

export async function reorderRooms(orderedRoomIds: number[]): Promise<void> {
  await apiSend<void>(`${ROOMS_BASE}/reorder`, 'POST', { orderedRoomIds } satisfies ReorderRoomsRequest);
}

export async function uploadRoomPhoto(
  roomId: number,
  file: File,
): Promise<PhotoUploadResponse> {
  const form = new FormData();
  form.append('file', file);
  return apiUpload<PhotoUploadResponse>(`${ROOMS_BASE}/${roomId}/photo`, form);
}
