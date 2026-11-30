/** 2026-11-14 (approved): one kind of assessor, ticked for the levels and modes it may do (Users.AssessmentModes). */
export interface ScopeItem {
  level: string;
  modes: string[];
}

/** The assessor may take the level in this mode; an assessor without ticks in the answer (surveillance) is not limited. */
export function mayAssess(a: { assessments?: ScopeItem[] | null }, level: string, mode: 'Desktop' | 'Remote' | 'Onsite'): boolean {
  if (!a.assessments) return true;
  const l = level.trim().toLowerCase();
  return a.assessments.some((x) => x.level.toLowerCase() === l && x.modes.includes(mode));
}

/**
 * 2026-11-30 (the owner: assessors by the states and NIC sectors set for them, as the agencies): the assessor covers the unit's
 * plant state (PlantState) and NIC sector (NicSector, 2 digits). None listed, or the unit's not known: no limit.
 */
export function coversUnit(a: { states?: string[] | null; nicSectors?: string[] | null }, unit: Record<string, unknown>): boolean {
  const norm = (v: unknown) => (v === null || v === undefined ? '' : String(v)).trim().toLowerCase();
  const state = norm(unit['PlantState']);
  const sector = norm(unit['NicSector']);
  if (a.states?.length && state && !a.states.some((s) => norm(s) === state)) return false;
  if (a.nicSectors?.length && sector && !a.nicSectors.some((s) => norm(s) === sector)) return false;
  return true;
}

/** "Bronze: Desktop", "Silver: Desktop, Onsite" for the lists. */
export function scopeChips(items: ScopeItem[] | null | undefined): string[] {
  return (items ?? []).filter((x) => x.modes.length).map((x) => `${x.level === 'ZEDX' ? 'ZED-X' : x.level}: ${x.modes.join(', ')}`);
}
