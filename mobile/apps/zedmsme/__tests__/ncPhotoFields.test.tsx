import React from 'react';
import { ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, type Capturer, type PhotoData } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { certificationDetailsOf, ncFieldMaxPhotos, normalizeNcDetails, type NcDetails } from '../src/models';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { legacyPhoto, writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

/** The screen's camera: every capture is recorded with its source and answers the next photo. */
let mockShot = 0;
const mockCapture = jest.fn(async (_source: string) => legacyPhoto(`ZEDRNTEST0001170000000010${mockShot}`, `n${++mockShot}.jpg`) as PhotoData);
jest.mock('../src/components/capture', () => ({
  ...jest.requireActual('../src/components/capture'),
  useScreenCapture: (): Capturer => ({ capture: mockCapture as unknown as Capturer['capture'], coords: null }),
}));

jest.useFakeTimers();
jest.setTimeout(60000);

/**
 * 2026-12-21 (the user: own photo fields can be "Validation required"): an NC on an Admin's own photo field is answered in the
 * ZED MSME app with new photos taken with the camera only (at most the field's number), sent as one multipart request to
 * Msme/SubmitNcFormFieldPhotos; the server's refusal is shown as it says it; the list then shows Replied.
 */
async function signedInApp(server: FakeServer) {
  const dbs = { loginDb: await memoryDb(), mediaDb: await memoryDb() };
  await writeLegacyLoginRow(dbs.loginDb, 'PW');
  await writeLegacyPhotoRows(dbs.mediaDb);
  const { app } = await makeApp(server, dbs);
  await app.offlineLogin(ZED_ID, 'PW');
  return app;
}

function render(app: MsmeApp, name: string, params?: Record<string, unknown>) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name, params }} overlay={<AppDrawerOverlay />} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const settle = () =>
  act(async () => {
    for (let i = 0; i < 10; i++) await Promise.resolve();
  });

const hosts = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const pressables = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function');
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => [n.props.children].flat().filter((c: unknown) => typeof c === 'string' || typeof c === 'number').join(''))
    .filter(t => t !== '');
const bronze = (app: MsmeApp) => certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;

function withPhotoNc(app: MsmeApp, maxItems = 2) {
  const nc: NcDetails = normalizeNcDetails({
    products: [],
    parameters: [],
    sitePhotosSubmitted: true,
    formFields: [
      {
        form: 'msme.basicInfo',
        key: 'cf_bill',
        label: 'Electricity bill',
        type: 'photo',
        maxItems,
        help: 'The latest bill, all of it readable',
        assessorRemarks: 'The bill is blurred',
        previousValue: '2 photos',
        value: null,
        answered: false,
      },
    ],
  });
  bronze(app).activeNcDetails = nc;
  return nc;
}

const open = (app: MsmeApp) => render(app, 'NcFormField', { certificationType: 'Bronze', form: 'msme.basicInfo', fieldKey: 'cf_bill' });

beforeEach(() => {
  mockShot = 0;
  mockCapture.mockClear();
});

