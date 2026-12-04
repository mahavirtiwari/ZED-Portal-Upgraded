import React from 'react';
import { ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { resetSpeechAvailabilityForTesting, setZedDeviceForTesting, StackNavigator, zedDevice, UiHost, type FormDefinition } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { ASSESSOR_BASIC_INFO, BUILT_IN_BASIC_INFO } from '../src/forms';
import { newBasicInformation, Status } from '../src/models';
import { bulletItems, bulletText, isUnitValuePair, pairTitle } from '../src/screens/BasicInfoScreens';
import { C } from '../src/ui/zed';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

/** The server's standard form (Admin → App Forms): labels without numbers, "(unit)" / "(value)" on the capacity questions. */
const SERVER_LABELS: Record<string, string> = {
  auditsConducted: 'Whether 3rd Party Financial Audits are conducted?',
  productDetailsList: 'Products',
  domesticCustomers: 'Key Domestic Customers',
  internationalCustomers: 'Key International Customers',
  rawMaterialImported: 'Whether Raw Material is imported?',
  rawMaterialsList: 'Raw Materials',
  monthlyManufacturingCapacityUnits: 'What is the unit monthly manufacturing capacity? (unit)',
  monthlyManufacturingCapacityValue: 'Monthly manufacturing capacity (value)',
  monthlyUtilizationUnits: 'What is the monthly utilization of the capacity against the manufacturing capacity? (unit)',
  monthlyUtilizationValue: 'Monthly utilization (value)',
  outsourcedProcesses: 'Processes Outsourced, if any',
  energySources: 'Energy Source(s) used',
};
const serverForm = (): FormDefinition => ({
  ...BUILT_IN_BASIC_INFO,
  status: '1',
  version: 'v7',
  numbered: true,
  fields: BUILT_IN_BASIC_INFO.fields.map(f => ({ ...f, label: SERVER_LABELS[f.key] ?? f.label, help: f.key === 'internationalCustomers' ? 'Asked when a product is exported.' : f.help })),
});

async function appWith(form?: FormDefinition) {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(loginAnswer(), SA_ID, ZED_ID);
  app.details!.saBasicInformation = newBasicInformation();
  if (form) await app.forms.refresh(ASSESSOR_BASIC_INFO, async () => form);
  return app;
}

function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'BasicInformation' }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const textOf = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && (x.type as unknown) === 'Text')[0]!;
  return Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '');
};
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.filter((c: unknown) => typeof c === 'string').join('') : String(n.props.children ?? '')));
const styleOf = (r: R, id: string) => JSON.stringify(byTestId(r, id)[0]!.props.style);

