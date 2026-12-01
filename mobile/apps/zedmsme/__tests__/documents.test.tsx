import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { NetworkError, SESSION_EXPIRED_MESSAGE, SessionExpiryGate, StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { isSignInRefused } from '../src/components/documents';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

const UNKNOWN_ERROR = 'Unknown error occurred while downloading file';

const servers = new WeakMap<MsmeApp, FakeServer>();
const serverOf = (app: MsmeApp) => servers.get(app)!;

async function signedInApp() {
  const server = new FakeServer(req =>
    req.url.endsWith('GetMyDocuments')
      ? { Guidelines: [], Certificates: [{ Pledge: null, Bronze: 'https://zedv3.qci.org.in/Certifications/DA/X/Bronze.pdf' }] }
      : { status: '1' },
  );
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  await app.session.signedIn(ZED_ID, 'h1.token');
  servers.set(app, server);
  return app;
}

/** My Documents as App.tsx shows it: with the gate that opens the login page when the session ends. */
async function myDocuments(app: MsmeApp) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator
              screens={SCREENS}
              initial={{ name: 'MyDocuments' }}
              overlay={
                <>
                  <AppDrawerOverlay />
                  <SessionExpiryGate session={app.session} loginRoute="Launcher" />
                </>
              }
            />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  await act(async () => {
    await Promise.resolve();
  });
  return r;
}

const byTestId = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const press = (r: ReactTestRenderer.ReactTestRenderer, id: string) =>
  act(async () => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!.props.onPress());

describe('document download (Msme/AppDocument)', () => {
  afterEach(() => jest.restoreAllMocks());

  it('a refused token is renewed once and the certificate downloads with the new one, the user stays signed in (2026-12-01)', async () => {
    const app = await signedInApp();
    // The portal could not read the mobile host's token: the download is refused, the portal's own calls too.
    const server = serverOf(app);
    const base = server.responder;
    server.responder = req =>
      req.url.endsWith('mobileapi/msme/RenewToken')
        ? { status: '1', appToken: 'h2.renewed' }
        : req.url.includes('/Msme/App')
          ? { status: '0', errorMessage: SESSION_EXPIRED_MESSAGE }
          : base(req);
    const download = jest
      .spyOn(zedDevice(), 'downloadFile')
      .mockRejectedValueOnce(new Error('HTTP 401'))
      .mockResolvedValueOnce('/cache/downloads/Bronze.pdf');
    const openPdf = jest.spyOn(zedDevice(), 'openPdf').mockImplementation(() => undefined);
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = await myDocuments(app);

    await press(r, 'certificate-Bronze');
    expect(download).toHaveBeenCalledTimes(2);
    expect(download.mock.calls[0]![2]).toBe('h1.token');
    expect(server.last('mobileapi/msme/RenewToken')!.headers?.['X-Zed-App-Token']).toBe('h1.token');
    expect(download.mock.calls[1]![2]).toBe('h2.renewed');
    expect(openPdf).toHaveBeenCalledWith('/cache/downloads/Bronze.pdf', 'Bronze.pdf');
    expect(app.session.appToken).toBe('h2.renewed');
    expect(app.session.expiredMessage).toBeNull();
    expect(byTestId(r, 'login-zed-id')).toHaveLength(0);
    expect(alert).not.toHaveBeenCalled();
    // The 2026-11-14 check of the portal's AppProfile (whose refusal signed the user out) is gone.
    expect(server.requests.some(q => q.url.includes('AppProfile'))).toBe(false);
  });

  it('still refused: a plain message to sign in again, never a sign-out (2026-12-01)', async () => {
    const app = await signedInApp();
    const server = serverOf(app);
    const base = server.responder;
    server.responder = req =>
      req.url.endsWith('mobileapi/msme/RenewToken')
        ? { status: '0', errorMessage: 'Your sign-in could not be renewed.' }
        : req.url.includes('/Msme/App')
          ? { status: '0', errorMessage: SESSION_EXPIRED_MESSAGE }
          : base(req);
    jest.spyOn(zedDevice(), 'downloadFile').mockRejectedValue(new Error('HTTP 401'));
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = await myDocuments(app);

    for (const id of ['certificate-Bronze', 'certificate-Bronze']) await press(r, id);
    expect(app.session.expiredMessage).toBeNull();
    expect(app.session.appToken).toBe('h1.token');
    expect(byTestId(r, 'login-zed-id')).toHaveLength(0);
    expect(alert.mock.calls.filter(c => c.join(' ').includes('Please sign out, sign in again and try once more.'))).toHaveLength(2);
    expect(alert.mock.calls.some(c => c.join(' ').includes(SESSION_EXPIRED_MESSAGE))).toBe(false);
    expect(toast).not.toHaveBeenCalledWith(UNKNOWN_ERROR, expect.anything());
    expect(server.requests.some(q => q.url.includes('AppProfile'))).toBe(false);
  });

  it('an older server without RenewToken: the same plain message, still signed in', async () => {
    const app = await signedInApp();
    const server = serverOf(app);
    const base = server.responder;
    server.responder = req => (req.url.endsWith('mobileapi/msme/RenewToken') ? new NetworkError('HTTP 404') : base(req));
    jest.spyOn(zedDevice(), 'downloadFile').mockRejectedValue(new Error('HTTP 401'));
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = await myDocuments(app);

    await press(r, 'certificate-Bronze');
    expect(app.session.appToken).toBe('h1.token');
    expect(alert.mock.calls.some(c => c.join(' ').includes('could not be opened with your current sign-in'))).toBe(true);
  });

  it('any other failure keeps the old message and the session', async () => {
    const app = await signedInApp();
    jest.spyOn(zedDevice(), 'downloadFile').mockRejectedValue(new Error('HTTP 500'));
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    const r = await myDocuments(app);

    await press(r, 'certificate-Bronze');
    expect(toast).toHaveBeenCalledWith(UNKNOWN_ERROR, ToastAndroid.LONG);
    expect(app.session.expiredMessage).toBeNull();
    expect(app.session.appToken).toBe('h1.token');
    expect(byTestId(r, 'login-zed-id')).toHaveLength(0);
  });

  it('knows the native download refusal only by its HTTP 401', () => {
    expect(isSignInRefused(new Error('HTTP 401'))).toBe(true);
    expect(isSignInRefused({ code: 'DOWNLOAD_FAILED', message: 'HTTP 401' })).toBe(true);
    expect(isSignInRefused(new Error('HTTP 4010'))).toBe(false);
    expect(isSignInRefused(new Error('HTTP 403'))).toBe(false);
    expect(isSignInRefused(new Error('timeout'))).toBe(false);
    expect(isSignInRefused(null)).toBe(false);
  });
});
