import { EMOJI_NOT_ALLOWED, hasEmoji } from './noEmoji';
import { REQUIRED } from './validation';
import { isProductWise, productColumns, productErrors, PRODUCTS_FIELD, tidyProduct } from './productDetails';
import {
  customFieldsPayload,
  hiddenStandardKeys,
  isColumnAsked,
  isAnswered,
  isFieldShown,
  validateForm,
  valueAtPath,
  type FormDefinition,
  type FormField,
} from './appForms';

/**
 * The legacy Basic Information object of the MSME, site assessor and consultant apps, with the properties the Admin
 * forms add to the draft on the phone (never sent inside `basicInformation`).
 */
export type BasicInfoDraft = {
  assessorSelfie?: unknown;
  customAnswers?: Record<string, unknown> | null;
  customFields?: Record<string, unknown> | null;
  formVersion?: string | null;
  omittedFields?: string[] | null;
  optionalFields?: string[] | null;
  /** 2026-12-23: the status of the sections the Admin added, and the sections of the form filled in (consultant app). */
  sectionStatus?: Record<string, unknown> | null;
  shownSections?: string[] | null;
  /** 2026-12-29: the form filled in asked the details of each product (true) or once for the unit (false); sent with the submit. */
  productWise?: boolean | null;
};

/** Properties of the draft that are the app's own and never go into `basicInformation`. */
export const LOCAL_FORM_PROPERTIES = ['customAnswers', 'customFields', 'formVersion', 'omittedFields', 'optionalFields', 'sectionStatus', 'shownSections', 'productWise'] as const;

/** The answer of a field in the draft: standard fields from their legacy property, custom ones from `customAnswers`. */
export function basicInfoValue(info: BasicInfoDraft, f: Pick<FormField, 'key' | 'custom'>): unknown {
  if (f.custom) return info.customAnswers?.[f.key];
  if (f.key === 'assessorSelfie') return info.assessorSelfie ? [info.assessorSelfie] : [];
  return valueAtPath(info, f.key);
}

const valueOfKey = (def: FormDefinition, info: BasicInfoDraft) => (key: string) => {
  const f = def.fields.find(x => x.key === key);
  return basicInfoValue(info, f ?? { key, custom: key.startsWith('cf_') });
};

export function isBasicInfoFieldShown(def: FormDefinition, info: BasicInfoDraft, f: FormField): boolean {
  return isFieldShown(f, valueOfKey(def, info));
}

/** The utilization above the capacity (Admin → Texts gives each app its own wording; this is the standard one). */
export const UTILIZATION_ABOVE_CAPACITY = 'The monthly utilization cannot be more than the monthly manufacturing capacity.';

/** A number typed in a value box ("1,200" counts as 1200); null when empty or not a number. */
function numberOf(v: unknown): number | null {
  if (v == null) return null;
  const text = String(v).replace(/,/g, '').trim();
  if (text === '') return null;
  const n = Number(text);
  return Number.isFinite(n) ? n : null;
}

/**
 * BasicInformation.isValid, driven by the definition: errors by field key (empty when valid).
 * 2026-12-03 (the user: "8 number cannot be more than 7"): the monthly utilization (question 8) cannot be more than the monthly
 * manufacturing capacity (question 7); both are in the capacity's unit.
 */
export function validateBasicInformation(def: FormDefinition, info: BasicInfoDraft, messages?: { utilizationAboveCapacity?: string }): Map<string, string> {
  const errors = validateForm(def, f => basicInfoValue(info, f));
  const value = valueOfKey(def, info);
  const capacity = numberOf(value('monthlyManufacturingCapacityValue'));
  const utilization = numberOf(value('monthlyUtilizationValue'));
  if (!errors.has('monthlyUtilizationValue') && capacity != null && utilization != null && utilization > capacity)
    errors.set('monthlyUtilizationValue', messages?.utilizationAboveCapacity || UTILIZATION_ABOVE_CAPACITY);
  // 2026-12-29: on a form with the details of each product, every product's own rules (the list says which product and why).
  if (isProductWise(def) && !errors.has(PRODUCTS_FIELD)) {
    const columns = productColumns(def);
    const rows = (value(PRODUCTS_FIELD) as Array<Record<string, unknown>> | null | undefined) ?? [];
    for (const row of rows) {
      const wrong = productErrors(columns, row, { required: REQUIRED, aboveCapacity: messages?.utilizationAboveCapacity || UTILIZATION_ABOVE_CAPACITY }).errors;
      if (wrong.size === 0) continue;
      errors.set(PRODUCTS_FIELD, [...wrong.values()][0]!);
      break;
    }
  }
  return errors;
}

