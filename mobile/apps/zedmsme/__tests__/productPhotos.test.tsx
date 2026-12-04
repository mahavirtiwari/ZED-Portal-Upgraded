import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { PermissionsAndroid, ToastAndroid } from 'react-native';
import { setZedDeviceForTesting, StackNavigator, UiHost, uploadExtension, uploadFileName, zedDevice } from '@zed/shared';
import { submitBasicInformation } from '../src/sync/submissions';
import { SCREENS } from '../App';
import { AppDrawerHost } from '../src/app/AppDrawer';
import { MsmeAppProvider } from '../src/app/context';
import type { MsmeApp } from '../src/app/MsmeApp';
import { certificationDetailsOf, type BasicInformation } from '../src/models';
import { FakeServer, makeApp, missingFiles } from './helpers/harness';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';
import { memoryDb } from './helpers/sqljs';

jest.useFakeTimers();
jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;

let clock = 1_764_500_000_000;
async function signedInApp(server: FakeServer) {
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  let n = 0;
  setZedDeviceForTesting({
    ...(zedDevice() as object),
    capturePhoto: async () => ({ uri: 'file:///cache/cap.jpg', tempPath: '/cache/cap.jpg' }),
    pickImage: async () => ({ uri: 'content://media/external/images/media/77', size: 2000 }),
    pickPdf: async () => ({ uri: 'content://com.android.providers.downloads.documents/document/12', size: 1000 }),
    processImage: async () => ({ photoPath: `/files/img${++n}.jpg`, base64: 'B64', timeStamp: 'Nov 30, 2026 3:45 PM', width: 810, height: 1080 }),
    copyPdf: async () => `/files/doc${++n}.pdf`,
  } as never);
  return app;
}

function render(app: MsmeApp) {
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
  return r;
}

const handler = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onPress === 'function')[0];
  if (!n) throw new Error('no pressable ' + id);
  return n;
};
const settle = () =>
  act(async () => {
    for (let i = 0; i < 40; i++) await Promise.resolve();
  });
const press = async (r: R, id: string) => {
  clock += 1000;
  jest.setSystemTime(clock);
  act(() => {
    void handler(r, id).props.onPress();
  });
  await settle();
  await settle();
};
const type = (r: R, id: string, text: string) =>
  act(async () => {
    const n = r.root.findAll(x => x.props.testID === id && typeof x.props.onChangeText === 'function')[0];
    if (!n) throw new Error('no input ' + id);
    n.props.onChangeText(text);
  });
const info = (app: MsmeApp): BasicInformation => certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!.basicInformation!;

let toasts: string[] = [];
beforeEach(() => {
  toasts = [];
  jest.spyOn(ToastAndroid, 'show').mockImplementation(m => void toasts.push(String(m)));
  jest.spyOn(ToastAndroid, 'showWithGravity').mockImplementation(m => void toasts.push(String(m)));
  jest.spyOn(PermissionsAndroid, 'check').mockResolvedValue(true);
  jest.spyOn(PermissionsAndroid, 'request').mockResolvedValue('granted');
});

async function addProduct(r: R, name: string, label: 'camera' | 'gallery' | 'pdf') {
  await press(r, 'products-add');
  await type(r, 'product-name', name);
  await press(r, 'product-exported-Yes');
  await press(r, 'product-photo-add');
  await press(r, 'product-description-photo-add');
  await press(r, `pick-item-${label === 'camera' ? 0 : label === 'gallery' ? 1 : 2}`);
}

const shown = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string').length;
const photosSent = (server: FakeServer) =>
  server.requests.filter(q => q.url.endsWith('/SubmitPhotos')).map(q => q.files!.map(f => `${f.fileName} ${f.type} ${f.uri}`));

