import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { BULLET_ITEMS, REQUIRED, StackNavigator, UiHost, type FormDefinition } from '@zed/shared';
import { SCREENS } from '../App';
import { BUILT_IN_BASIC_INFO, validateBasicInformation } from '../src/forms';
import { AppDrawerHost } from '../src/app/AppDrawer';
import { MsmeAppProvider } from '../src/app/context';
import type { MsmeApp } from '../src/app/MsmeApp';
import { certificationDetailsOf, newBasicInformation, type BasicInformation } from '../src/models';
import { submitBasicInformation } from '../src/sync/submissions';
import { FakeServer, makeApp } from './helpers/harness';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';
import { memoryDb } from './helpers/sqljs';

/** 2026-12-20 (the user approved design-mockups/msme-app-basic-info-design.html): Basic Information entered the ZED SA way. */

jest.useFakeTimers();
jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;

async function signedInApp(server = new FakeServer()) {
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  return { app, server };
}

/** A new draft of Bronze (the fixture's own answers taken away). */
function draft(app: MsmeApp): BasicInformation {
  const details = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
  details.basicInformation = newBasicInformation();
  return details.basicInformation;
}

async function render(app: MsmeApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name: 'BasicInformation', params: { certificationType: 'Bronze' } }} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  await act(async () => {
    for (let i = 0; i < 10; i++) await Promise.resolve();
  });
  return r;
}

const host = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const pressable = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onPress === 'function')[0];
  if (!n) throw new Error('no pressable ' + id);
  return n;
};
const press = (r: R, id: string) => act(() => void pressable(r, id).props.onPress());
const type = (r: R, id: string, text: string) =>
  act(() => {
    const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onChangeText === 'function')[0];
    if (!n) throw new Error('no input ' + id);
    n.props.onChangeText(text);
  });
const textOf = (r: R, id: string) => {
  const n = host(r, id)[0];
  const c = n?.props.children;
  return Array.isArray(c) ? c.join('') : String(c ?? '');
};

describe('customers and outsourced processes as points (ZED SA BulletList)', () => {
  it('one box per point, + Add more (not while a point is empty), ✕ remove; kept as "• point" lines', async () => {
    const { app } = await signedInApp();
    const b = draft(app);
    const r = await render(app);
    // One empty point; Add more is off until it is typed in.
    expect(host(r, 'domestic-item-0')).toHaveLength(1);
    expect(pressable(r, 'domestic-add').props.disabled).toBe(true);
    expect(host(r, 'domestic-remove-0')).toHaveLength(0);

    await type(r, 'domestic-item-0', 'Tata Motors');
    expect(b.domesticCustomers).toBe('\u2022 Tata Motors');
    expect(pressable(r, 'domestic-add').props.disabled).toBe(false);
    await press(r, 'domestic-add');
    expect(host(r, 'domestic-item-1')).toHaveLength(1);
    expect(pressable(r, 'domestic-add').props.disabled).toBe(true);
    await type(r, 'domestic-item-1', 'Mahindra\n& Mahindra');
    expect(b.domesticCustomers).toBe('\u2022 Tata Motors\n\u2022 Mahindra & Mahindra');

    // The counter and 100 characters a point.
    expect(r.root.findAll(n => n.props.testID === 'domestic-item-1' && n.props.maxLength === 100).length).toBeGreaterThan(0);
    expect(r.root.findAll(n => (n.type as unknown) === 'Text' && n.props.children === '11/100')).toHaveLength(1);

    await press(r, 'domestic-remove-0');
    expect(b.domesticCustomers).toBe('\u2022 Mahindra & Mahindra');
    expect(host(r, 'domestic-remove-0')).toHaveLength(0);

    // Outsourced processes (not required) are points too.
    await type(r, 'outsourced-item-0', 'Painting');
    expect(b.outsourcedProcesses).toBe('\u2022 Painting');
  });

  it('at most 15 points; an older one-line answer opens as points, long ones split as ZED SA does', async () => {
    const { app } = await signedInApp();
    const b = draft(app);
    b.domesticCustomers = 'Tata, Mahindra';
    b.outsourcedProcesses = Array.from({ length: 30 }, (_, i) => `Process number ${i + 1}`).join(', ');
    const r = await render(app);
    expect(host(r, 'domestic-item-0')).toHaveLength(1);
    expect(host(r, 'domestic-item-1')).toHaveLength(0);
    expect(r.root.findAll(n => n.props.testID === 'domestic-item-0' && typeof n.props.onChangeText === 'function')[0]!.props.value).toBe('Tata, Mahindra');
    // Not changed until the unit edits it.
    expect(b.domesticCustomers).toBe('Tata, Mahindra');
    const outsourced = r.root.findAll(n => typeof n.props.testID === 'string' && /^outsourced-item-\d+$/.test(n.props.testID) && typeof n.props.onChangeText === 'function');
    expect(outsourced.length).toBeGreaterThan(1);
    expect(outsourced.every(n => String(n.props.value).length <= 100)).toBe(true);

    for (let i = 1; i < BULLET_ITEMS; i++) {
      await press(r, 'domestic-add');
      await type(r, `domestic-item-${i}`, `Customer ${i}`);
    }
    expect(host(r, `domestic-item-${BULLET_ITEMS - 1}`)).toHaveLength(1);
    expect(pressable(r, 'domestic-add').props.disabled).toBe(true);
    expect(b.domesticCustomers!.split('\n')).toHaveLength(BULLET_ITEMS);
  });

  it('sends the points in the same key as before', async () => {
    const { app, server } = await signedInApp();
    const b = draft(app);
    const r = await render(app);
    await type(r, 'domestic-item-0', 'Tata');
    await press(r, 'domestic-add');
    await type(r, 'domestic-item-1', 'Bajaj');
    const res = await submitBasicInformation(app, 'Bronze', b);
    expect(res.status).toBe('1');
    const basic = server.last('SubmitBasicInformation')!.json!.basicInformation as Record<string, unknown>;
    expect(basic.domesticCustomers).toBe('\u2022 Tata\n\u2022 Bajaj');
  });
});