describe('NCs on an Admin photo field (2026-12-21)', () => {
  it('shows the field, the remark and the help, and takes photos with the camera only (no text box, no gallery)', async () => {
    const app = await signedInApp(new FakeServer());
    withPhotoNc(app);
    const r = open(app);
    await settle();
    const all = texts(r);
    expect(all).toEqual(expect.arrayContaining(['Electricity bill', 'The bill is blurred', 'Photos found not valid: 2 photos', 'The latest bill, all of it readable']));
    expect(r.root.findAll(n => n.props.testID === 'nc-field-input')).toHaveLength(0);
    expect(hosts(r, 'nc-field-photos')).toHaveLength(1);

    await act(async () => pressables(r, 'nc-field-photos-camera')[0]!.props.onPress());
    await settle();
    expect(mockCapture).toHaveBeenCalledTimes(1);
    expect(mockCapture.mock.calls.every(c => c[0] === 'camera')).toBe(true);
    expect(hosts(r, 'nc-field-photos-photo')).toHaveLength(1);
  });

  it('takes at most the field\'s number of photos; a photo can be removed before sending', async () => {
    const app = await signedInApp(new FakeServer());
    const nc = withPhotoNc(app, 2);
    const r = open(app);
    await settle();
    await act(async () => pressables(r, 'nc-field-photos-camera')[0]!.props.onPress());
    await act(async () => pressables(r, 'nc-field-photos-add')[0]!.props.onPress());
    await settle();
    expect(hosts(r, 'nc-field-photos-photo')).toHaveLength(2);
    // Full: no camera button or Add tile any more.
    expect(pressables(r, 'nc-field-photos-camera')).toHaveLength(0);
    expect(pressables(r, 'nc-field-photos-add')).toHaveLength(0);
    expect(texts(r)).toContain('2 of 2');
    // Kept on the phone with the NC.
    expect(nc.formFields![0]!.photos).toHaveLength(2);

    await act(async () => pressables(r, 'nc-field-photos-delete')[0]!.props.onPress());
    await settle();
    expect(hosts(r, 'nc-field-photos-photo')).toHaveLength(1);
    expect(pressables(r, 'nc-field-photos-camera')).toHaveLength(1);

    expect(ncFieldMaxPhotos({ maxItems: 9 })).toBe(5);
    expect(ncFieldMaxPhotos({ maxItems: null })).toBe(1);
  });

  it('asks for a photo before sending', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    withPhotoNc(app);
    const r = open(app);
    await settle();
    await act(async () => pressables(r, 'nc-submit')[0]!.props.onPress());
    await settle();
    expect(server.last('/SubmitNcFormFieldPhotos')).toBeUndefined();
    expect(texts(r)).toContain('Please take at least one photo with the camera.');
  });

  it('sends the photos as one multipart request to SubmitNcFormFieldPhotos; the list then shows Replied', async () => {
    const server = new FakeServer(req => (req.url.endsWith('/SubmitNcFormFieldPhotos') ? { status: '1', photoIds: ['nc1-a', 'nc1-b'] } : { status: '1' }));
    const app = await signedInApp(server);
    const nc = withPhotoNc(app);
    const r = open(app);
    await settle();
    await act(async () => pressables(r, 'nc-field-photos-camera')[0]!.props.onPress());
    await act(async () => pressables(r, 'nc-field-photos-add')[0]!.props.onPress());
    await settle();
    await act(async () => pressables(r, 'nc-submit')[0]!.props.onPress());
    await settle();

    const sent = server.last('/SubmitNcFormFieldPhotos')!;
    expect(sent.url).toBe('http://10.0.2.2:5106/mobileapi/msme/SubmitNcFormFieldPhotos');
    expect(sent.fields).toMatchObject({ userName: ZED_ID, certificationType: 'Bronze', form: 'msme.basicInfo', key: 'cf_bill' });
    expect(sent.files!.map(f => [f.name, f.fileName])).toEqual([
      ['files', 'ZEDRNTEST00011700000000100.jpg'],
      ['files', 'ZEDRNTEST00011700000000101.jpg'],
    ]);
    // Never the typed path.
    expect(server.last('/SubmitNcFormField')).toBeUndefined();
    const field = nc.formFields![0]!;
    expect(field.answered).toBe(true);
    expect(field.value).toBe('["nc1-a","nc1-b"]');

    const list = render(app, 'NcDetails', { certificationType: 'Bronze' });
    await settle();
    expect(hosts(list, 'nc-field-cf_bill-replied')).toHaveLength(1);
    expect(texts(list)).toContain('✓ Replied');
    expect(pressables(list, 'nc-close')[0]!.props.disabled).toBe(false);

    // Opened again: what was sent.
    const again = open(app);
    await settle();
    expect(texts(again)).toContain('New photos sent: 2. Take them again to replace them.');
  });

  it('shows the server\'s refusal and keeps the NC open', async () => {
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    const server = new FakeServer(req =>
      req.url.endsWith('/SubmitNcFormFieldPhotos') ? { status: '0', errorMessage: 'Electricity bill: 2 photos at most.' } : { status: '1' });
    const app = await signedInApp(server);
    const nc = withPhotoNc(app);
    const r = open(app);
    await settle();
    await act(async () => pressables(r, 'nc-field-photos-camera')[0]!.props.onPress());
    await settle();
    await act(async () => pressables(r, 'nc-submit')[0]!.props.onPress());
    await settle();
    expect(server.last('/SubmitNcFormFieldPhotos')).toBeDefined();
    expect(toast).toHaveBeenCalledWith('Electricity bill: 2 photos at most.', ToastAndroid.LONG);
    expect(nc.formFields![0]!.answered).toBe(false);
    // Still on the screen, the photo kept.
    expect(hosts(r, 'nc-field-photos-photo')).toHaveLength(1);

    const list = render(app, 'NcDetails', { certificationType: 'Bronze' });
    await settle();
    expect(hosts(list, 'nc-field-cf_bill-needed')).toHaveLength(1);
    toast.mockRestore();
  });

  it('typed fields are unchanged: the text box and SubmitNcFormField', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const nc = withPhotoNc(app);
    nc.formFields![0] = { ...nc.formFields![0]!, key: 'cf_gst', label: 'GST number', type: 'text', maxItems: undefined };
    const r = render(app, 'NcFormField', { certificationType: 'Bronze', form: 'msme.basicInfo', fieldKey: 'cf_gst' });
    await settle();
    expect(hosts(r, 'nc-field-photos')).toHaveLength(0);
    const input = r.root.findAll(n => n.props.testID === 'nc-field-input' && typeof n.props.onChange === 'function')[0]!;
    act(() => input.props.onChange('27AAACZ1234F1Z5'));
    await act(async () => pressables(r, 'nc-submit')[0]!.props.onPress());
    await settle();
    expect(server.last('/SubmitNcFormField')!.json).toMatchObject({ key: 'cf_gst', value: '27AAACZ1234F1Z5' });
    expect(server.last('/SubmitNcFormFieldPhotos')).toBeUndefined();
  });
});
