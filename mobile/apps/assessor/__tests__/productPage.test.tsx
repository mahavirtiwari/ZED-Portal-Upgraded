import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, type FormDefinition, type FormField } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { submitBasicInformation } from '../src/flows/submissions';
import { BUILT_IN_BASIC_INFO, STANDARD_KEYS } from '../src/forms';
import { newBasicInformation } from '../src/models';
import { stampFormAnswers } from '@zed/shared';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';
import { FakeServer, makeApp } from './helpers/harness';

/** 2026-12-29 (the user approved design-mockups/product-details-design.html): the assessor's products as names, each with its own full page. */

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const MOVED = ['domesticCustomers', 'internationalCustomers', 'monthlyManufacturingCapacityUnits', 'monthlyManufacturingCapacityValue', 'monthlyUtilizationUnits', 'monthlyUtilizationValue'];
const col = (key: string, label: string, type: string, order: number, more: Partial<FormField> = {}): FormField => ({ key, label, type, required: true, custom: false, section: 'basic', order, ...more });
const PRODUCT_WISE: FormDefinition = {
  ...BUILT_IN_BASIC_INFO,
  status: '1',
  version: 'pw1',
  productWise: true,
  fields: BUILT_IN_BASIC_INFO.fields
    .filter(f => !MOVED.includes(f.key))
    .map(f =>
      f.key !== 'productDetailsList'
        ? f
        : {
            ...f,
            columns: [
              ...f.columns!.map(c => (c.type === 'photo' ? { ...c, required: false } : c)),
              col('domesticCustomers', 'Key Domestic Customers', 'text', 50),
              col('internationalCustomers', 'Key International Customers', 'text', 60, { when: { field: 'productDetailsList/exported', equals: 'Yes' } }),
              col('monthlyManufacturingCapacityUnits', 'Monthly manufacturing capacity (unit)', 'dropdown', 70, { options: ['Number', 'Kg'] }),
              col('monthlyManufacturingCapacityValue', 'Monthly manufacturing capacity (value)', 'number', 80),
              col('monthlyUtilizationUnits', 'Monthly utilisation of the capacity (unit)', 'dropdown', 90, { options: ['Number', 'Kg'], help: 'Same unit as the capacity.' }),
              col('monthlyUtilizationValue', 'Monthly utilisation of the capacity (value)', 'number', 100),
            ],
          },
    ),
};

async function setup(form: FormDefinition = PRODUCT_WISE) {
  const server = new FakeServer(req => (req.url.includes('Forms/Definition') ? form : { status: '1' }));
  const { app } = await makeApp(server);
  await app.saveDetails(loginAnswer(), SA_ID, ZED_ID);
  const b = (app.details!.saBasicInformation = newBasicInformation());
  await app.refreshBasicInfoForm();
  return { app, server, b };
}

const mounted: R[] = [];
async function render(app: SaApp) {
  let r!: R;
  await act(async () => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'BasicInformation' }} />
        </SaAppProvider>
      </UiHost>,
    );
    for (let i = 0; i < 10; i++) await Promise.resolve();
  });
  mounted.push(r);
  return r;
}
const host = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const press = (r: R, id: string) =>
  act(async () => {
    const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onPress === 'function')[0];
    if (!n) throw new Error('no pressable ' + id);
    n.props.onPress();
    for (let i = 0; i < 6; i++) await Promise.resolve();
  });
const type = (r: R, id: string, text: string) =>
  act(async () => {
    const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onChangeText === 'function')[0];
    if (!n) throw new Error('no input ' + id);
    n.props.onChangeText(text);
  });
const pressText = (r: R, label: string) =>
  act(async () => {
    const n = r.root.findAll(x => typeof x.props.onPress === 'function' && x.findAll(t => (t.type as unknown) === 'Text' && t.props.children === label).length === 1).pop()!;
    n.props.onPress();
    for (let i = 0; i < 6; i++) await Promise.resolve();
  });
const textOf = (r: R, id: string) => {
  const c = host(r, id)[0]?.props.children;
  return Array.isArray(c) ? c.join('') : String(c ?? '');
};
const words = (r: R) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => (Array.isArray(n.props.children) ? n.props.children.filter((c: unknown) => typeof c === 'string').join('') : String(n.props.children ?? '')));