describe('numbered cards, section band, Yes/No buttons, unit and value, tick chips', () => {
  it('numbers the questions in screen order and shows the section progress', async () => {
    const { app } = await signedInApp();
    const b = draft(app);
    const r = await render(app);
    // Built-in form: photos 1, audits 2, products 3, domestic 4, raw imported 5, capacity 6, utilization 7, outsourced 8, energy 9.
    expect(textOf(r, 'audits-box-number')).toBe('2');
    expect(textOf(r, 'domestic-box-number')).toBe('4');
    expect(textOf(r, 'raw-imported-box-number')).toBe('5');
    expect(textOf(r, 'pair-monthlyManufacturingCapacityValue-number')).toBe('6');
    expect(textOf(r, 'pair-monthlyUtilizationValue-number')).toBe('7');
    expect(textOf(r, 'energy-box-number')).toBe('9');
    // 8 required questions (outsourced processes is optional), none answered yet.
    expect(textOf(r, 'band-basic-progress')).toBe('0 of 8');

    await press(r, 'audits-Yes');
    expect(b.auditsConducted).toBe('Yes');
    expect(pressable(r, 'audits-Yes').props.accessibilityState).toEqual({ selected: true });
    expect(pressable(r, 'audits-No').props.accessibilityState).toEqual({ selected: false });
    expect(textOf(r, 'band-basic-progress')).toBe('1 of 8');

    // Raw material imported = Yes shows the raw materials as question 6; the numbers after it move on.
    await press(r, 'raw-imported-Yes');
    expect(host(r, 'raw-materials')).toHaveLength(1);
    expect(textOf(r, 'pair-monthlyManufacturingCapacityValue-number')).toBe('7');
  });

  it('capacity: value and unit in one card; the utilization unit follows it and is locked', async () => {
    const { app } = await signedInApp();
    const b = draft(app);
    const r = await render(app);
    const card = r.root.findAll(n => n.props.testID === 'card-monthlyManufacturingCapacityUnits' && typeof n.type === 'string')[0]!;
    expect(card.findAll(n => n.props.testID === 'capacity-value' && typeof n.type === 'string')).toHaveLength(1);
    expect(card.findAll(n => n.props.testID === 'capacity-units' && typeof n.type === 'string')).toHaveLength(1);
    expect(host(r, 'card-monthlyManufacturingCapacityValue')).toHaveLength(0);

    await type(r, 'capacity-value', '5,0a00');
    expect(b.monthlyManufacturingCapacityValue).toBe('5000');
    const picker = (id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onChange === 'function' && 'items' in n.props)[0]!;
    act(() => picker('capacity-units').props.onChange('Litre'));
    expect(b.monthlyManufacturingCapacityUnits).toBe('Litre');
    expect(b.monthlyUtilizationUnits).toBe('Litre');
    expect(picker('util-units').props.locked).toBe(true);
    expect(textOf(r, 'util-units')).toBe('Litre');
  });

  it('energy sources as tick chips, kept in the order of the options', async () => {
    const { app } = await signedInApp();
    const b = draft(app);
    const r = await render(app);
    await press(r, 'energy-Solar');
    await press(r, 'energy-Electricity');
    expect(b.energySources).toEqual(['Electricity', 'Solar']);
    await press(r, 'energy-Solar');
    expect(b.energySources).toEqual(['Electricity']);
  });

  it('Proceed with nothing answered keeps the screen and marks the questions in red', async () => {
    const { app, server } = await signedInApp();
    const r = await render(app);
    await act(async () => {
      void pressable(r, 'basic-proceed').props.onPress();
      for (let i = 0; i < 10; i++) await Promise.resolve();
    });
    expect(server.last('SubmitBasicInformation')).toBeUndefined();
    const errorCards = r.root.findAll(n => typeof n.props.testID === 'string' && n.props.testID.startsWith('card-') && typeof n.type === 'string' && JSON.stringify(n.props.style).includes('#B00020'));
    expect(errorCards.length).toBeGreaterThan(0);
  });

  // 2026-12-30 (the user's rule 44)
  it('asks for Yes or No on "is raw material imported", the raw materials after a Yes only, and nothing when the Admin made it optional', async () => {
    const { app } = await signedInApp();
    const b = draft(app);
    const missing = (def = BUILT_IN_BASIC_INFO) => validateBasicInformation(def, b);
    expect(missing().get('rawMaterialImported')).toBe(REQUIRED);

    const optional = { ...BUILT_IN_BASIC_INFO, fields: BUILT_IN_BASIC_INFO.fields.map(f => (f.key === 'rawMaterialImported' ? { ...f, required: false } : f)) };
    expect(missing(optional).has('rawMaterialImported')).toBe(false);
    expect(missing(optional).has('rawMaterialsList')).toBe(false);

    const r = await render(app);
    await press(r, 'raw-imported-No');
    expect(b.rawMaterialImported).toBe('No');
    expect(missing().has('rawMaterialImported')).toBe(false);
    expect(missing().has('rawMaterialsList')).toBe(false);
    await press(r, 'raw-imported-Yes');
    expect(missing().has('rawMaterialImported')).toBe(false);
    expect(missing().get('rawMaterialsList')).toBe(REQUIRED);
  });
});