describe('Basic Info redesign (2026-12-02)', () => {
  beforeEach(() => {
    jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('pairs unit and value questions by their keys or labels, and only those', () => {
    const f = Object.fromEntries(serverForm().fields.map(x => [x.key, x]));
    expect(isUnitValuePair(f.monthlyManufacturingCapacityUnits!, f.monthlyManufacturingCapacityValue!)).toBe(true);
    expect(isUnitValuePair(f.monthlyUtilizationUnits!, f.monthlyUtilizationValue!)).toBe(true);
    expect(pairTitle(f.monthlyManufacturingCapacityUnits!, f.monthlyManufacturingCapacityValue!)).toBe('Monthly manufacturing capacity');
    expect(pairTitle(f.monthlyUtilizationUnits!, f.monthlyUtilizationValue!)).toBe('Monthly utilization');
    // The built-in form ("Enter Value"): the unit's question.
    const b = Object.fromEntries(BUILT_IN_BASIC_INFO.fields.map(x => [x.key, x]));
    expect(pairTitle(b.monthlyManufacturingCapacityUnits!, b.monthlyManufacturingCapacityValue!)).toBe('What is the unit monthly manufacturing capacity?');
    // Not a pair: other neighbours, or a unit with another question's value.
    expect(isUnitValuePair(f.monthlyManufacturingCapacityValue!, f.monthlyUtilizationUnits!)).toBe(false);
    expect(isUnitValuePair(f.monthlyManufacturingCapacityUnits!, f.monthlyUtilizationValue!)).toBe(false);
    const custom = (key: string, label: string, type: string) => ({ key, label, type, required: true, custom: true, section: 'basic', order: 1 });
    expect(isUnitValuePair(custom('c1', 'Water use (Unit)', 'dropdown'), custom('c2', 'Water use (Value)', 'number'))).toBe(true);
    expect(isUnitValuePair(custom('c1', 'Water use', 'dropdown'), custom('c2', 'Water use', 'number'))).toBe(false);
  });

  it('numbers only the visible questions, one card for each pair, sentence-case labels and help', async () => {
    const app = await appWith(serverForm());
    const r = render(app);
    // Hidden: international customers (no exported product) and raw materials (not imported).
    expect(textOf(r, 'audits-number')).toBe('1');
    expect(textOf(r, 'products-number')).toBe('2');
    expect(textOf(r, 'domestic-box-number')).toBe('3');
    expect(textOf(r, 'raw-imported-number')).toBe('4');
    expect(textOf(r, 'pair-monthlyManufacturingCapacityValue-number')).toBe('5');
    expect(textOf(r, 'pair-monthlyUtilizationValue-number')).toBe('6');
    expect(textOf(r, 'outsourced-box-number')).toBe('7');
    expect(textOf(r, 'energy-number')).toBe('8');
    expect(texts(r)).toEqual(expect.arrayContaining(['Whether 3rd Party Financial Audits are conducted?', 'Monthly manufacturing capacity', 'Monthly utilization', 'Value', 'Unit']));
    expect(texts(r)).not.toContain('WHETHER 3RD PARTY FINANCIAL AUDITS ARE CONDUCTED?');
    expect(byTestId(r, 'capacity-value')).toHaveLength(1);
    expect(byTestId(r, 'capacity-units-press')).toHaveLength(1);
    expect(textOf(r, 'basic-answered')).toBe('0 of 7 answered');

    // Importing raw materials shows its list as question 5; no gaps after it.
    await act(async () => handler(r, 'raw-imported-Yes').props.onPress());
    expect(textOf(r, 'raw-materials-number')).toBe('5');
    expect(textOf(r, 'pair-monthlyManufacturingCapacityValue-number')).toBe('6');
    expect(textOf(r, 'energy-number')).toBe('9');
    expect(textOf(r, 'basic-answered')).toBe('1 of 8 answered');
  });

  it('Yes/No is a segment switch, energy sources are tick-chips, lists have the filled Add button', async () => {
    const app = await appWith(serverForm());
    const r = render(app);
    expect(byTestId(r, 'audits-switch')).toHaveLength(1);
    await act(async () => handler(r, 'audits-No').props.onPress());
    expect(app.details!.saBasicInformation!.auditsConducted).toBe('No');
    expect(styleOf(r, 'audits-No')).toContain(C.primary);
    expect(styleOf(r, 'audits-Yes')).not.toContain(C.primary);

    await act(async () => handler(r, 'energy-Solar').props.onPress());
    expect(app.details!.saBasicInformation!.energySources).toEqual(['Solar']);
    expect(byTestId(r, 'energy-Solar')[0]!.props.accessibilityState).toEqual({ checked: true });

    expect(styleOf(r, 'products-add')).toContain(C.primaryDark);
    expect(texts(r)).toContain('Add product');
  });

  it('the sticky bar: Submit shows the errors on their cards; Save draft keeps it COMPLETED on the phone', async () => {
    const app = await appWith(serverForm());
    const r = render(app);
    expect(byTestId(r, 'basic-bar')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['Save draft', 'Submit']));
    await act(async () => handler(r, 'basic-submit').props.onPress());
    expect(styleOf(r, 'card-auditsConducted')).toContain(C.danger);
    expect(styleOf(r, 'card-monthlyManufacturingCapacityUnits')).toContain(C.danger);
    expect(styleOf(r, 'card-outsourcedProcesses')).not.toContain(C.danger);

    Object.assign(app.details!.saBasicInformation!, {
      auditsConducted: 'Yes',
      productDetailsList: [
        {
          id: 'p1', productName: 'Bolt', exported: 'No',
          productPhoto: { photoId: 'ph1', photoPath: '/files/ph1.jpg', timeStamp: 't', latitude: '1', longitude: '2' },
          productDescriptionPhoto: { photoId: 'ph2', photoPath: '/files/ph2.jpg', timeStamp: 't', latitude: '1', longitude: '2' },
        } as never,
      ],
      domesticCustomers: 'Acme',
      rawMaterialImported: 'No',
      monthlyManufacturingCapacityUnits: 'Number',
      monthlyManufacturingCapacityValue: '500',
      monthlyUtilizationUnits: 'Number',
      monthlyUtilizationValue: '400',
      energySources: ['Electricity'],
    });
    await act(async () => handler(r, 'basic-save').props.onPress());
    await act(async () => undefined);
    const errorCards = r.root.findAll(n => typeof n.props.testID === 'string' && n.props.testID.startsWith('card-') && JSON.stringify(n.props.style).includes(C.danger)).map(n => n.props.testID);
    expect(errorCards).toEqual([]);
    expect(app.details!.saBasicInformation!.status).toBe(Status.COMPLETED);
    // Both answers of a pair stay separate fields.
    expect(app.details!.saBasicInformation!.monthlyManufacturingCapacityUnits).toBe('Number');
    expect(app.details!.saBasicInformation!.monthlyManufacturingCapacityValue).toBe('500');
  });
  it('keeps customers as points of up to 100 characters, with Add more, remove and a mic on each (2026-12-04)', async () => {
    expect(bulletItems('Tata, Mahindra')).toEqual(['Tata, Mahindra']);
    expect(bulletItems('• Tata\r\n• Mahindra\n')).toEqual(['Tata', 'Mahindra']);
    expect(bulletText(['Tata', ' ', 'Mahindra '])).toBe('• Tata\n• Mahindra');

    try {
      const app = await appWith(serverForm());
      resetSpeechAvailabilityForTesting();
      setZedDeviceForTesting({ isSpeechAvailable: () => true, recognizeSpeech: async () => 'bajaj auto' } as never);
      const r = render(app);
      const box = (id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onChangeText === 'function')[0]!;
      expect(box('domestic-item-0').props.maxLength).toBe(100);
      // Only one point: nothing to remove yet; Add more waits for it.
      expect(byTestId(r, 'domestic-remove-0')).toHaveLength(0);
      act(() => box('domestic-item-0').props.onChangeText('Tata Motors'));
      await act(async () => handler(r, 'domestic-add').props.onPress());
      act(() => box('domestic-item-1').props.onChangeText('Mahindra'));
      expect(app.details!.saBasicInformation!.domesticCustomers).toBe('• Tata Motors\n• Mahindra');
      expect(texts(r)).toEqual(expect.arrayContaining(['11/100', '8/100']));

      // The mic of the second point adds the words heard to that point.
      const mic = r.root.findAll(n => n.props.testID === 'domestic-item-1-voice' && typeof n.props.onPress === 'function');
      expect(mic).toHaveLength(1);
      await act(async () => mic[0]!.props.onPress());
      expect(app.details!.saBasicInformation!.domesticCustomers).toBe('• Tata Motors\n• Mahindra bajaj auto');

      await act(async () => handler(r, 'domestic-remove-0').props.onPress());
      expect(app.details!.saBasicInformation!.domesticCustomers).toBe('• Mahindra bajaj auto');
    } finally {
      setZedDeviceForTesting(null);
      resetSpeechAvailabilityForTesting();
    }
  });

  it('has the mic in plain text boxes too, as the product name (2026-12-04)', async () => {
    try {
      const app = await appWith(serverForm());
      resetSpeechAvailabilityForTesting();
      const d = zedDevice();
      setZedDeviceForTesting(Object.assign(Object.create(Object.getPrototypeOf(d)), d, { isSpeechAvailable: () => true, recognizeSpeech: async () => 'x' }));
      const r = render(app);
      await act(async () => handler(r, 'products-add').props.onPress());
      expect(r.root.findAll(n => n.props.testID === 'product-name-voice' && typeof n.props.onPress === 'function')).toHaveLength(1);
    } finally {
      setZedDeviceForTesting(null);
      resetSpeechAvailabilityForTesting();
    }
  });
});