/** A product or raw-material row against its (shown) columns, as RowInfoFragment checked it. */
export function rowErrors(columns: readonly FormField[], row: Record<string, unknown>): Map<string, string> {
  const errors = new Map<string, string>();
  for (const c of columns) {
    if (!isColumnAsked(c, row)) continue;
    const v = row[c.key];
    if (c.required && !isAnswered(v)) errors.set(c.key, 'Required');
    else if (typeof v === 'string' && hasEmoji(v)) errors.set(c.key, EMOJI_NOT_ALLOWED);
  }
  return errors;
}

/**
 * Proceed/Submit: records what the submit must carry with the answers (kept in the draft, so a queued submit sends
 * the same): the definition's version, the shown custom fields' answers, and which standard fields the Admin left
 * out or made optional.
 */
export function stampFormAnswers(def: FormDefinition, info: BasicInfoDraft, standardKeys: readonly string[]): void {
  info.formVersion = def.version;
  // Only the forms that list products (not the consultant app's).
  info.productWise = standardKeys.includes(PRODUCTS_FIELD) ? isProductWise(def) : undefined;
  if (info.productWise) {
    const draft = info as Record<string, unknown>;
    const rows = draft[PRODUCTS_FIELD];
    if (Array.isArray(rows)) draft[PRODUCTS_FIELD] = rows.map(r => tidyProduct(productColumns(def), r as Record<string, unknown>));
  }
  info.customFields = customFieldsPayload(def, info.customAnswers ?? {}, valueOfKey(def, info));
  info.omittedFields = hiddenStandardKeys(def, standardKeys);
  info.optionalFields = def.fields.filter(f => !f.custom && !f.required).map(f => f.key);
}

/** What travels next to `basicInformation`. */
export type BasicInfoFormAnswers = { customFields: Record<string, unknown>; formVersion: string; productWise?: boolean };

/** Empties the value at a property path (`energyManagement.solar.unit`): null, or an empty list. */
function emptyAtPath(obj: Record<string, unknown>, path: string) {
  const parts = path.split('.');
  let cur: Record<string, unknown> | null = obj;
  for (const part of parts.slice(0, -1)) {
    const next: unknown = cur?.[part];
    if (next == null || typeof next !== 'object') return;
    cur = next as Record<string, unknown>;
  }
  const last = parts[parts.length - 1]!;
  if (cur) cur[last] = Array.isArray(cur[last]) ? [] : null;
}

/**
 * The copy of the draft that goes into `basicInformation`: the app's own properties removed and the standard fields
 * the Admin disabled emptied (null, or an empty list), plus the `customFields`/`formVersion` to send next to it.
 */
export function basicInfoForSubmit<T extends BasicInfoDraft>(info: T): { basicInformation: T; form?: BasicInfoFormAnswers } {
  const copy = JSON.parse(JSON.stringify(info)) as Record<string, unknown>;
  for (const k of LOCAL_FORM_PROPERTIES) delete copy[k];
  for (const k of info.omittedFields ?? []) emptyAtPath(copy, k);
  return {
    basicInformation: copy as T,
    form: info.formVersion ? { customFields: info.customFields ?? {}, formVersion: info.formVersion, ...(info.productWise == null ? {} : { productWise: info.productWise }) } : undefined,
  };
}

/** `numbered: true` (site assessment form): the top-level fields are numbered 1, 2, … in the order given. */
export function numberedLabel(def: FormDefinition, f: FormField): string {
  if (!def.numbered) return f.label;
  const n = def.fields.indexOf(f) + 1;
  return n > 0 ? `${n}. ${f.label}` : f.label;
}