describe("the Admin's own fields in the same cards", () => {
  const FORM: FormDefinition = {
    ...BUILT_IN_BASIC_INFO,
    status: '1',
    sections: [
      { key: 'basic', label: 'Basic Information' },
      { key: 'extra', label: 'More about the unit' },
    ],
    fields: [
      ...BUILT_IN_BASIC_INFO.fields,
      { key: 'cf_iso', label: 'ISO certified?', type: 'yesno', required: true, custom: true, section: 'extra', order: 10 },
      { key: 'cf_wu', label: 'Water use (unit)', type: 'dropdown', options: ['KL', 'Litre'], required: false, custom: true, section: 'extra', order: 20 },
      { key: 'cf_wv', label: 'Water use (value)', type: 'decimal', required: false, custom: true, section: 'extra', order: 30 },
      { key: 'cf_gst', label: 'GST number', help: 'As on the GST certificate', type: 'text', required: false, custom: true, section: 'extra', order: 40 },
    ],
    version: 'v-extra',
  } as FormDefinition;

  it('a band per section, numbers go on, Yes/No buttons and a unit/value pair for the Admin fields', async () => {
    const server = new FakeServer(req => (req.url.includes('/Forms/Definition?form=msme.basicInfo') ? FORM : { status: '1' }));
    const { app } = await signedInApp(server);
    await app.refreshServerContent();
    const b = draft(app);
    const r = await render(app);
    expect(host(r, 'band-basic')).toHaveLength(1);
    expect(host(r, 'band-extra')).toHaveLength(1);
    expect(textOf(r, 'band-extra-progress')).toBe('0 of 1');
    expect(textOf(r, 'field-cf_iso-box-number')).toBe('10');
    expect(textOf(r, 'pair-cf_wv-number')).toBe('11');

    await press(r, 'field-cf_iso-Yes');
    expect(b.customAnswers).toEqual({ cf_iso: 'Yes' });
    expect(textOf(r, 'band-extra-progress')).toBe('1 of 1');
    await type(r, 'field-cf_wv', '12.5');
    const unit = r.root.findAll(n => n.props.testID === 'field-cf_wu' && typeof n.props.onChange === 'function' && 'items' in n.props)[0]!;
    expect(unit.props.items).toEqual(['KL', 'Litre']);
    act(() => unit.props.onChange('KL'));
    expect(b.customAnswers).toEqual({ cf_iso: 'Yes', cf_wv: '12.5', cf_wu: 'KL' });
    // The utilization rule is the standard question's only.
    expect(b.monthlyUtilizationUnits ?? null).toBeNull();
    // A text field keeps the shared control, inside the numbered card.
    const card = host(r, 'card-cf_gst')[0]!;
    expect(card.findAll(n => n.props.testID === 'field-cf_gst' && typeof n.type === 'string')).toHaveLength(1);
    const cardTexts = card.findAll(n => (n.type as unknown) === 'Text').map(n => n.props.children);
    expect(cardTexts).toContain('12');
    // The help once (the card's), not again under the shared control.
    expect(cardTexts.filter(c => c === 'As on the GST certificate')).toHaveLength(1);
  });
});
