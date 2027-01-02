import React from 'react';
import { ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

/** 2027-01-02 (rule 73): what the unit filled, for the lead to read only. */
type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

const ANSWER = {
  status: '1', errorMessage: '', filledOn: '2026-12-18', sitePhotos: ['S1.jpg', 'S2.jpg'],
  products: [
    { name: 'Chassis frame', exported: 'Yes', photo: 'P1.jpg', descriptionPhoto: 'P2.pdf', answers: [{ label: 'Key domestic customers', value: 'Tata Motors' }, { label: 'Monthly utilization', value: null }] },
    { name: 'Brackets', exported: 'No', photo: null, descriptionPhoto: null, answers: [{ label: 'Key domestic customers', value: 'Ashok Leyland' }] },
  ],
  rawMaterial: { label: 'Raw material imported?', value: 'Yes' },
  rawMaterials: [{ name: 'Alloy sheet', percentage: '45', country: 'Germany' }],
  answers: [{ label: 'Energy source(s) used', items: ['Electricity', 'Solar'] }],
};

const unitServer = (answer: () => object) => new FakeServer(q => (q.url.endsWith('SA/UnitDetails') ? answer() : { status: '1' }));

async function open(server: FakeServer, over = {}, first = 'CompanyProfile') {
  const { app } = await makeApp(server);
  const download = jest.spyOn(zedDevice(), 'downloadFile').mockImplementation(async (_url, name) => '/cache/' + name);
  await app.saveDetails(loginAnswer(over), SA_ID, ZED_ID);
  return { app, download, r: await show(app, first) };
}

async function show(app: SaApp, first = 'UnitDetails') {
  let r!: R;
  await act(async () => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: first, params: { userType: 1, allottedParamsAvailable: true } }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  await settle();
  mounted.push(r);
  return r;
}

const settle = () => act(async () => { for (let i = 0; i < 10; i++) await new Promise(x => setImmediate(x)); });
const has = (r: R, id: string) => r.root.findAll(n => n.props.testID === id).length > 0;
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat(9).join(''));
const press = async (r: R, id: string) => {
  await act(async () => { r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!.props.onPress(); });
  await settle();
};

beforeEach(() => { jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined); });
afterEach(() => {
  act(() => mounted.splice(0).forEach(r => r.unmount()));
  jest.restoreAllMocks();
});

describe('Unit Details', () => {
  it('opens from the case page for the lead, before any punch-in, and shows what the unit filled', async () => {
    const server = unitServer(() => ANSWER);
    const { r, download } = await open(server);
    await press(r, 'option-unit-details');
    const shown = texts(r);
    for (const x of ['Filled by the unit in the ZED MSME app on 18 Dec 2026. It cannot be changed here.', 'PRODUCTS (2)', 'Chassis frame', 'Exported: Yes', 'Tata Motors', 'Not filled', 'Brackets', 'Alloy sheet', '45%', 'Germany', 'Solar'])
      expect(shown).toContain(x);
    // One product is open at a time; a document is downloaded only when it is opened.
    expect(shown).not.toContain('Ashok Leyland');
    expect(download.mock.calls.map(c => c[1]).sort()).toEqual(['P1.jpg', 'S1.jpg', 'S2.jpg']);
    expect(download.mock.calls[0]![0]).toContain(`SA/UnitPhoto?saId=${SA_ID}&zedId=${ZED_ID}&certificationType=Silver&name=`);
    await press(r, 'unit-product-2-head');
    expect(texts(r)).toContain('Ashok Leyland');
    expect(texts(r)).not.toContain('Tata Motors');
    // Nothing to type in or send.
    expect(r.root.findAll(n => typeof n.props.onChangeText === 'function')).toHaveLength(0);
  });

  it('is not there for the co-assessor', async () => {
    const { r } = await open(new FakeServer(), { userType: 2 });
    expect(has(r, 'option-attendance')).toBe(true);
    expect(has(r, 'option-unit-details')).toBe(false);
  });

  it('keeps the last answer for a unit without network, also after the case is downloaded again', async () => {
    const server = unitServer(() => ANSWER);
    const { app } = await open(server, {}, 'UnitDetails');
    await app.saveDetails(loginAnswer(), SA_ID, ZED_ID);
    server.online = false;
    const r = await show(app);
    expect(texts(r)).toContain('Chassis frame');
    expect(texts(r)).toContain('No internet connection. These are the details loaded earlier.');
  });

  it('says so and offers to try again when nothing was loaded yet', async () => {
    let answer: object = { status: '0', errorMessage: 'x' };
    const server = unitServer(() => answer);
    const { r } = await open(server, {}, 'UnitDetails');
    expect(has(r, 'unit-details-failed')).toBe(true);
    answer = ANSWER;
    await press(r, 'unit-details-failed-cta');
    expect(texts(r)).toContain('Chassis frame');
  });
});
