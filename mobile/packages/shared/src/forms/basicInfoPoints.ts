import type { FormField } from './appForms';

/**
 * Basic Information answers entered the ZED SA way (2026-12-04 in ZED SA; 2026-12-20 the ZED MSME app too, the user approved
 * the same entry): customers and outsourced processes as points, and a unit drop-down with its value as one question.
 * Moved here from the ZED SA app's BasicInfoScreens so both apps keep and read the answers the same way.
 */

/** 2026-12-04 (the product owner): customers / processes as points, 100 characters each, "Add more" for the next one. */
export const BULLET_MAX = 100;
export const BULLET_ITEMS = 15;
const BULLET = '\u2022 ';

/** The points of a stored answer: one per line, the bullet taken off (an older answer without bullets is one point). */
export const bulletItems = (text: string): string[] =>
  text
    .split(/\r?\n/)
    .map(l => l.replace(/^\s*[\u2022*-]\s*/, '').trim())
    .filter(Boolean)
    .flatMap(fitPoint);

/**
 * 2026-12-04 (ZED SA audit): an answer saved before the points (one long line) is split into points of at most BULLET_MAX
 * characters, at commas or semicolons first, else between words, so every point can still be edited.
 */
function fitPoint(line: string): string[] {
  if (line.length <= BULLET_MAX) return [line];
  const pack = (pieces: string[], joiner: string) => {
    const out: string[] = [];
    for (const piece of pieces) {
      const last = out[out.length - 1];
      if (last != null && last.length + joiner.length + piece.length <= BULLET_MAX) out[out.length - 1] = last + joiner + piece;
      else out.push(piece);
    }
    return out;
  };
  const chop = (word: string) => (word.length <= BULLET_MAX ? [word] : word.match(new RegExp(`.{1,${BULLET_MAX}}`, 'g')) ?? []);
  const words = (piece: string) => (piece.length <= BULLET_MAX ? [piece] : pack(piece.split(/\s+/).flatMap(chop), ' '));
  return pack(line.split(/\s*[,;]\s*/).filter(Boolean).flatMap(words), ', ');
}

/** The answer kept and sent: "• point" lines; empty points left out. */
export const bulletText = (items: string[]): string =>
  items
    .map(i => i.trim())
    .filter(Boolean)
    .map(i => BULLET + i)
    .join('\n');

/** "7. What is…" of a built-in form: the number is drawn in its chip, so the label's own is dropped. */
export const plainFieldLabel = (label: string | null | undefined) => (label ?? '').replace(/^\s*\d+\.\s*/, '');

/**
 * 2026-12-02 (approved): a unit drop-down immediately followed by its value is shown as one card. Paired by the form's keys
 * ("…Units" then "…Value", as the standard capacity and utilization questions) or by labels "<same question> (unit)" /
 * "<same question> (value)" in the same section; anything else stays two questions. Both answers stay separate fields.
 */
const UNIT_SUFFIX = /\(\s*unit\s*\)\s*$/i;
const VALUE_SUFFIX = /\(\s*value\s*\)\s*$/i;
export function isUnitValuePair(unit: FormField, value: FormField): boolean {
  if (unit.type !== 'dropdown' || (value.type !== 'number' && value.type !== 'decimal')) return false;
  const byKey = /Units?$/.test(unit.key) && /Value$/.test(value.key) && unit.key.replace(/Units?$/, '') === value.key.replace(/Value$/, '');
  const base = (label: string | null | undefined, suffix: RegExp) => plainFieldLabel((label ?? '').replace(suffix, '')).trim().toLowerCase();
  const byLabel =
    UNIT_SUFFIX.test(unit.label ?? '') && VALUE_SUFFIX.test(value.label ?? '') && unit.section === value.section && base(unit.label, UNIT_SUFFIX) === base(value.label, VALUE_SUFFIX);
  return byKey || byLabel;
}

/** The pair's question: the value's label without "(value)", else the unit's without "(unit)" (the built-in form's "Enter Value"). */
export function pairTitle(unit: FormField, value: FormField): string {
  if (VALUE_SUFFIX.test(value.label ?? '')) return plainFieldLabel((value.label ?? '').replace(VALUE_SUFFIX, '').trim());
  return plainFieldLabel((unit.label ?? '').replace(UNIT_SUFFIX, '').trim());
}
