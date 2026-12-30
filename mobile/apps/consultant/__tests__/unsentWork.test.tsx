import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { ApiError, NetworkError, StackNavigator, UiHost, zedDevice, type PhotoData } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { openAssessment, signIn } from '../src/flows/login';
import { queueAttendance, saveCloseMeeting, sendPendingPunches } from '../src/flows/submissions';
import { actionPlanFinishedOnServer, COMPLETED, isAnotherCase, isHandholdingActionPlanValid, SUBMITTED, takeBaselineAnswers, type AssessmentDetails, type RequirementDetails } from '../src/models';
import type { AssessmentSummary } from '../src/portfolio';
import { deletedFiles, FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { allocationAnswer, loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

/** 2026-12-26 (audit of the consultant app, as ZED SA's of 2026-12-25): work on the phone the server does not have yet is never lost. */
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
/** Types the closing comment, then Submit (not awaited: it may wait for the consultant's answer). */
async function submitComments(r: R) {
  act(() => r.root.findAll(n => n.props.testID === 'final-comment' && typeof n.props.onChangeText === 'function')[0]?.props.onChangeText('All sections done'));
  await act(async () => void handler(r, 'final-submit').props.onPress());
  await settle();
}
const settle = () => act(async () => new Promise<void>(res => setTimeout(res, 20)));
const name = (q: SentRequest) => q.url.split('/').pop()!.split('?')[0]!;
const names = (s: FakeServer) => s.requests.map(name);
const minutesAgo = (n: number) => new Date(Date.now() - n * 60_000);

const closing = (userType = 1) => ({ saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType, endComment: 'All sections done' });
const PUNCH_NOT_SENT = 'The milestone is not closed yet, because a punch in Attendance could not be sent.';

/** Everything answered and synced; the punches as given. */
async function readyToClose(server: FakeServer, sent: [boolean, boolean]) {
  const { app } = await makeApp(server);
  const answer = loginAnswer({ isOpenMeetingSubmitted: true, isSelfieSubmitted: true, isSiteTourSubmitted: true, isBasicInfoSubmitted: true });
  for (const p of answer.allottedParameters!) p.status = SUBMITTED;
  const done = { status: 'SUBMITTED' as never, parameters: [] };
  Object.assign(answer, { baselineDiagnosticStudyData: done, handholdingActionPlanData: done, zedTrainingInfo: { ...done }, handholdingTraining: { ...done } });
  await app.saveDetails(answer, SA_ID, ZED_ID);
  app.details!.attendanceData!.attendanceList.push(
    { ...newAttendance(null, null, 'LOGOUT', minutesAgo(1)), isSubmitted: sent[1] },
    { ...newAttendance(null, null, 'LOGIN', minutesAgo(60)), isSubmitted: sent[0] },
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
    await submitComments(r);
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
  /** Both places that close: the closing comments, and Sync Data's closing row. */
  const places: Array<[string, (app: SaApp) => Promise<() => Promise<void>>]> = [
    ['Final comments', async app => {
      const r = render(app, 'FinalComments', { closeMeetingData: closing() });
      return () => submitComments(r);
    }],
    ['Sync Data, closing row', async app => {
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

describe('a finished Suggestion for Technology Intervention', () => {
  it('goes before the closing; one still open is left', async () => {
    const server = new FakeServer();
    const app = await readyToClose(server, [true, true]);
    const [one, two] = JSON.parse(JSON.stringify(app.details!.allottedParameters)) as NonNullable<AssessmentDetails['allottedParameters']>;
    app.details!.suggestionForTechnologyIntervention = { status: 'IN_PROGRESS' as never, parameters: [{ ...one!, status: COMPLETED }, { ...two!, status: 1 }] };
    await app.update();
    const r = render(app, 'FinalComments', { closeMeetingData: closing() });
    await submitComments(r);
    expect(names(server)).toEqual(['SubmitTechnologyIntervention', 'SubmitEndAssessment']);
  });

  it('refused: the milestone is not closed', async () => {
    const server = new FakeServer(q => (name(q) === 'SubmitTechnologyIntervention' ? { status: '0', errorMessage: 'Not taken' } : { status: '1' }));
    const app = await readyToClose(server, [true, true]);
    app.details!.suggestionForTechnologyIntervention = { status: 'COMPLETED' as never, parameters: [{ ...app.details!.allottedParameters![0]!, status: COMPLETED }] };
    const r = render(app, 'FinalComments', { closeMeetingData: closing() });
    await submitComments(r);
    expect(names(server)).toEqual(['SubmitTechnologyIntervention']);
    expect(await app.store.load(SA_ID + ZED_ID)).not.toBeNull();
  });
});

describe('the Handholding Action Plan is optional in the app (2026-12-26)', () => {
  const params = (d: AssessmentDetails) => JSON.parse(JSON.stringify(d.allottedParameters)) as NonNullable<AssessmentDetails['allottedParameters']>;

  it('a finished and a begun parameter go before the closing; one not touched does not', async () => {
    const server = new FakeServer();
    const app = await readyToClose(server, [true, true]);
    const [one, two] = params(app.details!);
    const begun = { ...two!, status: 1, requirements: two!.requirements!.map((q, i) => ({ ...q, plannedActivities: i ? [] : ['Train the staff'] })) };
    app.details!.handholdingActionPlanData = { status: 'IN_PROGRESS' as never, parameters: [{ ...one!, status: COMPLETED }, begun, { ...two!, parameterCode: '9', status: 0 }] };
    await app.update();
    await submitComments(render(app, 'FinalComments', { closeMeetingData: closing() }));
    expect(names(server)).toEqual(['SubmitHandholdingActionPlan', 'SubmitHandholdingActionPlan', 'SubmitEndAssessment']);
    expect(await app.store.load(SA_ID + ZED_ID)).toBeNull();
  });

  it('nothing planned: the milestone closes', async () => {
    const server = new FakeServer();
    const app = await readyToClose(server, [true, true]);
    app.details!.handholdingActionPlanData = null;
    await app.update();
    await submitComments(render(app, 'FinalComments', { closeMeetingData: closing() }));
    expect(names(server)).toEqual(['SubmitEndAssessment']);
  });

  it('a co-consultant: the same at the final submission; a refusal keeps the unit on the phone', async () => {
    const server = new FakeServer(q => (name(q) === 'SubmitHandholdingActionPlan' ? { status: '0', errorMessage: 'Not taken' } : { status: '1' }));
    const app = await readyToClose(server, [true, true]);
    app.details!.userType = 2;
    app.details!.handholdingActionPlanData = { status: 'COMPLETED' as never, parameters: [{ ...params(app.details!)[0]!, status: COMPLETED }] };
    await app.update();
    await submitComments(render(app, 'FinalComments', { finalSubmission: true, closeMeetingData: closing(2) }));
    expect(names(server)).toEqual(['SubmitHandholdingActionPlan']);
    expect(await app.store.load(SA_ID + ZED_ID)).not.toBeNull();
  });
});

describe('a requirement answered Yes needs no action plan (2026-12-17)', () => {
  it('in the plan, and in what the server already has', () => {
    const r = { id: 1, code: '1', conformance: 'Yes' } as unknown as RequirementDetails;
    expect(isHandholdingActionPlanValid(r)).toBe(true);
    expect(isHandholdingActionPlanValid({ ...r, conformance: 'Partial' })).toBe(false);
    const d = loginAnswer();
    for (const p of d.allottedParameters!) for (const q of p.requirements!) q.conformance = 'Yes';
    expect(actionPlanFinishedOnServer(d)).toBe(true);
    d.allottedParameters![1]!.requirements![0]!.conformance = 'No';
    expect(actionPlanFinishedOnServer(d)).toBe(false);
  });

  it('the plan follows the baseline: all Yes is done, a No is to be planned; one already sent stays sent', () => {
    const d = loginAnswer();
    const copy = () => JSON.parse(JSON.stringify(d.allottedParameters)) as NonNullable<AssessmentDetails['allottedParameters']>;
    const baseline = copy();
    for (const q of baseline[0]!.requirements!) q.conformance = 'Yes';
    baseline[1]!.requirements![0]!.conformance = 'No';
    d.baselineDiagnosticStudyData = { status: 'COMPLETED' as never, parameters: baseline };
    const plan = { status: 'TO_START' as never, parameters: copy() };
    takeBaselineAnswers(d, plan);
    expect(plan.parameters.map(p => p.status)).toEqual([COMPLETED, 0]);
    expect(plan.parameters[1]!.requirements![0]!.conformance).toBe('No');
    plan.parameters[1]!.status = SUBMITTED;
    takeBaselineAnswers(d, plan);
    expect(plan.parameters[1]!.status).toBe(SUBMITTED);
  });
});

describe('another milestone or application of the same unit on the phone', () => {
  const unit = (over: Partial<AssessmentSummary> = {}) => ({ zedId: ZED_ID, certificationType: 'Silver', milestone: 1, ...over }) as AssessmentSummary;
  const renumbered = (over: Partial<AssessmentDetails> = {}) => {
    const d = loginAnswer(over);
    for (const p of d.allottedParameters!) for (const r of p.requirements!) r.id = (Number(r.id) + 5000) as never;
    return d;
  };

  async function signedIn(stored: AssessmentDetails, answer: () => AssessmentDetails) {
    const server = new FakeServer(q => (name(q) === 'Assessment' ? answer() : name(q) === 'SignIn' ? { status: '1', profile: { assessorId: SA_ID }, assessments: [], appToken: 'tok' } : { status: '1' }));
    const { app } = await makeApp(server);
    await signIn(app, { assessorId: SA_ID, password: 'x' }, true);
    await app.saveDetails(stored, SA_ID, ZED_ID);
    app.closeAssessment();
    return { app, server };
  }

  it('is told by the milestone, the level, the requirement ids or an allocation still to be done', () => {
    const d = loginAnswer();
    expect(isAnotherCase(d, loginAnswer())).toBe(false);
    expect(isAnotherCase(d, loginAnswer({ certificationType: 'silver ' }))).toBe(false);
    expect(isAnotherCase(d, loginAnswer({ milestone: 2 }))).toBe(true);
    expect(isAnotherCase(d, loginAnswer({ certificationType: 'Gold' }))).toBe(true);
    expect(isAnotherCase(d, renumbered())).toBe(true);
    expect(isAnotherCase(d, allocationAnswer())).toBe(true);
    expect(isAnotherCase(d, loginAnswer({ allottedParameters: [loginAnswer().allottedParameters![1]!] }))).toBe(false);
  });

  it('all sent: the next milestone replaces the row', async () => {
    const old = loginAnswer({ isOpenMeetingSubmitted: true });
    old.allottedParameters![0]!.status = SUBMITTED;
    const { app } = await signedIn(old, () => renumbered({ milestone: 2 }));
    expect(await openAssessment(app, unit({ milestone: 2 }), true)).toMatchObject({ kind: 'open', allottedParamsAvailable: true });
    expect(app.details).toMatchObject({ milestone: 2, isOpenMeetingSubmitted: false });
  });

  it('a closed milestone whose punch out never went keeps its row until the punch is sent', async () => {
    const old = loginAnswer({ isOpenMeetingSubmitted: true, isCloseMeetingSubmitted: true, milestoneEnded: true });
    old.attendanceData = { attendanceList: [newAttendance(null, null, 'LOGOUT', minutesAgo(5))] };
    const { app } = await signedIn(old, () => renumbered({ milestone: 2 }));
    expect(await openAssessment(app, unit({ milestone: 2 }), true)).toMatchObject({ kind: 'alert' });
    const row = (await app.store.load(SA_ID + ZED_ID))!;
    expect(row.attendanceData!.attendanceList).toHaveLength(1);
    row.attendanceData!.attendanceList[0]!.isSubmitted = true;
    await app.saveDetails(row, SA_ID, ZED_ID);
    expect(await openAssessment(app, unit({ milestone: 2 }), true)).toMatchObject({ kind: 'open' });
  });

  it('unsent work: the row stays, the consultant is told, and Clear data then lets the other one open', async () => {
    const old = loginAnswer({ isOpenMeetingSubmitted: true });
    old.baselineDiagnosticStudyData = { status: 'IN_PROGRESS' as never, parameters: [{ ...old.allottedParameters![0]!, status: COMPLETED }] };
    old.attendanceData = { attendanceList: [newAttendance(null, null, 'LOGIN', minutesAgo(5))] };
    const { app } = await signedIn(old, () => renumbered());
    const out = await openAssessment(app, unit(), true);
    expect(out).toMatchObject({ kind: 'alert' });
    expect((out as { message: string }).message).toContain('unsent work of Silver milestone 1');
    expect(app.details).toBeNull();
    expect((await app.store.load(SA_ID + ZED_ID))!.baselineDiagnosticStudyData!.parameters[0]!.status).toBe(COMPLETED);

    expect((await app.dataSections(ZED_ID)).some(s => s.locked)).toBe(false);
    expect(await app.deleteStoredAssessment(ZED_ID)).toBe(true);
    expect(await openAssessment(app, unit(), true)).toMatchObject({ kind: 'open' });
    expect(app.details!.allottedParameters![0]!.requirements![0]!.id).toBe('14201');
  });

  it('offline, the row of another milestone or level is not opened', async () => {
    const { app } = await signedIn(loginAnswer(), () => loginAnswer());
    expect(await openAssessment(app, unit({ certificationType: 'Gold' }), false)).toMatchObject({ kind: 'toast' });
    expect(await openAssessment(app, unit({ milestone: 2 }), false)).toMatchObject({ kind: 'toast' });
    expect(await openAssessment(app, unit(), false)).toMatchObject({ kind: 'open' });
  });
});

it('a finished case takes its photo files with it', async () => {
  const { app } = await makeApp(new FakeServer());
  const d = loginAnswer();
  d.attendanceData = { attendanceList: [newAttendance({ photoId: 'P1', associatedId: ZED_ID, photo: null, photoPath: '/files/P1.jpg', status: 0, isPdf: false } as PhotoData, null, 'LOGIN')] };
  await app.saveDetails(d, SA_ID, ZED_ID);
  deletedFiles.length = 0;
  expect(await app.deleteAssessorData()).toBe(true);
  expect(deletedFiles).toContain('/files/P1.jpg');
});
