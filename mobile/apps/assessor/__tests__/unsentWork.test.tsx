import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { ApiError, NetworkError, StackNavigator, UiHost, zedDevice, type PhotoData } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { openAssessment, signIn } from '../src/flows/login';
import { queueAttendance, saveCloseMeeting, sendPendingPunches, submitBasicInformation } from '../src/flows/submissions';
import { COMPLETED, isAnotherCase, isResetSince, newBasicInformation, SUBMITTED, type AssessmentDetails } from '../src/models';
import type { AssessmentSummary } from '../src/portfolio';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { allocationAnswer, loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

/** 2026-12-25 (audit of the assessor app): work on the phone the server does not have yet is never lost. */
jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp, name: string, params?: Record<string, unknown>) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name, params }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const handler = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const settle = () => act(async () => new Promise<void>(res => setTimeout(res, 20)));
const name = (q: SentRequest) => q.url.split('/').pop()!.split('?')[0]!;
const names = (s: FakeServer) => s.requests.map(name);
const minutesAgo = (n: number) => new Date(Date.now() - n * 60_000);

const sendOneSelfie = (app: SaApp) => app.api.submitSelfie({ saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver' } as never);
const closing = (userType = 1) => ({ saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType, endComment: 'All sections done' });
const PUNCH_NOT_SENT = 'The assessment is not closed yet, because a punch in Attendance could not be sent.';

/** Everything answered and synced; the punches as given. */
async function readyToClose(server: FakeServer, sent: [boolean, boolean]) {
  const { app } = await makeApp(server);
  const answer = loginAnswer({ isOpenMeetingSubmitted: true, isSelfieSubmitted: true, isSiteTourSubmitted: true, isBasicInfoSubmitted: true });
  for (const p of answer.allottedParameters!) p.status = SUBMITTED;
  await app.saveDetails(answer, SA_ID, ZED_ID);
  app.details!.attendanceData!.attendanceList.push(
    { ...newAttendance(null, 'LOGOUT', minutesAgo(1)), isSubmitted: sent[1] },
    { ...newAttendance(null, 'LOGIN', minutesAgo(60)), isSubmitted: sent[0] },
  );
  await app.update();
  return app;
}

beforeEach(() => {
  jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
  jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
});
afterEach(() => {
  act(() => mounted.splice(0).forEach(r => r.unmount()));
  jest.restoreAllMocks();
});

describe('punch out after a closing meeting saved on the phone', () => {
  it('keeps the assessment, its unsent parameter and the closing meeting', async () => {
    const server = new FakeServer(q => (name(q) === 'CheckFace' ? { status: '1', faceStatus: 'Match', attempt: 1, attemptsAllowed: 3, retake: false } : { status: '1' }));
    const { app } = await makeApp(server);
    await app.saveDetails(loginAnswer({ isOpenMeetingSubmitted: true }), SA_ID, ZED_ID);
    app.details!.allottedParameters![0]!.status = COMPLETED;
    app.details!.attendanceData!.attendanceList.push({ ...newAttendance(null, 'LOGIN', minutesAgo(30)), isSubmitted: true });
    expect(await saveCloseMeeting(app, closing())).toBe(true);

    const r = render(app, 'Attendance');
    await settle();
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    for (const id of ['punch-out', 'punch-selfie', 'punch-turned', 'punch-done']) {
      await act(async () => handler(r, id).props.onPress());
      await settle();
    }
    expect(server.last('SubmitAttendance')!.fields!.attendanceType).toBe('LOGOUT');
    const done = (Alert.alert as jest.Mock).mock.calls.find(c => c[1] === 'Data submitted successfully')!;
    await act(async () => done[2][0].onPress());
    await settle();

    const kept = await app.store.load(SA_ID + ZED_ID);
    expect(kept!.allottedParameters![0]!.status).toBe(COMPLETED);
    expect(await app.store.meeting(SA_ID + ZED_ID, false)).not.toBeNull();
  });
});

describe('the closing comments (2026-12-30, rule 54)', () => {
  it('are asked before anything is sent, also for a closing saved without them', async () => {
    const server = new FakeServer();
    const app = await readyToClose(server, [true, true]);
    await saveCloseMeeting(app, { ...closing(), endComment: '' });
    const r = render(app, 'SubmitParameters');
    await settle();
    await act(async () => void handler(r, 'sync-closeMeeting').props.onPress());
    await settle();
    // Sync opens the comments page; Submit without them sends nothing.
    await act(async () => void handler(r, 'final-submit').props.onPress());
    await settle();
    expect(names(server)).toEqual([]);
    act(() => r.root.findAll(n => n.props.testID === 'final-comment' && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText('Closed with the owner'));
    await act(async () => void handler(r, 'final-submit').props.onPress());
    await settle();
    expect(names(server)).toEqual(['SubmitEndAssessment']);
    expect(JSON.stringify(server.last('SubmitEndAssessment'))).toContain('Closed with the owner');
  });
});

describe('the punches before the closing', () => {
  it('are sent in time order', async () => {
    const server = new FakeServer();
    const app = await readyToClose(server, [false, false]);
    expect(await sendPendingPunches(app)).toEqual({ blocked: null, refused: [] });
    expect(server.requests.map(q => q.fields!.attendanceType)).toEqual(['LOGIN', 'LOGOUT']);
    expect(app.details!.attendanceData!.attendanceList.every(a => a.isSubmitted)).toBe(true);
    server.requests.length = 0;
    expect(await sendPendingPunches(app)).toEqual({ blocked: null, refused: [] });
    expect(server.requests).toHaveLength(0);
  });

  it('Final comments: the waiting punch goes first, then the closing', async () => {
    const server = new FakeServer();
    const app = await readyToClose(server, [true, false]);
    const r = render(app, 'FinalComments', { closeMeetingData: closing() });
    await act(async () => handler(r, 'final-submit').props.onPress());
    await settle();
    expect(names(server)).toEqual(['SubmitAttendance', 'SubmitEndAssessment']);
    expect(await app.store.load(SA_ID + ZED_ID)).toBeNull();
  });

  const refusedPunch = { status: '0', errorMessage: 'Selfie not accepted' };
  /** Presses the button of the last alert. */
  const press = async (label: string) => {
    const buttons = (Alert.alert as jest.Mock).mock.calls.at(-1)![2] as Array<{ text: string; onPress: () => void }>;
    await act(async () => buttons.find(b => b.text === label)!.onPress());
    await settle();
  };
  const jobs = async (app: SaApp) => (await app.queue.list(SA_ID + ZED_ID)).filter(j => j.kind === 'attendance');
  const punchOf = async (app: SaApp, type: string) => (await app.store.load(SA_ID + ZED_ID))!.attendanceData!.attendanceList.find(a => a.attendanceType === type)!;
  /** Both places that close: Final comments, and Sync Assessment's closing row. */
  const places: Array<[string, (app: SaApp) => Promise<() => Promise<void>>]> = [
    ['Final comments', async app => {
      const r = render(app, 'FinalComments', { closeMeetingData: closing() });
      return async () => {
        // Not awaited: it waits for the assessor's answer.
        await act(async () => void handler(r, 'final-submit').props.onPress());
        await settle();
      };
    }],
    ['Sync Assessment, closing row', async app => {
      await saveCloseMeeting(app, closing());
      const r = render(app, 'SubmitParameters');
      await settle();
      return async () => {
        await act(async () => void handler(r, 'sync-closeMeeting').props.onPress());
        await settle();
      };
    }],
  ];

  describe.each(places)('%s', (_place, open) => {
    it.each<[string, unknown]>([
      ['no connection', new NetworkError('x')],
      ['"update the app"', { status: '2', errorMessage: 'Please update' }],
    ])('%s stops the closing; the punch stays queued', async (_why, answer) => {
      const server = new FakeServer(q => (name(q) === 'SubmitAttendance' ? answer : { status: '1' }));
      const app = await readyToClose(server, [true, false]);
      await (await open(app))();
      expect(names(server)).toEqual(['SubmitAttendance']);
      const [, said, buttons] = (Alert.alert as jest.Mock).mock.calls.at(-1)!;
      expect(said).toContain(PUNCH_NOT_SENT);
      expect(buttons).toHaveLength(1);
      expect((await punchOf(app, 'LOGOUT')).isSubmitted).toBe(false);
      expect(await jobs(app)).toHaveLength(1);
    });

    it('a refused punch: asks with the reason, and closes on "Close without this punch"', async () => {
      const server = new FakeServer(q => (name(q) === 'SubmitAttendance' ? refusedPunch : { status: '1' }));
      const app = await readyToClose(server, [true, false]);
      await (await open(app))();
      expect(names(server)).toEqual(['SubmitAttendance']);
      expect(String((Alert.alert as jest.Mock).mock.calls.at(-1)![1])).toMatch(/^Punch-out, .*: Selfie not accepted\n/);
      await press('Close without this punch');
      expect(names(server)).toEqual(['SubmitAttendance', 'SubmitEndAssessment']);
      expect(await app.store.load(SA_ID + ZED_ID)).toBeNull();
    });

    it('a refused punch and "Go back": nothing is closed or changed', async () => {
      const server = new FakeServer(q => (name(q) === 'SubmitAttendance' ? refusedPunch : { status: '1' }));
      const app = await readyToClose(server, [true, false]);
      await queueAttendance(app, app.details!.attendanceData!.attendanceList.find(a => !a.isSubmitted)!);
      const close = await open(app);
      await close();
      await press('Go back');
      expect(names(server)).toEqual(['SubmitAttendance']);
      const kept = await punchOf(app, 'LOGOUT');
      expect([kept.isSubmitted, kept.leftOut]).toEqual([false, undefined]);
      expect(await jobs(app)).toHaveLength(1);
      // Asked again the next time.
      await close();
      expect(names(server)).toEqual(['SubmitAttendance', 'SubmitAttendance']);
    });

    it('one refused and one good punch: the good one is sent', async () => {
      const server = new FakeServer(q => (name(q) === 'SubmitAttendance' && q.fields!.attendanceType === 'LOGIN' ? refusedPunch : { status: '1' }));
      const app = await readyToClose(server, [false, false]);
      await (await open(app))();
      expect(server.requests.map(q => q.fields!.attendanceType)).toEqual(['LOGIN', 'LOGOUT']);
      expect((await punchOf(app, 'LOGOUT')).isSubmitted).toBe(true);
      expect((await punchOf(app, 'LOGIN')).isSubmitted).toBe(false);
      await press('Close without this punch');
      expect(names(server).at(-1)).toBe('SubmitEndAssessment');
    });
  });

  it('left out: not sent or queued again when the closing itself has to be repeated', async () => {
    let end: unknown = new NetworkError('x');
    const server = new FakeServer(q => (name(q) === 'SubmitAttendance' ? refusedPunch : end));
    const app = await readyToClose(server, [true, false]);
    await queueAttendance(app, app.details!.attendanceData!.attendanceList.find(a => !a.isSubmitted)!);
    const close = await places[1]![1](app);
    await close();
    await press('Close without this punch');
    expect(await jobs(app)).toHaveLength(0);
    end = { status: '1' };
    await close();
    expect(names(server)).toEqual(['SubmitAttendance', 'SubmitEndAssessment', 'SubmitEndAssessment']);
    expect(await app.store.load(SA_ID + ZED_ID)).toBeNull();
  });

  it('a selfie no longer on the phone counts as refused and is not sent; the other punch goes', async () => {
    const server = new FakeServer();
    const app = await readyToClose(server, [false, false]);
    const selfie = (id: string) => ({ photoId: id, associatedId: ZED_ID, photo: null, photoPath: `/files/${id}.jpg`, status: 0, isPdf: false }) as PhotoData;
    for (const a of app.details!.attendanceData!.attendanceList) a.selfie = selfie(a.attendanceType);
    jest.spyOn(zedDevice(), 'fileExists').mockImplementation(p => !p.includes('LOGIN'));
    const out = await sendPendingPunches(app);
    expect(out.blocked).toBeNull();
    expect(out.refused.map(x => [x.punch.attendanceType, x.reason])).toEqual([['LOGIN', 'The selfie of this punch is no longer on this phone.']]);
    expect(server.requests.map(q => q.fields!.attendanceType)).toEqual(['LOGOUT']);
  });

  it.each([
    [413, true],
    [500, true],
    [502, false],
    [503, false],
  ])('an HTTP %i answer: refused %s', async (status, refused) => {
    const server = new FakeServer();
    const app = await readyToClose(server, [true, false]);
    jest.spyOn(app.api, 'submitAttendance').mockRejectedValue(new ApiError(`HTTP ${status}`, status));
    const out = await sendPendingPunches(app);
    expect([out.refused.length === 1, out.blocked != null]).toEqual([refused, !refused]);
  });
});

describe('basic information photos', () => {
  const photo = (id: string): PhotoData => ({ photoId: SA_ID + id, associatedId: ZED_ID + SA_ID, photo: 'P' + id, photoPath: `/files/${id}.jpg`, status: 0, isPdf: false });

  it('stops at the first refused product photo and says why, though the next one would go', async () => {
    let n = 0;
    const server = new FakeServer(q => (name(q) === 'SubmitBasicInfoPhotos' && ++n === 1 ? { status: '0', errorMessage: 'Photo not stored' } : { status: '1' }));
    const { app } = await makeApp(server);
    await app.saveDetails(loginAnswer(), SA_ID, ZED_ID);
    const products = ['100', '101'].map(id => ({ id, productName: 'P' + id, exported: 'No', productPhoto: { ...photo(id), photo: null } }));
    for (const id of ['100', '101']) await app.photos.insert(photo(id));
    const r = await submitBasicInformation(app, Object.assign(newBasicInformation(), { productDetailsList: products }));
    expect(r).toMatchObject({ status: '0', errorMessage: 'Photo not stored' });
    expect(names(server)).toEqual(['SubmitBasicInformation', 'SubmitBasicInfoPhotos']);
  });
});

describe('another assessment of the same unit on the phone', () => {
  const unit = (over: Partial<AssessmentSummary> = {}) => ({ zedId: ZED_ID, certificationType: 'Silver', system: 'main', ...over }) as AssessmentSummary;
  const renumbered = (over: Partial<AssessmentDetails> = {}) => {
    const d = loginAnswer(over);
    for (const p of d.allottedParameters!) for (const r of p.requirements!) r.id = (Number(r.id) + 5000) as never;
    return d;
  };

  async function signedIn(stored: AssessmentDetails, answer: () => AssessmentDetails) {
    const server = new FakeServer(q => (name(q) === 'Assessment' ? answer() : name(q) === 'SignIn' ? { status: '1', profile: { assessorId: SA_ID }, assessments: [], appToken: 'tok' } : { status: '1' }));
    server.surveillanceOnline = true;
    const { app } = await makeApp(server);
    await signIn(app, { assessorId: SA_ID, password: 'x' }, true);
    await app.saveDetails(stored, SA_ID, ZED_ID);
    app.closeAssessment();
    return { app, server };
  }

  it('is told by the level, the system, the requirement ids or an allocation still to be done', () => {
    const d = loginAnswer();
    expect(isAnotherCase(d, loginAnswer())).toBe(false);
    expect(isAnotherCase(d, loginAnswer({ certificationType: 'silver ' }))).toBe(false);
    expect(isAnotherCase(d, loginAnswer({ certificationType: 'Gold' }))).toBe(true);
    expect(isAnotherCase(d, loginAnswer({ isSurveillance: true }))).toBe(true);
    expect(isAnotherCase({ ...d, system: 'main' }, loginAnswer({ system: 'surveillance' }))).toBe(true);
    expect(isAnotherCase(d, renumbered())).toBe(true);
    expect(isAnotherCase(d, allocationAnswer())).toBe(true);
    // A re-allocation: another set of parameters of the same case; and a lead who kept none.
    expect(isAnotherCase(d, loginAnswer({ allottedParameters: [loginAnswer().allottedParameters![1]!] }))).toBe(false);
    expect(isAnotherCase(d, loginAnswer({ allottedParameters: [], inputParameters: allocationAnswer().inputParameters }))).toBe(false);
  });

  it('2026-12-29: a visit reset by the Master Admin is another case, and only once', () => {
    const d = loginAnswer();
    expect(isAnotherCase(d, loginAnswer({ resetCount: null }))).toBe(false);
    expect(isAnotherCase(d, loginAnswer({ resetCount: 1 }))).toBe(true);
    expect(isAnotherCase({ ...d, resetCount: 1 }, loginAnswer({ resetCount: 1 }))).toBe(false);
    expect(isAnotherCase({ ...d, resetCount: 1 }, loginAnswer({ resetCount: 2 }))).toBe(true);
    expect(isResetSince({ ...d, resetCount: 1 }, loginAnswer())).toBe(false);
  });

  it('all sent: its row is replaced by the one opened', async () => {
    const old = loginAnswer({ isOpenMeetingSubmitted: true });
    old.allottedParameters![0]!.status = SUBMITTED;
    const { app } = await signedIn(old, () => renumbered({ certificationType: 'Gold' }));
    expect(await openAssessment(app, unit({ certificationType: 'Gold' }), true)).toMatchObject({ kind: 'open', allottedParamsAvailable: true });
    expect(app.details).toMatchObject({ certificationType: 'Gold', isOpenMeetingSubmitted: false, system: 'main' });
    expect(app.details!.allottedParameters![0]).toMatchObject({ status: 0 });
    expect(app.details!.allottedParameters![0]!.requirements![0]!.id).toBe('14201');
  });

  it('2026-12-29: after a reset by the Master Admin the earlier visit goes, unsent work too', async () => {
    const old = loginAnswer({ isOpenMeetingSubmitted: true });
    old.allottedParameters![0]!.status = COMPLETED;
    const { app } = await signedIn(old, () => loginAnswer({ resetCount: 1 }));
    expect(await openAssessment(app, unit(), true)).toMatchObject({ kind: 'open' });
    expect(app.details).toMatchObject({ resetCount: 1, isOpenMeetingSubmitted: false });
    expect(app.details!.allottedParameters![0]).toMatchObject({ status: 0 });
  });

  it('2026-12-29: every call says which visit of the open unit the phone holds', async () => {
    const { app, server } = await signedIn(loginAnswer({ isOpenMeetingSubmitted: true }), () => loginAnswer({ isOpenMeetingSubmitted: true, resetCount: 1 }));
    await openAssessment(app, unit(), true);
    await sendOneSelfie(app);
    expect(server.last('SubmitSelfie')!.headers!['X-Zed-Visit']).toBe(`${ZED_ID}|1`);
    app.closeAssessment();
    await sendOneSelfie(app);
    expect(server.last('SubmitSelfie')!.headers!['X-Zed-Visit']).toBeUndefined();
  });

  it('unsent work: the row stays, the assessor is told, and Clear data then lets the other one open', async () => {
    const old = loginAnswer({ isOpenMeetingSubmitted: true });
    old.allottedParameters![0]!.status = COMPLETED;
    old.attendanceData = { attendanceList: [newAttendance(null, 'LOGIN', minutesAgo(5))] };
    const { app } = await signedIn(old, () => renumbered());
    const out = await openAssessment(app, unit(), true);
    expect(out).toMatchObject({ kind: 'alert' });
    expect((out as { message: string }).message).toContain('unsent work of another assessment of this unit (Silver)');
    expect(app.details).toBeNull();
    const kept = await app.store.load(SA_ID + ZED_ID);
    expect(kept!.allottedParameters![0]!.status).toBe(COMPLETED);
    expect(kept!.attendanceData!.attendanceList).toHaveLength(1);

    // Also the attendance, otherwise locked after the opening meeting.
    expect((await app.dataSections(ZED_ID)).some(s => s.locked)).toBe(false);
    expect(await app.deleteStoredAssessment(ZED_ID)).toBe(true);
    expect(await openAssessment(app, unit(), true)).toMatchObject({ kind: 'open' });
    expect(app.details!.allottedParameters![0]!.requirements![0]!.id).toBe('14201');
  });

  it('the same assessment keeps its work, also a row stored before the system was kept', async () => {
    const old = loginAnswer();
    old.allottedParameters![0]!.status = COMPLETED;
    const { app } = await signedIn(old, () => loginAnswer());
    expect(await openAssessment(app, unit(), true)).toMatchObject({ kind: 'open' });
    expect(app.details!.allottedParameters![0]!.status).toBe(COMPLETED);
    expect(app.details!.system).toBe('main');
  });

  it('offline, the row of the other level or system is not opened', async () => {
    const { app } = await signedIn(loginAnswer(), () => loginAnswer());
    expect(await openAssessment(app, unit({ certificationType: 'Gold' }), false)).toMatchObject({ kind: 'toast' });
    expect(await openAssessment(app, unit({ system: 'surveillance' }), false)).toMatchObject({ kind: 'toast' });
    expect(app.currentSystem).toBe('main');
    expect(await openAssessment(app, unit(), false)).toMatchObject({ kind: 'open' });
  });

  it('closing a surveillance unit goes back to the main host', async () => {
    const { app, server } = await signedIn(loginAnswer({ isSurveillance: true, system: 'surveillance' }), () => loginAnswer({ isSurveillance: true }));
    expect(await openAssessment(app, unit({ system: 'surveillance' }), true)).toMatchObject({ kind: 'open' });
    expect(app.currentSystem).toBe('surveillance');
    app.closeAssessment();
    expect(app.currentSystem).toBe('main');
    await app.refreshNotifications();
    expect(server.requests.filter(q => name(q) === 'Notifications').every(q => !q.url.includes('surveillancemobileapi'))).toBe(true);
  });
});
