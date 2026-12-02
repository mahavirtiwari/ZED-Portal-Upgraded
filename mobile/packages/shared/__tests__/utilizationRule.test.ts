import { UTILIZATION_ABOVE_CAPACITY, validateBasicInformation, type BasicInfoDraft } from '../src/forms/basicInfoForm';
import type { FormDefinition } from '../src/forms/appForms';

/** 2026-12-03 (the user: "8 number cannot be more than 7"): the monthly utilization is at most the monthly capacity. */
const def: FormDefinition = {
  status: '1',
  form: 'assessor.basicInfo',
  name: 'Basic Info',
  numbered: true,
  sections: [],
  fields: [
    { key: 'monthlyManufacturingCapacityUnits', label: 'Capacity unit', type: 'dropdown', required: true, custom: false, order: 70 },
    { key: 'monthlyManufacturingCapacityValue', label: 'Capacity', type: 'number', required: true, custom: false, order: 80 },
    { key: 'monthlyUtilizationUnits', label: 'Utilization unit', type: 'dropdown', required: true, custom: false, order: 90 },
    { key: 'monthlyUtilizationValue', label: 'Utilization', type: 'number', required: true, custom: false, order: 100 },
  ],
} as unknown as FormDefinition;

const info = (capacity: string, utilization: string): BasicInfoDraft => ({
  monthlyManufacturingCapacityUnits: 'Meter',
  monthlyManufacturingCapacityValue: capacity,
  monthlyUtilizationUnits: 'Meter',
  monthlyUtilizationValue: utilization,
}) as BasicInfoDraft;

describe('monthly utilization against the capacity', () => {
  it('refuses a utilization above the capacity', () => {
    expect(validateBasicInformation(def, info('555', '8996')).get('monthlyUtilizationValue')).toBe(UTILIZATION_ABOVE_CAPACITY);
  });

  it('accepts a utilization up to the capacity', () => {
    expect(validateBasicInformation(def, info('555', '555')).size).toBe(0);
    expect(validateBasicInformation(def, info('1,200', '900')).size).toBe(0);
  });

  it('uses the wording the app passes (Admin → Texts)', () => {
    expect(validateBasicInformation(def, info('10', '11'), { utilizationAboveCapacity: 'Too high' }).get('monthlyUtilizationValue')).toBe('Too high');
  });

  it('leaves an empty answer to the required rule', () => {
    expect(validateBasicInformation(def, info('', '11')).get('monthlyUtilizationValue')).toBeUndefined();
  });
});
