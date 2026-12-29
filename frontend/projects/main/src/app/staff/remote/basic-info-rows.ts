import { text } from '../assessment/assessment-shared';
import { ProductBlock, ProductLine, detailLines } from '../case-overview/product-blocks';
import { BasicField, RemoteDetails, Row } from './remote.api';

/**
 * 2026-12-01 (the owner, option A): the remote page's Basic Info tab as one comparison table: the question as Admin → App
 * Forms words it, the unit's answer (desktop), the remote answer, whether they match, and the action. Rows follow the
 * API's basicFields (the unit's Basic Information form); grouped Photos, Products, Business details in the form's order.
 */
export type BasicGroup = 'photos' | 'products' | 'business';

/** same / differs: both answered; capture: the remote answer is still to be captured; valid / notValid / notChecked: photos and products. */
export type BasicStatus = 'same' | 'differs' | 'captured' | 'capture' | 'valid' | 'notValid' | 'notChecked' | 'none';

export type BasicFilter = 'all' | 'capture' | 'differs';

export interface BasicRow {
  no: number;
  group: BasicGroup;
  field: BasicField;
  /** Product rows: the product and its place in the list. */
  product?: Row;
  productIndex?: number;
  /** 2026-12-29: a detail of the product (its customers, capacity or utilisation), on a case whose form asks them of each product. */
  block?: ProductBlock;
  line?: ProductLine;
  status: BasicStatus;
}

export const SELFIE = 'representativeSelfie', SITE_EXTERIOR = 'siteExteriorPhotos', PRODUCTS = 'productDetailsList',
  RAW_IMPORTED = 'rawMaterialImported', RAW_MATERIALS = 'rawMaterialsList';

/** The key of a product's detail row. */
export const PRODUCT_LINE = 'productLine';

function lineStatus(l: ProductLine): BasicStatus {
  const [da, sa] = [(l.da ?? '').trim(), (l.sa ?? '').trim()];
  if (!sa) return 'capture';
  return !da ? 'captured' : da.toLowerCase() === sa.toLowerCase() ? 'same' : 'differs';
}

const MULTI = ['checkboxes', 'multiselect'];

/** The page before the API sent basicFields: the standard form as the catalogue words it. */
export const DEFAULT_BASIC_FIELDS: BasicField[] = [
  { key: SELFIE, label: 'Representative Selfie', type: 'photo', editable: false },
  { key: SITE_EXTERIOR, label: 'Site Exterior Photos', type: 'photo', editable: false },
  { key: 'auditsConducted', label: 'Whether 3rd Party Financial Audits are conducted?', type: 'yesno', da: 'AuditsConducted', sa: 'SaAuditsConducted', editable: true },
  { key: PRODUCTS, label: 'Products', type: 'rows', editable: false },
  { key: 'domesticCustomers', label: 'Key Domestic Customers', type: 'text', da: 'DomesticCustomers', sa: 'SaDomesticCustomers', editable: true },
  { key: 'internationalCustomers', label: 'Key International Customers', type: 'text', da: 'InternationalCustomers', sa: 'SaInternationalCustomers', editable: true },
  { key: RAW_IMPORTED, label: 'Whether Raw Material is imported?', type: 'yesno', da: 'RawMaterialImported', sa: 'SaRawMaterialImported', editable: false },
  { key: 'monthlyManufacturingCapacityUnits', label: 'What is the unit monthly manufacturing capacity? (unit)', type: 'dropdown', options: ['Metric Ton', 'Litre', 'Meter', 'Number'], da: 'ManufacturingCapacityUnits', sa: 'SaManufacturingCapacityUnits', editable: true },
  { key: 'monthlyManufacturingCapacityValue', label: 'Monthly manufacturing capacity (value)', type: 'number', da: 'ManufacturingCapacityValue', sa: 'SaManufacturingCapacityValue', editable: true },
  { key: 'monthlyUtilizationUnits', label: 'What is the monthly utilization of the capacity against the manufacturing capacity? (unit)', type: 'dropdown', options: ['Metric Ton', 'Litre', 'Meter', 'Number'], da: 'MonthlyUtilizationUnits', sa: 'SaMonthlyUtilizationUnits', editable: true },
  { key: 'monthlyUtilizationValue', label: 'Monthly utilization (value)', type: 'number', da: 'MonthlyUtilizationValue', sa: 'SaMonthlyUtilizationValue', editable: true },
  { key: 'outsourcedProcesses', label: 'Processes Outsourced, if any', type: 'text', da: 'OutsourcedProcesses', sa: 'SaOutsourcedProcesses', editable: true },
  { key: 'energySources', label: 'Energy Source(s) used', type: 'checkboxes', options: ['Electricity', 'Petrol', 'Diesel', 'Coal', 'Solar', 'Wood', 'Natural Gas', 'Other'], da: 'EnergySources', sa: 'SaEnergySources', editable: true },
];

