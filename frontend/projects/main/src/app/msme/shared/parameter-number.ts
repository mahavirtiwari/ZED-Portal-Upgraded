/**
 * 2026-12-03 (the product owner, migration 0126): the number a questionnaire parameter is SHOWN as (Admin → Masters →
 * Parameters → "Shown as"), e.g. 1 for the sector-specific Leadership parameter coded 26, its requirements then 1.1, 1.2.
 * Display only: the code (SectionCode) stays the key every page posts back and matches rows by. The server adds `ShownAs`
 * (dictionary rows) or `shownAs` (typed rows) to a unit's parameter, requirement, checkpoint ... rows; empty = the code.
 * Every page that shows a unit's parameters uses these instead of the raw code.
 */
type Row = Readonly<Record<string, unknown>> | null | undefined;

function text(value: unknown): string {
  return value === null || value === undefined ? '' : String(value).trim();
}

/** The parameter's number on screen: its "Shown as", else its code (`codeKey`, else SectionCode / sectionCode / code). */
export function paramNo(row: Row | object, codeKey?: string): string {
  const r = row as Row;
  if (!r) return '';
  const shown = text(r['ShownAs'] ?? r['shownAs']);
  if (shown) return shown;
  return text(codeKey ? r[codeKey] : (r['SectionCode'] ?? r['sectionCode'] ?? r['code']));
}

/** A requirement's number on screen: {parameter number}.{requirement code}; the parameter row may be the requirement's own. */
export function requirementNo(parameter: Row | object, requirementCode: unknown): string {
  return `${paramNo(parameter)}.${text(requirementCode)}`;
}

/** Sorts parameters by their number on screen (numeric, then the code), as the server does; a new array. */
export function byParamNo<T extends object>(rows: readonly T[], codeKey?: string): T[] {
  const key = (r: T) => {
    const n = Number(paramNo(r, codeKey));
    return Number.isFinite(n) ? n : Number.MAX_SAFE_INTEGER;
  };
  const code = (r: T) => {
    const c = Number(text((r as Record<string, unknown>)[codeKey ?? 'SectionCode'] ?? (r as Record<string, unknown>)['sectionCode'] ?? (r as Record<string, unknown>)['code']));
    return Number.isFinite(c) ? c : Number.MAX_SAFE_INTEGER;
  };
  return [...rows].sort((a, b) => key(a) - key(b) || code(a) - code(b));
}
