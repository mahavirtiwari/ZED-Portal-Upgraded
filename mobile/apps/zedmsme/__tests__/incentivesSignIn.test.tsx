import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { APP_TOKEN_HEADER, SESSION_EXPIRED_MESSAGE, SessionExpiryGate, StackNavigator, UiHost } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import type { SchemesDashboard } from '../src/incentiveSchemes';
import { SCREENS } from '../App';
import { FakeServer, HttpAnswer, makeApp, type SentRequest } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

/**
 * 2026-12-01 (the user: "on the dashboard I tap the incentive box and I am logged out"): My Incentives asks the portal for the
 * unit's schemes (Msme/AppIncentiveSchemes) with the sign-in token. A token the portal could not read (reason "Invalid": one
 * issued before the portal could read the mobile host's tokens) answered "sign-in has expired", and the app signed out.
 * Now the token is renewed once (Msme/RenewToken) and the schemes asked again; still refused, My Incentives says so and the
 * user stays signed in. A sign-in that really ended (Expired, Revoked) still opens the login page.
 */

const PORTAL = 'http://10.0.2.2:5106/';
const SCHEMES_URL = PORTAL + 'Msme/AppIncentiveSchemes';
const RENEW = 'mobileapi/msme/RenewToken';

const DASHBOARD: SchemesDashboard = {
  schemes: [
    {
      code: 'GREEN',
      title: 'Green Manufacturing',
      highlight: null,
      details: null,
      icon: 'star',
      state: 'open',
      note: null,
      message: null,
      applicationId: null,
      status: null,
      level: null,
      grade: null,
      activationMode: 'Levels',
      activationLevels: ['Bronze'],
    },
  ],
  tu: { direct: false, scheme: null, legacy: false },
  fa: { scheme: null, legacy: false },
};

const refusal = (reason: string) => new HttpAnswer(401, { status: '0', errorMessage: SESSION_EXPIRED_MESSAGE }, { [APP_TOKEN_HEADER]: reason });

async function signedInApp(responder: (req: SentRequest) => unknown) {
  const server = new FakeServer(responder);
  const loginDb = await memoryDb();
  const mediaDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  await writeLegacyPhotoRows(mediaDb);
  const { app } = await makeApp(server, { loginDb, mediaDb });
  await app.offlineLogin(ZED_ID, 'PW');
  await app.session.signedIn(ZED_ID, 'h1.old');
  return { app, server };
}

type R = ReactTestRenderer.ReactTestRenderer;

/** The dashboard as App.tsx shows it: with the gate that opens the login page (Launcher) when the session ends. */
function dashboard(app: MsmeApp): R {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator
              screens={SCREENS}
              initial={{ name: 'Dashboard' }}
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
  return r;
}

const settle = () =>
  act(async () => {
    for (let i = 0; i < 40; i++) await Promise.resolve();
  });
const has = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string').length > 0;
const textOf = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && (x.type as unknown) === 'Text')[0];
  return n ? [n.props.children].flat().join('') : null;
};
async function tapIncentives(r: R) {
  await settle();
  await act(async () => r.root.findAll(n => n.props.testID === 'dashboard-incentives' && typeof n.props.onPress === 'function')[0]!.props.onPress());
  await settle();
}

describe('My Incentives tile and the sign-in token (2026-12-01)', () => {
  it('a token the portal could not read is renewed once, the schemes show, the user stays signed in', async () => {
    const { app, server } = await signedInApp(req => {
      if (req.url.endsWith(RENEW)) return { status: '1', appToken: 'h2.new' };
      if (req.url === SCHEMES_URL) return req.headers?.[APP_TOKEN_HEADER] === 'h2.new' ? { status: '1', dashboard: DASHBOARD } : refusal('Invalid');
      return { status: '1' };
    });
    const r = dashboard(app);
    await tapIncentives(r);

    expect(has(r, 'incentives')).toBe(true);
    expect(has(r, 'incentive-scheme-GREEN')).toBe(true);
    expect(has(r, 'incentives-sign-in-again')).toBe(false);
    expect(server.requests.filter(q => q.url.endsWith(RENEW))).toHaveLength(1);
    expect(server.last(RENEW)!.headers?.[APP_TOKEN_HEADER]).toBe('h1.old');
    expect(server.requests.filter(q => q.url === SCHEMES_URL).map(q => q.headers?.[APP_TOKEN_HEADER])).toEqual(['h1.old', 'h2.new']);
    expect(app.session.expiredMessage).toBeNull();
    expect(app.session.appToken).toBe('h2.new');
  });

  it('still refused after the renewal (or an older mobile host): a message on My Incentives, never a sign-out', async () => {
    for (const renew of [{ status: '0', errorMessage: 'Your sign-in could not be renewed.' }, new HttpAnswer(404, {})]) {
      const { app, server } = await signedInApp(req => {
        if (req.url.endsWith(RENEW)) return renew;
        if (req.url === SCHEMES_URL) return refusal('Invalid');
        return { status: '1' };
      });
      const r = dashboard(app);
      await tapIncentives(r);

      expect(has(r, 'incentives')).toBe(true);
      expect(has(r, 'login-zed-id')).toBe(false);
      expect(textOf(r, 'incentives-sign-in-again')).toBe(
        'Your incentive applications could not be loaded with your current sign-in. Please sign out, sign in again and try once more.',
      );
      // The built-in cards stay usable.
      expect(has(r, 'incentive-joining-reward')).toBe(true);
      expect(app.session.expiredMessage).toBeNull();
      expect(app.session.appToken).toBe('h1.old');
      expect(server.requests.filter(q => q.url.endsWith(RENEW))).toHaveLength(1);
    }
  });

  it('a sign-in that really ended (Expired) still opens the login page, without a renewal', async () => {
    const { app, server } = await signedInApp(req => {
      if (req.url.endsWith(RENEW)) return { status: '1', appToken: 'h2.new' };
      if (req.url === SCHEMES_URL) return refusal('Expired');
      return { status: '1' };
    });
    const r = dashboard(app);
    await tapIncentives(r);

    expect(app.session.expiredMessage).toBe(SESSION_EXPIRED_MESSAGE);
    expect(has(r, 'login-zed-id')).toBe(true);
    expect(server.requests.some(q => q.url.endsWith(RENEW))).toBe(false);
  });
});
