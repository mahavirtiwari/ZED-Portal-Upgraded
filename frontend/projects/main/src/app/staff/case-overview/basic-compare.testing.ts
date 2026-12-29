import { HttpTestingController } from '@angular/common/http/testing';
import { BasicField, BasicInfo, MSME_FORM, SA_FORM } from './basic-compare';
import { ProductBlock } from './product-blocks';

/** Specs only: both apps' Basic Information forms as the catalogue builds them (backend Zed.Core/Forms/AppFormCatalogue.cs). */
const f = (key: string, label: string, type: string, extra: Partial<BasicField> = {}): BasicField => ({ key, label, type, custom: false, when: null, columns: null, ...extra });

function unitQuestions(description: string): BasicField[] {
  return [
    f('auditsConducted', 'Whether 3rd Party Financial Audits are conducted?', 'yesno'),
    f('productDetailsList', 'Products', 'rows', {
      columns: [f('productName', 'Name of Product manufactured', 'text'), f('exported', 'Whether Exported?', 'yesno'),
        f('productPhoto', 'Product Photo', 'photo'), f('productDescriptionPhoto', description, 'photo')],
    }),
    f('domesticCustomers', 'Key Domestic Customers', 'text'),
    f('internationalCustomers', 'Key International Customers', 'text', { when: { field: 'productDetailsList/exported', equalsValue: 'Yes' } }),
    f('rawMaterialImported', 'Whether Raw Material is imported?', 'yesno'),
    f('rawMaterialsList', 'Raw Materials', 'rows', {
      when: { field: 'rawMaterialImported', equalsValue: 'Yes' },
      columns: [f('rawMaterialName', 'Name of Raw Material', 'text'), f('rawMaterialPercentage', '% of raw material imported', 'number'), f('countryName', 'Name of Country', 'multiselect')],
    }),
    f('monthlyManufacturingCapacityUnits', 'What is the unit monthly manufacturing capacity? (unit)', 'dropdown'),
    f('monthlyManufacturingCapacityValue', 'Monthly manufacturing capacity (value)', 'number'),
    f('monthlyUtilizationUnits', 'What is the monthly utilization of the capacity against the manufacturing capacity? (unit)', 'dropdown'),
    f('monthlyUtilizationValue', 'Monthly utilization (value)', 'number'),
    f('outsourcedProcesses', 'Processes Outsourced, if any', 'text'),
    f('energySources', 'Energy Source(s) used', 'checkboxes'),
  ];
}

export const BASIC_INFO: BasicInfo = {
  forms: [
    { form: MSME_FORM, name: 'Basic Information', app: 'MSME app / Bronze surveillance app', section: 'Basic Information',
      fields: [f('siteExteriorPhotos', 'Site Exterior Photos (max. 2 photos)', 'photo'), ...unitQuestions('Product Label/Description Photo')] },
    { form: SA_FORM, name: 'Basic Information', app: 'Site assessment app', section: 'Basic Information', fields: unitQuestions('Product Description Photo') },
  ],
  values: {},
};

/** 2026-12-29: two products of a new application: the first exported and seen at the site, the second not captured there. */
export const PRODUCT_BLOCKS: ProductBlock[] = [
  { no: 1, name: 'Gear housing', da: { id: 11, source: 'da', values: { exported: 'Yes', productPhoto: 'a.jpg' } },
    sa: { id: 21, source: 'sa', values: { exported: 'Yes', monthlyManufacturingCapacityUnits: 'Number', monthlyManufacturingCapacityValue: '400', domesticCustomers: '\u2022 Tata' } },
    lines: [
      { key: 'exported', label: 'Whether Exported?', da: 'Yes', sa: 'Yes', daAsked: true, saAsked: true },
      { key: 'photos', label: 'Photos', da: 'Product Photo', sa: 'Product Photo', daAsked: true, saAsked: true },
      { key: 'domesticCustomers', label: 'Key Domestic Customers', da: '\u2022 Tata\n\u2022 Mahindra', sa: '\u2022 Tata', daAsked: true, saAsked: true },
      { key: 'internationalCustomers', label: 'Key International Customers', da: '\u2022 Bosch', sa: '', daAsked: true, saAsked: true },
      { key: 'capacity', label: 'Monthly manufacturing capacity', da: '500 Metric Ton', sa: '400 Number', daAsked: true, saAsked: true },
      { key: 'utilization', label: 'Monthly utilisation of the capacity', da: '350 Metric Ton', sa: '300 Number', daAsked: true, saAsked: true },
    ] },
  { no: 2, name: 'Pump cover', da: { id: 12, source: 'da', values: { exported: 'No' } }, sa: null,
    lines: [
      { key: 'exported', label: 'Whether Exported?', da: 'No', sa: null, daAsked: true, saAsked: true },
      { key: 'capacity', label: 'Monthly manufacturing capacity', da: '2000 Number', sa: null, daAsked: true, saAsked: true },
    ] },
];

/** Answers the pages' basic-info request(s). */
export function flushBasicInfo(http: HttpTestingController, info: BasicInfo = BASIC_INFO): void {
  for (const r of http.match((q) => q.url.endsWith('/basic-info'))) r.flush(info);
}