describe('product photos picked from the phone (2026-12-01)', () => {
  it('a picked PDF or gallery image submits like a camera capture', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const r = render(app);
    await settle();
    await addProduct(r, 'Cdy', 'camera');
    await press(r, 'product-submit');
    await addProduct(r, 'Gyi', 'pdf');
    await press(r, 'product-submit');
    await addProduct(r, 'Hello', 'gallery');
    await press(r, 'product-submit');
    const products = info(app).productDetailsList;
    expect(products.map(p => p.productName)).toEqual(['Cdy', 'Gyi', 'Hello']);
    expect(products[1]!.productDescriptionPhoto!.isPdf).toBe(true);

    const res = await submitBasicInformation(app, 'Bronze', info(app));
    expect(res.status).toBe('1');
    const ids = products.map(p => [p.productPhoto!.photoId, p.productDescriptionPhoto!.photoId]);
    expect(photosSent(server)).toEqual([
      [`${ids[0]![0]}.jpg image/* file:///files/img1.jpg`, `${ids[0]![1]}.jpg image/* file:///files/img2.jpg`],
      [`${ids[1]![0]}.jpg image/* file:///files/img3.jpg`, `${ids[1]![1]}.pdf application/pdf file:///files/doc4.pdf`],
      [`${ids[2]![0]}.jpg image/* file:///files/img5.jpg`, `${ids[2]![1]}.jpg image/* file:///files/img6.jpg`],
    ]);
    expect(toasts.filter(t => t.includes('missing'))).toEqual([]);
  });

  it('deleting a photo empties the field, so another can be added and the product submits', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const r = render(app);
    await settle();
    await addProduct(r, 'Gyi', 'pdf');
    expect(shown(r, 'product-description-photo-photo')).toBe(1);
    expect(shown(r, 'product-description-photo-add')).toBe(0);

    // Before the fix the deleted PDF stayed on the product (no longer stored), Add never came back and Proceed said
    // "Gyi product photos missing, please capture again".
    await press(r, 'product-description-photo-delete');
    expect(shown(r, 'product-description-photo-photo')).toBe(0);
    expect(shown(r, 'product-description-photo-add')).toBe(1);
    // Without the photo the required field stops the product.
    await press(r, 'product-submit');
    expect(toasts).toContain('Please enter all the required data');
    expect(info(app).productDetailsList).toEqual([]);

    await press(r, 'product-description-photo-add');
    await press(r, 'pick-item-2');
    await press(r, 'product-submit');
    const [gyi] = info(app).productDetailsList;
    expect(gyi!.productDescriptionPhoto!.photoPath).toBe('/files/doc3.pdf');
    const res = await submitBasicInformation(app, 'Bronze', info(app));
    expect(res.status).toBe('1');
    expect(photosSent(server)[0]![1]).toBe(`${gyi!.productDescriptionPhoto!.photoId}.pdf application/pdf file:///files/doc3.pdf`);
  });

  it('a product saved with a photo that is no longer stored opens with that field empty', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const ghost = { photoId: 'ZEDRNTEST00011764000000000', associatedId: 'x', photoPath: '/files/gone.pdf', isPdf: true, status: 0, timeStamp: 'Nov 30, 2026 3:47 PM' };
    const kept = { ...ghost, photoId: 'ZEDRNTEST00011764000000001', photoPath: '/files/kept.jpg', isPdf: false };
    await app.photos.insert(kept);
    missingFiles.add('/files/gone.pdf');
    info(app).productDetailsList = [{ id: 'p1', productName: 'Gyi', exported: 'Yes', productPhoto: kept, productDescriptionPhoto: ghost }];
    // What Proceed said before.
    expect((await submitBasicInformation(app, 'Bronze', info(app))).errorMessage).toBe('Gyi product photos missing, please capture again');

    const r = render(app);
    await settle();
    await press(r, 'products-edit-0');
    expect(shown(r, 'product-photo-photo')).toBe(1);
    expect(shown(r, 'product-description-photo-photo')).toBe(0);
    expect(shown(r, 'product-description-photo-add')).toBe(1);
    await press(r, 'product-description-photo-add');
    await press(r, 'pick-item-1');
    await press(r, 'product-submit');
    expect((await submitBasicInformation(app, 'Bronze', info(app))).status).toBe('1');
  });
});

describe('upload names follow the content (2026-12-01)', () => {
  it('a stored image is uploaded as .jpg whatever its file was called, a PDF as .pdf', () => {
    expect(uploadFileName({ isPdf: false, photoPath: '/data/files/3f2a.png' })).toBe('3f2a.jpg');
    expect(uploadFileName({ isPdf: false, photoPath: '/data/files/3f2a.heic' })).toBe('3f2a.jpg');
    expect(uploadFileName({ isPdf: false, photoPath: '/data/files/3f2a.jpg' })).toBe('3f2a.jpg');
    expect(uploadFileName({ isPdf: true, photoPath: '/data/files/9b1c.pdf' })).toBe('9b1c.pdf');
    expect(uploadExtension({ isPdf: false })).toBe('.jpg');
  });

  it('SubmitPhotos names a picked PNG as the .jpg the server records for the photo', async () => {
    const server = new FakeServer();
    const app = await signedInApp(server);
    const png = { photoId: 'ZEDRNTEST00011764000000009', associatedId: 'x', photoPath: '/files/abc.png', isPdf: false, status: 0 };
    await app.api.submitPhotos(ZED_ID, 'Bronze', [png]);
    expect(photosSent(server)).toEqual([['ZEDRNTEST00011764000000009.jpg image/* file:///files/abc.png']]);
  });
});