describe('the details of each product', () => {
  beforeEach(() => void jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined));
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('asks the server for the form of this unit and level, and asks nothing twice on the main form', async () => {
    const { app, server } = await setup();
    expect(server.requests.some(q => q.url.endsWith(`/Forms/Definition?form=assessor.basicInfo&zedId=${encodeURIComponent(ZED_ID)}&certificationType=Silver`))).toBe(true);
    const r = await render(app);
    expect(host(r, 'domestic-item-0')).toHaveLength(0);
    expect(host(r, 'capacity-value')).toHaveLength(0);
    expect(host(r, 'products-add').length).toBeGreaterThan(0);
  });

  it('adds a product on its own page, says what is missing under its name, and completes it', async () => {
    const { app, b } = await setup();
    const r = await render(app);
    await press(r, 'products-add');
    expect(host(r, 'product-page').length).toBeGreaterThan(0);
    expect(words(r)).toEqual(expect.arrayContaining(['Product 1']));

    // Nothing is saved without a name.
    await press(r, 'product-submit');
    expect(b.productDetailsList).toHaveLength(0);
    await type(r, 'product-name', 'Hex bolt');
    await press(r, 'product-submit');
    expect(b.productDetailsList).toHaveLength(1);
    expect(textOf(r, 'products-name-0')).toBe('Hex bolt');
    expect(textOf(r, 'products-note-0')).toBe('Please fill in: Whether Exported?, Key Domestic Customers, Monthly manufacturing capacity, Monthly utilisation of the capacity');

    await press(r, 'products-edit-0');
    expect(host(r, 'product-international-item-0')).toHaveLength(0);
    await press(r, 'product-exported-Yes');
    expect(host(r, 'product-international-item-0').length).toBeGreaterThan(0);
    await type(r, 'product-domestic-item-0', 'Tata');
    await type(r, 'product-international-item-0', 'Bosch');
    await press(r, 'product-capacity-units-press');
    await press(r, 'pick-item-0');
    await pressText(r, 'OK');
    await type(r, 'product-capacity-value', '2000');
    await type(r, 'product-util-value', '2500');
    expect(textOf(r, 'reason-monthlyUtilizationValue')).toBe('The utilisation cannot be more than the capacity (2000 Number).');
    await press(r, 'product-submit');
    expect(host(r, 'product-page').length).toBeGreaterThan(0);
    await type(r, 'product-util-value', '1500');
    await press(r, 'product-submit');

    expect(b.productDetailsList[0]).toMatchObject({
      productName: 'Hex bolt',
      exported: 'Yes',
      domesticCustomers: '\u2022 Tata',
      internationalCustomers: '\u2022 Bosch',
      monthlyManufacturingCapacityUnits: 'Number',
      monthlyUtilizationUnits: 'Number',
      monthlyUtilizationValue: '1500',
    });
    expect(host(r, 'products-note-0')).toHaveLength(0);
  });

  it('asks before it deletes a product', async () => {
    const { app, b } = await setup();
    b.productDetailsList = [{ id: 'a', productName: 'Bolt' }, { id: 'b', productName: 'Nut' }];
    const r = await render(app);
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    await press(r, 'products-delete-0');
    expect(alert.mock.calls[0]!.slice(0, 2)).toEqual(['Delete product', 'Delete this product?']);
    expect(b.productDetailsList).toHaveLength(2);
    await act(async () => alert.mock.calls[0]![2]!.find(x => x.text === 'Yes')!.onPress!());
    expect(b.productDetailsList.map(p => p.id)).toEqual(['b']);
  });

  it('sends each product with its details and says the form was the one with products', async () => {
    const { app, server, b } = await setup();
    b.productDetailsList = [{ id: 'a', productName: 'Bolt', exported: 'No', domesticCustomers: '\u2022 Tata', internationalCustomers: 'x', monthlyManufacturingCapacityValue: '10' }];
    stampFormAnswers(PRODUCT_WISE, b, STANDARD_KEYS);
    await submitBasicInformation(app, b);
    const json = server.requests.find(q => q.url.includes('SubmitBasicInformation'))!.json as unknown as { productWise?: boolean; basicInformation: { productWise?: boolean; productDetailsList: unknown[] } };
    expect(json.productWise).toBe(true);
    expect(json.basicInformation.productWise).toBeUndefined();
    expect(json.basicInformation.productDetailsList[0]).toMatchObject({ domesticCustomers: '\u2022 Tata', monthlyManufacturingCapacityValue: '10' });
    // Not exported: nothing about international customers is sent.
    expect((json.basicInformation.productDetailsList[0] as Record<string, unknown>).internationalCustomers ?? null).toBeNull();
  });

  it('a case paid before keeps the form before: once for the unit, the present product entry', async () => {
    const { app } = await setup({ ...BUILT_IN_BASIC_INFO, status: '1', version: 'old' });
    const r = await render(app);
    expect(host(r, 'domestic-item-0').length).toBeGreaterThan(0);
    await press(r, 'products-add');
    expect(host(r, 'product-page')).toHaveLength(0);
  });
});