export function isMulti(field: BasicField): boolean {
  return MULTI.includes(field.type);
}

/** The items of a several-answers value ("Electricity,Diesel"). */
export function items(value: string): string[] {
  return value.split(',').map((x) => x.trim()).filter((x) => x.length > 0);
}

/** An answer as the table shows it (several answers joined with ", "). */
export function shown(field: BasicField, value: string): string {
  return isMulti(field) ? items(value).join(', ') : value.trim();
}

function same(field: BasicField, a: string, b: string): boolean {
  const norm = (v: string) => (isMulti(field) ? items(v).map((x) => x.toLowerCase()).sort().join(',') : v.trim().toLowerCase());
  return norm(a) === norm(b);
}

function verified(value: string): BasicStatus {
  return value === 'Yes' ? 'valid' : value === 'No' ? 'notValid' : 'notChecked';
}

/** The match of a one-answer row. */
export function answerStatus(field: BasicField, msme: Row): BasicStatus {
  const da = field.da ? text(msme, field.da) : '';
  const sa = field.sa ? text(msme, field.sa) : '';
  if (!sa.trim()) return field.editable ? 'capture' : 'none';
  if (!da.trim()) return 'captured';
  return same(field, da, sa) ? 'same' : 'differs';
}

/** A row asked only for another answer ("Asked when a product is exported") is left out when that answer is not given and neither side answered it. */
function applies(field: BasicField, fields: BasicField[], d: RemoteDetails): boolean {
  if (!field.whenField) return true;
  if ((field.da && text(d.msme, field.da).trim()) || (field.sa && text(d.msme, field.sa).trim())) return true;
  const [parent, column] = field.whenField.split('/');
  if (parent === PRODUCTS && column) return d.products.some((p) => text(p, column.charAt(0).toUpperCase() + column.slice(1)) === field.whenEquals);
  if (parent === RAW_IMPORTED && field.key === RAW_MATERIALS) return text(d.msme, 'RawMaterialImported') === field.whenEquals || d.rawMaterials.length > 0;
  const p = fields.find((f) => f.key === parent);
  return !p?.da || text(d.msme, p.da) === field.whenEquals;
}

/** The rows of the table, numbered 1..n, Photos then Products then Business details. */
export function basicRows(d: RemoteDetails | null): BasicRow[] {
  if (!d) return [];
  const fields = d.basicFields?.length ? d.basicFields : DEFAULT_BASIC_FIELDS;
  const hasImported = fields.some((f) => f.key === RAW_IMPORTED);
  const photos: BasicRow[] = [], products: BasicRow[] = [], business: BasicRow[] = [];
  for (const f of fields) {
    if (!applies(f, fields, d)) continue;
    if (f.key === SELFIE) photos.push({ no: 0, group: 'photos', field: f, status: d.selfies.length ? 'captured' : 'none' });
    else if (f.key === SITE_EXTERIOR) photos.push({ no: 0, group: 'photos', field: f, status: verified(text(d.msme, 'IsSaVerified')) });
    else if (f.type === 'photo') continue;
    else if (f.key === PRODUCTS)
      d.products.forEach((p, i) => {
        products.push({ no: 0, group: 'products', field: f, product: p, productIndex: i, status: verified(text(p, 'IsSaVerified')) });
        const id = Number(text(p, 'Id'));
        const block = d.productDetails?.blocks.find((b) => b.da?.id === id || (b.sa?.source === 'da' && b.sa.id === id));
        for (const line of block ? detailLines(block) : [])
          products.push({ no: 0, group: 'products', field: { ...f, key: PRODUCT_LINE, label: line.label }, product: p, productIndex: i, block, line, status: lineStatus(line) });
      });
    // The raw materials are listed under "Whether Raw Material is imported?" when the form asks both.
    else if (f.key === RAW_MATERIALS) { if (!hasImported) business.push({ no: 0, group: 'business', field: f, status: 'none' }); }
    else business.push({ no: 0, group: 'business', field: f, status: answerStatus(f, d.msme) });
  }
  return [...photos, ...products, ...business].map((r, i) => ({ ...r, no: i + 1 }));
}

/** Rows a filter chip keeps. */
export function filtered(rows: BasicRow[], filter: BasicFilter): BasicRow[] {
  if (filter === 'capture') return rows.filter((r) => r.status === 'capture' || r.status === 'notChecked');
  if (filter === 'differs') return rows.filter((r) => r.status === 'differs' || r.status === 'notValid');
  return rows;
}
