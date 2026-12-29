import {
  basicInfoForSubmit,
  caseFormKey,
  isAboveCapacity,
  missingDetails,
  productColumns,
  productErrors,
  stampFormAnswers,
  tidyProduct,
  validateBasicInformation,
  type FormDefinition,
  type FormField,
} from '../src';

/** 2026-12-29: customers, capacity and utilisation asked of each product. */
const col = (key: string, label: string, type = 'text', more: Partial<FormField> = {}): FormField => ({ key, label, type, required: true, custom: false, section: 'basic', order: 1, ...more });
const columns = [
  col('productName', 'Name of Product manufactured'),
  col('exported', 'Whether Exported?', 'yesNo'),
  col('productPhoto', 'Product Photo', 'photo'),
  col('domesticCustomers', 'Key Domestic Customers'),
  col('internationalCustomers', 'Key International Customers', 'text', { when: { field: 'productDetailsList/exported', equals: 'Yes' } }),
  col('monthlyManufacturingCapacityUnits', 'Monthly manufacturing capacity (unit)', 'dropdown'),
  col('monthlyManufacturingCapacityValue', 'Monthly manufacturing capacity (value)', 'number'),
  col('monthlyUtilizationUnits', 'Monthly utilisation of the capacity (unit)', 'dropdown'),
  col('monthlyUtilizationValue', 'Monthly utilisation of the capacity (value)', 'number'),
];
const form = (productWise = true): FormDefinition => ({
  status: '1',
  form: 'msme.basicInfo',
  name: 'Basic Information',
  numbered: true,
  version: 'v1',
  updatedOn: null,
  productWise,
  sections: [{ key: 'basic', label: 'Basic Information', order: 1 }],
  fields: [col('productDetailsList', 'Products', 'list', { columns })],
});
const full = {
  id: 'p1',
  productName: 'Bolt',
  exported: 'Yes',
  productPhoto: { photoId: 'x' },
  domesticCustomers: '\u2022 Tata',
  internationalCustomers: '\u2022 Bosch',
  monthlyManufacturingCapacityUnits: 'Number',
  monthlyManufacturingCapacityValue: '2000',
  monthlyUtilizationUnits: 'Number',
  monthlyUtilizationValue: '1500',
};
const messages = { required: 'Required', aboveCapacity: 'Above' };
const KEYS = ['productDetailsList'];

describe('one product', () => {
  it('is complete, and asks the international customers only when it is exported', () => {
    expect(productErrors(columns, full, messages)).toEqual({ missing: [], errors: new Map() });
    expect(productErrors(columns, { ...full, internationalCustomers: null }, messages).missing.map(c => c.key)).toEqual(['internationalCustomers']);
    expect(productErrors(columns, { ...full, exported: 'No', internationalCustomers: null } as never, messages).errors.size).toBe(0);
  });

  it('keeps the utilisation in the unit of the capacity and drops the international customers when not exported', () => {
    const p = tidyProduct(columns, { ...full, exported: 'No', monthlyManufacturingCapacityUnits: 'Kg' });
    expect(p.monthlyUtilizationUnits).toBe('Kg');
    expect(p.internationalCustomers).toBeNull();
    expect(full.internationalCustomers).toBe('\u2022 Bosch');
  });

  it('never lets the utilisation be above the capacity of that product', () => {
    expect(isAboveCapacity({ monthlyManufacturingCapacityValue: '2000', monthlyUtilizationValue: '2000' })).toBe(false);
    expect(productErrors(columns, { ...full, monthlyUtilizationValue: '2001' }, messages).errors.get('monthlyUtilizationValue')).toBe('Above');
  });

  it('names what is missing, a unit and its value once', () => {
    const { missing } = productErrors(columns, { id: 'p', productName: 'Nut', exported: 'No' } as never, messages);
    expect(missingDetails(columns, missing)).toBe('Product Photo, Key Domestic Customers, Monthly manufacturing capacity, Monthly utilisation of the capacity');
  });
});

describe('the form', () => {
  it('cannot be submitted while a product is incomplete or above its capacity', () => {
    const errors = (rows: unknown[], def = form()) => validateBasicInformation(def, { productDetailsList: rows } as never, KEYS);
    expect(errors([full]).size).toBe(0);
    expect(errors([full, { ...full, domesticCustomers: '' }]).has('productDetailsList')).toBe(true);
    expect(errors([{ ...full, monthlyUtilizationValue: '9000' }]).has('productDetailsList')).toBe(true);
  });

  it('says with the answers which form was filled in', () => {
    const info = { productDetailsList: [{ ...full, exported: 'No' }] } as Record<string, unknown>;
    stampFormAnswers(form(), info as never, KEYS);
    expect(info.productWise).toBe(true);
    expect((info.productDetailsList as Array<Record<string, unknown>>)[0]!.internationalCustomers).toBeNull();
    const sent = basicInfoForSubmit(info as never);
    expect(sent.form).toMatchObject({ formVersion: 'v1', productWise: true });
    expect(sent.basicInformation).not.toHaveProperty('productWise');

    const old = { productDetailsList: [{ ...full }] } as Record<string, unknown>;
    stampFormAnswers(form(false), old as never, KEYS);
    expect(old.productWise).toBe(false);
  });

  it('keeps the form of a case under its unit and level', () => {
    expect(caseFormKey('msme.basicInfo', 'Z1', 'Silver')).toBe('msme.basicInfo@Z1|Silver');
    expect(caseFormKey('msme.basicInfo', null, 'Silver')).toBe('msme.basicInfo');
    expect(productColumns(form())).toHaveLength(9);
  });
});
