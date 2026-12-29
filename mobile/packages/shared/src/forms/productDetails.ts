import { checkAnswer, isAnswered, isColumnAsked, type FormDefinition, type FormField } from './appForms';
import { isUnitValuePair, pairTitle, plainFieldLabel } from './basicInfoPoints';
import { EMOJI_NOT_ALLOWED, hasEmoji } from './noEmoji';

/**
 * 2026-12-29 (the user approved design-mockups/product-details-design.html): the customers, the monthly capacity and its
 * utilisation are asked of every product (columns of `productDetailsList`) instead of once for the unit. The server says so with
 * `productWise` in the case's own definition; a case paid before keeps the form before it.
 */
export const PRODUCTS_FIELD = 'productDetailsList';

/** The details of one product, sent with its name, "exported" and photos. */
export type ProductAnswers = {
  domesticCustomers?: string | null;
  internationalCustomers?: string | null;
  monthlyManufacturingCapacityUnits?: string | null;
  monthlyManufacturingCapacityValue?: string | null;
  monthlyUtilizationUnits?: string | null;
  monthlyUtilizationValue?: string | null;
};

type ProductRow = ProductAnswers & { exported?: string | null };

/** The bands of a product's page, each with its columns in the form's order. */
export type ProductBand = 'product' | 'customers' | 'capacity';
const CUSTOMERS = ['domesticCustomers', 'internationalCustomers'];
const CAPACITY = ['monthlyManufacturingCapacityUnits', 'monthlyManufacturingCapacityValue', 'monthlyUtilizationUnits', 'monthlyUtilizationValue'];
export const productBand = (c: FormField): ProductBand => (CUSTOMERS.includes(c.key) ? 'customers' : CAPACITY.includes(c.key) ? 'capacity' : 'product');

export const isProductWise = (def: FormDefinition) => def.productWise === true;

/** The columns of the products on the form (none when the Admin switched the products off). */
export const productColumns = (def: FormDefinition): FormField[] => def.fields.find(f => f.key === PRODUCTS_FIELD)?.columns ?? [];

/** The case's own definition is kept under this key ({@link AppForms.get}); without a case, the form for every unit. */
export const caseFormKey = (form: string, zedId: string | null | undefined, certificationType: string | null | undefined): string =>
  zedId && certificationType ? `${form}@${zedId}|${certificationType}` : form;

/**
 * A product as it is kept and sent: the utilisation in the capacity's unit, and no international customers when it is not
 * exported. Works on a copy.
 */
export function tidyProduct<T extends ProductRow>(columns: readonly FormField[], product: T): T {
  const p = { ...product };
  if (columns.some(c => c.key === 'monthlyUtilizationUnits') && isAnswered(p.monthlyManufacturingCapacityUnits)) p.monthlyUtilizationUnits = p.monthlyManufacturingCapacityUnits;
  const international = columns.find(c => c.key === 'internationalCustomers');
  if (international && !isColumnAsked(international, p)) p.internationalCustomers = null;
  return p;
}

const numberOf = (v: unknown): number | null => {
  const text = v == null ? '' : String(v).replace(/,/g, '').trim();
  const n = Number(text);
  return text !== '' && Number.isFinite(n) ? n : null;
};

/** The product's utilisation is above its own capacity. */
export function isAboveCapacity(product: ProductAnswers): boolean {
  const capacity = numberOf(product.monthlyManufacturingCapacityValue);
  const used = numberOf(product.monthlyUtilizationValue);
  return capacity != null && used != null && used > capacity;
}

export type ProductMessages = {
  /** The marker of a missing answer (the label turns red). */
  required: string;
  /** "… cannot be more than the capacity (2000 Number)." */
  aboveCapacity: string;
};

/** What is missing or wrong in one product, by column key; the details not asked of it are left out. */
export function productErrors(columns: readonly FormField[], product: ProductRow, messages: ProductMessages): { missing: FormField[]; errors: Map<string, string> } {
  const row = tidyProduct(columns, product) as Record<string, unknown>;
  const missing: FormField[] = [];
  const errors = new Map<string, string>();
  for (const c of columns) {
    if (!isColumnAsked(c, row)) continue;
    const v = row[c.key];
    if (!isAnswered(v)) {
      if (c.required) {
        missing.push(c);
        errors.set(c.key, messages.required);
      }
      continue;
    }
    const wrong = typeof v === 'string' && hasEmoji(v) ? EMOJI_NOT_ALLOWED : c.type === 'photo' ? null : checkAnswer(c, v);
    if (wrong) errors.set(c.key, wrong);
  }
  if (!errors.has('monthlyUtilizationValue') && columns.some(c => c.key === 'monthlyUtilizationValue') && isAboveCapacity(row)) errors.set('monthlyUtilizationValue', messages.aboveCapacity);
  return { missing, errors };
}

/** The names of the missing details, a unit and its value once ("Key Domestic Customers, Monthly manufacturing capacity"). */
export function missingDetails(columns: readonly FormField[], missing: readonly FormField[]): string {
  const names = missing.map(f => {
    const i = columns.indexOf(f);
    const [before, after] = [columns[i - 1], columns[i + 1]];
    if (after && isUnitValuePair(f, after)) return pairTitle(f, after);
    if (before && isUnitValuePair(before, f)) return pairTitle(before, f);
    return plainFieldLabel(f.label);
  });
  return [...new Set(names)].join(', ');
}
