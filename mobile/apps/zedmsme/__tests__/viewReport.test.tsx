/**
 * 2026-12-30 (the user, old-versus-new rule 49): View Report on the certification screen: shown from the server's answer on
 * every level (not set by hand as in screens.test.tsx), and what the user is told when the report cannot be opened.
 */
import React from 'react';
import { Alert, Linking, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import { refreshStatus } from '../src/screens/DashboardScreen';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

const LINK = 'https://zed.test/report/link#t=signed';
const level = (report: string) => ({ status: 4, ncStatus: 0, report });
/** GetMsmeStatus as the server answers it, Bronze and ZED-X certified (the fixture's saved sign-in holds Bronze; ZED-X comes with the refresh). */
const STATUS = { status: '1', bronze: level('/msme/report/assessment/Bronze'), zedx: level('/msme/report/assessment/ZEDX') };

async function signedInApp(server: FakeServer) {
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  await refreshStatus(app);
  return app;
}

function render(app: MsmeApp, certificationType: string) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name: 'CertificationOptions', params: { certificationType } }} overlay={<AppDrawerOverlay />} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const shown = (r: ReactTestRenderer.ReactTestRenderer) => r.root.findAll(n => n.props.testID === 'option-report' && typeof n.type === 'string').length > 0;
const press = (r: ReactTestRenderer.ReactTestRenderer) =>
  act(async () => r.root.findAll(n => n.props.testID === 'option-report' && typeof n.props.onPress === 'function')[0]!.props.onPress());
const FAILED = 'The report could not be opened right now. Please try again.';

describe('View Report (rule 49)', () => {
  let openURL: jest.SpyInstance;
  let alert: jest.SpyInstance;
  let toast: jest.SpyInstance;
  beforeEach(() => {
    openURL = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    openURL.mockRestore();
    alert.mockRestore();
    toast.mockRestore();
  });

  it('is on every level the server gives a report, after a refresh, and opens that level', async () => {
    const server = new FakeServer(req => (req.url.includes('GetMsmeStatus') ? STATUS : req.url.includes('AppReportLink') ? { status: '1', url: LINK } : { status: '1' }));
    const app = await signedInApp(server);
    for (const name of ['Bronze', 'ZEDX']) {
      openURL.mockClear();
      const r = render(app, name);
      expect(shown(r)).toBe(true);
      await press(r);
      expect(server.last('AppReportLink?certification=' + name)).toBeDefined();
      expect(openURL).toHaveBeenCalledWith(LINK);
    }
    // No report any more (a renewal started): the line goes with the next refresh.
    server.responder = () => ({ ...STATUS, bronze: level('') });
    await refreshStatus(app);
    expect(shown(render(app, 'Bronze'))).toBe(false);
    expect(shown(render(app, 'ZEDX'))).toBe(true);
  });

  it('says when the certification is not complete, and opens nothing', async () => {
    const message = 'The report is available once the certification is complete.';
    const app = await signedInApp(
      new FakeServer(req => (req.url.includes('GetMsmeStatus') ? STATUS : req.url.includes('AppReportLink') ? { status: '0', errorMessage: message } : { status: '1' })),
    );
    await press(render(app, 'Bronze'));
    expect(alert.mock.calls.map(c => c[1])).toContain(message);
    expect(openURL).not.toHaveBeenCalled();
  });

  it('says so without a connection, or when the phone cannot open the page', async () => {
    const server = new FakeServer(req => (req.url.includes('GetMsmeStatus') ? STATUS : { status: '1', url: LINK }));
    const app = await signedInApp(server);
    server.online = false;
    await press(render(app, 'Bronze'));
    expect(openURL).not.toHaveBeenCalled();
    expect(toast.mock.calls.map(c => c[0])).toEqual([FAILED]);

    server.online = true;
    openURL.mockRejectedValue(new Error('no browser'));
    await press(render(app, 'Bronze'));
    expect(toast.mock.calls.map(c => c[0])).toEqual([FAILED, FAILED]);
  });
});
