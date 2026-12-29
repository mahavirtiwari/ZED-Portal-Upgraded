import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import { MsmeAppProvider } from '../src/app/context';
import type { MsmeApp } from '../src/app/MsmeApp';
import { remoteAssessmentFor } from '../src/models';
import { START_CHECK_MS } from '../src/screens/RemoteAssessmentScreens';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { writeLegacyLoginRow, ZED_ID } from './helpers/legacyFixture';
import { memoryDb } from './helpers/sqljs';

jest.useFakeTimers();
jest.setTimeout(60000);

/** 2026-12-29 (the user, rule 33): the unit waits for the assessor's "Start Assessment", then proceeds without leaving the screen. */
type Answer = Record<string, unknown>;
const WAITING: Answer = { status: '1', assementDate: '12/29/2026 10:00:00', allowCalling: false, errorMessage: 'Please wait', selfieSubmitted: false };

async function open(answer: () => Answer, type = 'Gold') {
  const server = new FakeServer((req: SentRequest) => (req.url.includes('/RA/CheckAssessment') ? answer() : { status: '1' }));
  const loginDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  const { app } = await makeApp(server, { loginDb, mediaDb: await memoryDb() });
  await app.offlineLogin(ZED_ID, 'PW');
  return { app, server, screen: () => render(app, type) };
}

function render(app: MsmeApp, type: string) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name: 'RemoteAssessmentInitial', params: { certificationType: type } }} overlay={<AppDrawerOverlay />} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const settle = (ms = 0) =>
  act(async () => {
    await jest.advanceTimersByTimeAsync(ms);
  });
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
const button = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
const checks = (s: FakeServer) => s.requests.filter(q => q.url.includes('/RA/CheckAssessment')).length;

describe('Remote Assessment: waiting for the assessor to start', () => {
  it('says what it waits for, then opens Proceed by itself and stops asking', async () => {
    let answer = WAITING;
    const { server, screen } = await open(() => answer);
    const r = screen();
    await settle();
    expect(texts(r)).toContain('Please wait for the assessor to start the assessment. You can proceed as soon as it is started.');
    expect(texts(r)).toContain('This screen checks by itself. You can also tap Refresh.');
    expect(texts(r).join(' ')).not.toMatch(/unknown/i);
    expect(button(r, 'remote-proceed')!.props.disabled).toBe(true);
    expect(server.last('CheckAssessment')!.json).toMatchObject({ certificationType: 'Gold' });

    answer = { ...WAITING, allowCalling: true, errorMessage: null };
    await settle(START_CHECK_MS + 100);
    expect(button(r, 'remote-proceed')!.props.disabled).toBeFalsy();
    expect(texts(r)).toContain('The assessor has started the assessment. You can proceed now.');
    expect(button(r, 'remote-refresh')).toBeUndefined();

    const asked = checks(server);
    await settle(START_CHECK_MS * 3);
    expect(checks(server)).toBe(asked);
    act(() => r.unmount());
  });

  it('Refresh asks at once; a screen that is closed asks no more', async () => {
    let answer = WAITING;
    const { server, screen } = await open(() => answer);
    const r = screen();
    await settle();
    answer = { ...WAITING, allowCalling: true };
    await act(async () => {
      await button(r, 'remote-refresh')!.props.onPress();
    });
    await settle();
    expect(button(r, 'remote-proceed')!.props.disabled).toBeFalsy();
    act(() => r.unmount());

    answer = WAITING;
    const again = screen();
    await settle();
    act(() => again.unmount());
    const asked = checks(server);
    await settle(START_CHECK_MS * 3);
    expect(checks(server)).toBe(asked);
  });

  it('shows why an assessment cannot be checked', async () => {
    const { screen } = await open(() => ({ status: '0', errorMessage: 'Remote Assessment not scheduled for this certification.' }));
    const r = screen();
    await settle();
    expect(texts(r)).toContain('Remote Assessment not scheduled for this certification.');
    act(() => r.unmount());
  });

  it("a form sent for Silver does not lock Gold's", async () => {
    const { app, screen } = await open(() => ({ ...WAITING, allowCalling: true }));
    app.user!.remoteAssessmentData = { isSelfieSubmitted: true, representativeName: 'R. Kumar' };
    const r = screen();
    await settle();
    await act(async () => {
      button(r, 'remote-proceed')!.props.onPress();
    });
    await settle();
    expect(app.user!.remoteAssessmentData).toEqual({ isSelfieSubmitted: false, certificationType: 'Gold' });
    expect(button(r, 'remote-submit-selfie')).toBeDefined();
    act(() => r.unmount());
  });
});

describe('remoteAssessmentFor', () => {
  const sent = { isSelfieSubmitted: true, representativeName: 'A', certificationType: 'Silver' as const };
  it("keeps this level's form, sent or being filled in", () => {
    expect(remoteAssessmentFor(sent, 'Silver', true)).toEqual(sent);
    expect(remoteAssessmentFor({ isSelfieSubmitted: false, representativeName: 'B' }, 'Silver', false)).toEqual({ isSelfieSubmitted: false, representativeName: 'B', certificationType: 'Silver' });
    // An older server does not say: what the phone knows stands.
    expect(remoteAssessmentFor(sent, 'Silver')).toEqual(sent);
  });
  it("empties another level's, and a renewal's of the same level", () => {
    expect(remoteAssessmentFor(sent, 'Gold', false)).toEqual({ isSelfieSubmitted: false, certificationType: 'Gold' });
    expect(remoteAssessmentFor(sent, 'Silver', false)).toEqual({ isSelfieSubmitted: false, certificationType: 'Silver' });
  });
});
