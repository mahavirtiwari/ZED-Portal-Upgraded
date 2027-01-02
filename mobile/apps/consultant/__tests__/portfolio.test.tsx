import React from 'react';
import { Alert, Linking, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { APP_TOKEN_HEADER, StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { openAssessment, signIn } from '../src/flows/login';
import { milestoneProgress, milestoneSections } from '../src/milestone';
import { canOpenCase, counts, matches, milestoneLabel, milestonesOf, scheduledAhead, visitRange, type AssessmentSummary } from '../src/portfolio';
import { Status } from '../src/models';
import { stageOf } from '../src/screens/HomeScreen';
import { FakeServer, makeApp } from './helpers/harness';
import { allocationAnswer, loginAnswer, SA_ID, tuAnswer, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

const unit = (over: Partial<AssessmentSummary> = {}): AssessmentSummary => ({
  zedId: ZED_ID,
  certificationType: 'Silver',
  enterpriseName: 'RN Consultancy Unit Pvt Ltd',
  district: 'New Delhi',
  state: 'Delhi',
  assessmentDate: '2026-10-24T09:00:00',
  stage: 'scheduled',
  canOpen: true,
  userType: 1,
  milestone: 1,
  milestones: [
    { no: 1, status: 'current' },
    { no: 2, status: 'locked' },
    { no: 3, status: 'locked' },
  ],
  team: [
    { assessorId: SA_ID, name: 'RN Lead Consultant', role: 'Lead', userType: 1 },
    { assessorId: 'ZEDCCRN02', name: 'RN Co Consultant', role: 'Co', userType: 2 },
  ],
  ...over,
});

const signInAnswer = (over: Record<string, unknown> = {}) => ({
  status: '1',
  appToken: 'tok-a',
  profile: { assessorId: SA_ID, name: 'RN Lead Consultant', email: 'dev.zed@qcin.org' },
  assessments: [unit(), unit({ zedId: 'ZEDRNCS0002', enterpriseName: 'Second Unit', stage: 'closed', canOpen: false, certificationType: 'Gold', milestone: 3 })],
  ...over,
});

function server(answers: Record<string, unknown> = {}) {
  return new FakeServer(r => {
    const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
    if (name in answers) return answers[name];
    if (name === 'SignIn') return signInAnswer();
    if (name === 'Assessment') return { ...loginAnswer(), appToken: 'tok-u' };
    return { status: '1' };
  });
}

function render(app: SaApp, name: string, params?: Record<string, unknown>) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name, params }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const byTestId = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));

describe('sign-in (redesign: consultant ID + password, several cases)', () => {
  it('signs in online, keeps the token for the consultant and the list; the offline sign-in uses them', async () => {
    const s = server();
    const { app, db, mediaDb, prefs } = await makeApp(s);
    expect(await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true)).toEqual({ kind: 'proceed', toast: 'Login Successful.' });
    expect(s.last('SA/SignIn')!.url).toBe('http://10.0.2.2:5105/consultancymobileapi/SA/SignIn');
    expect(s.last('SA/SignIn')!.json).toMatchObject({ assessorId: SA_ID, password: 'Secret1' });
    expect(s.last('SA/SignIn')!.headers![APP_TOKEN_HEADER]).toBeUndefined();
    expect(app.session.appToken).toBe('tok-a');
    expect(app.assessor?.name).toBe('RN Lead Consultant');
    expect(app.assessments).toHaveLength(2);

    const { app: restarted } = await makeApp(s, { db, mediaDb }, prefs);
    expect(await signIn(restarted, { assessorId: SA_ID, password: 'wrong' }, false)).toEqual({ kind: 'toast', message: 'Network Unavailable' });
    expect(await signIn(restarted, { assessorId: SA_ID, password: 'Secret1' }, false)).toEqual({ kind: 'proceed' });
    expect(restarted.session.appToken).toBe('tok-a');
    expect(restarted.assessments.map(a => a.zedId)).toEqual([ZED_ID, 'ZEDRNCS0002']);
  });

  it('keeps the server refusals and the update question', async () => {
    const { app } = await makeApp(server({ SignIn: { status: '0', errorMessage: 'Invalid Username or Password' } }));
    expect(await signIn(app, { assessorId: SA_ID, password: 'x' }, true)).toEqual({ kind: 'toast', message: 'Invalid Username or Password' });
    const { app: old } = await makeApp(server({ SignIn: { status: '2' } }));
    expect(await signIn(old, { assessorId: SA_ID, password: 'x' }, true)).toEqual({ kind: 'update' });
  });
});

describe('opening a case', () => {
  it('downloads the unit (SA/Assessment), stores it as a sign-in did, and opens it offline later', async () => {
    const s = server();
    const { app } = await makeApp(s);
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    expect(await openAssessment(app, unit(), true)).toEqual({ kind: 'open', userType: 1, allottedParamsAvailable: true });
    expect(s.last('SA/Assessment')!.json).toMatchObject({ saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver' });
    expect(s.last('SA/Assessment')!.headers![APP_TOKEN_HEADER]).toBe('tok-a');
    expect(app.userId).toBe(SA_ID + ZED_ID);
    expect(app.session.appToken).toBe('tok-u');

    // Work on the phone stays when the unit is opened again (the server's answer is stored only the first time).
    app.details!.isOpenMeetingSubmitted = true;
    await app.update();
    app.closeAssessment();
    expect(await openAssessment(app, unit(), false)).toMatchObject({ kind: 'open' });
    expect(app.details!.isOpenMeetingSubmitted).toBe(true);
  });

  it('takes the site tour sections of the unit as the server has them now', async () => {
    const sections = [{ id: 'gate', no: 1, title: 'Gate', min: 1, max: 2, uploaded: 1 }];
    const { app } = await makeApp(server({ Assessment: { ...loginAnswer(), siteTourSections: sections } }));
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    await openAssessment(app, unit(), true);
    expect(app.details!.siteTourSections).toEqual(sections);
  });

  it('replaces the row of another milestone once nothing of it is unsent (2026-12-26; the legacy sign-in stopped there for good)', async () => {
    const answers: Record<string, unknown> = {};
    const { app } = await makeApp(server(answers));
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    await openAssessment(app, unit(), true);
    answers.Assessment = loginAnswer({ milestone: 2 });
    expect(await openAssessment(app, unit({ milestone: 2 }), true)).toMatchObject({ kind: 'open' });
    expect(app.details!.milestone).toBe(2);
  });

  it('passes on the server refusal and needs the network the first time', async () => {
    const { app } = await makeApp(server({ Assessment: { status: '0', errorMessage: 'Consultancy not allocated' } }));
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    expect(await openAssessment(app, unit(), true)).toEqual({ kind: 'toast', message: 'Consultancy not allocated' });
    expect(await openAssessment(app, unit(), false)).toEqual({ kind: 'toast', message: 'MSME Profile Missing' });
  });
});

describe('screens', () => {
  // 2026-12-02 (the user): no FAQ; Connect ZED Team opens the Admin's link (help.connectLink). 2026-12-04: the e-mail is shown again.
  it('Help shows the own consultant organisation with its mobile and e-mail, and Connect ZED Team opens the query page', async () => {
    const { app } = await makeApp(server({ SignIn: signInAnswer({ profile: { assessorId: SA_ID, name: 'RN Lead Consultant', agencyName: 'Acme Agency', agencyEmail: 'help@acme.example', agencyMobile: '9810000000' } }) }));
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    const openURL = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    try {
      const r = render(app, 'Help');
      expect(texts(r)).toEqual(expect.arrayContaining(['YOUR CONSULTANT ORGANISATION', 'Acme Agency', '9810000000', 'Connect ZED Team', 'Raise a query']));
      expect(texts(r)).toContain('help@acme.example');
      expect(texts(r)).not.toContain('FREQUENTLY ASKED');
      expect(byTestId(r, 'help-email')).toHaveLength(1);
      await act(async () => r.root.findAll(n => n.props.testID === 'help-connect' && typeof n.props.onPress === 'function')[0]!.props.onPress());
      expect(openURL).toHaveBeenCalledWith(app.environment.baseUrl.replace(/\/+$/, '') + '/contact');

      // The Admin's own link.
      await act(async () => {
        await app.texts.refresh(async () => ({ status: '1', texts: [{ key: 'app.consultant.help.connectLink', enabled: true, html: 'https://support.example/query?from=app' }] }));
      });
      openURL.mockClear();
      await act(async () => r.root.findAll(n => n.props.testID === 'help-connect' && typeof n.props.onPress === 'function')[0]!.props.onPress());
      expect(openURL).toHaveBeenCalledWith('https://support.example/query?from=app');

      // Switched off or not a web address: no row.
      await act(async () => {
        await app.texts.refresh(async () => ({ status: '1', texts: [{ key: 'app.consultant.help.connectLink', enabled: false, html: '' }] }));
      });
      expect(byTestId(r, 'help-connect')).toHaveLength(0);
      await act(async () => {
        await app.texts.refresh(async () => ({ status: '1', texts: [{ key: 'app.consultant.help.connectLink', enabled: true, html: 'not a link' }] }));
      });
      expect(byTestId(r, 'help-connect')).toHaveLength(0);
      expect(texts(r)).toEqual(expect.arrayContaining(['Acme Agency', '9810000000']));
    } finally {
      openURL.mockRestore();
    }
  });

  it('the dashboard counts the cases and offers the next milestone visit', async () => {
    const { app } = await makeApp(server());
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    const r = render(app, 'Home');
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Welcome back,', 'RN Lead Consultant', 'RN Consultancy Unit Pvt Ltd', 'Milestone 1', '2 member team']));
    expect(byTestId(r, 'view-' + ZED_ID)).toHaveLength(1);
    // Nothing of the unit on the phone yet: no "Clear data".
    expect(byTestId(r, 'clean-' + ZED_ID)).toHaveLength(0);
    // 2026-12-04: View opens the milestone page straight away (no case page between).
    await act(async () => handler(r, 'view-' + ZED_ID).props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'case-detail')).toHaveLength(0);
    expect(byTestId(r, 'assessment-options')).toHaveLength(1);
  });

  it('Reports opens the milestone report page by its signed link; a milestone stored as a PDF downloads as before (2026-11-15)', async () => {
    const report = (milestone: number) => ({
      zedId: ZED_ID, certificationType: 'Silver', enterpriseName: 'RN Consultancy Unit Pvt Ltd', milestone, reportAvailable: true,
      reportPath: `SA/AppReport?zedId=${ZED_ID}&certificationType=Silver&milestone=${milestone}`,
      reportLinkPath: `SA/AppReportLink?zedId=${ZED_ID}&certificationType=Silver&milestone=${milestone}`,
    });
    let answer: Record<string, unknown> = { status: '1', url: 'https://zed.test/Consultancy/report/link?t=signed' };
    const s = server({ Reports: { status: '1', reports: [report(2)] } });
    const base = s.responder;
    s.responder = r => (r.url.includes('/SA/AppReportLink?') ? answer : base(r));
    const { app } = await makeApp(s);
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    await app.refreshReports();
    const openURL = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
    try {
      const r = render(app, 'Home', { tab: 'reports' });
      await act(async () => undefined);
      const press = () => r.root.findAll(n => n.props.testID === 'report-open-' + ZED_ID && typeof n.props.onPress === 'function')[0]!.props.onPress();
      await act(async () => press());
      expect(openURL).toHaveBeenCalledWith('https://zed.test/Consultancy/report/link?t=signed');
      const link = s.requests.find(x => x.url.includes('/SA/AppReportLink?'))!;
      expect(link.url).toContain('milestone=2');
      expect(link.headers?.[APP_TOKEN_HEADER]).toBe('tok-a');

      // An earlier milestone kept as a PDF: no browser, the PDF from SA/AppReport.
      openURL.mockClear();
      answer = { status: '1', stored: true };
      const download = jest.spyOn(zedDevice(), 'downloadFile');
      await act(async () => press());
      expect(openURL).not.toHaveBeenCalled();
      expect(download).toHaveBeenCalledWith(expect.stringContaining(`SA/AppReport?zedId=${ZED_ID}&certificationType=Silver&milestone=2`), expect.any(String), 'tok-a');
      download.mockRestore();
    } finally {
      openURL.mockRestore();
    }
  });

  it('a report the portal refuses says to sign in again and never signs the user out (2026-12-01)', async () => {
    const report = {
      zedId: ZED_ID, certificationType: 'Silver', enterpriseName: 'Unit', milestone: 2, reportAvailable: true,
      reportPath: `SA/AppReport?zedId=${ZED_ID}&certificationType=Silver&milestone=2`, reportLinkPath: `SA/AppReportLink?zedId=${ZED_ID}&certificationType=Silver&milestone=2`,
    };
    const s = server({ Reports: { status: '1', reports: [report] } });
    // The portal answers 401 (it cannot read the app token); it used to sign the user out.
    const inner = s.fetch;
    s.fetch = async (url: string, init?: RequestInit) =>
      url.includes('/SA/AppReport') ? ({ ok: false, status: 401, statusText: 'Unauthorized', text: async () => '' } as Response) : inner(url, init);
    const { app } = await makeApp(s);
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    await app.refreshReports();
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const r = render(app, 'Home', { tab: 'reports' });
    await act(async () => undefined);
    await act(async () => r.root.findAll(n => n.props.testID === 'report-open-' + ZED_ID && typeof n.props.onPress === 'function')[0]!.props.onPress());
    expect(app.session.expiredMessage).toBeNull();
    expect(app.session.appToken).toBe('tok-a');
    expect(alert.mock.calls.some(c => c.join(' ').includes('could not be opened with your current sign-in'))).toBe(true);
    alert.mockRestore();
  });

  it('the case detail lists the milestones and opens the current one', async () => {
    const { app } = await makeApp(server());
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    const r = render(app, 'CaseDetail', { key: `${ZED_ID}|Silver` });
    await act(async () => undefined);
    expect(byTestId(r, 'milestone-1')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['Milestone 2', 'Locked', 'Open Milestone 1']));
    await act(async () => handler(r, 'open-milestone').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'assessment-options')).toHaveLength(1);
  });

  it('Clear data is on the case card only: it opens the section-wise sheet (2026-11-18), Remove everything takes the case off the phone', async () => {
    const { app } = await makeApp(server());
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    await openAssessment(app, unit(), true);
    app.closeAssessment();
    const r = render(app, 'Home');
    await act(async () => undefined);
    await act(async () => handler(r, 'clean-' + ZED_ID).props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'clear-data')).toHaveLength(1);
    // Only the downloaded allocation is on the phone: nothing unsynced, so no typed confirmation.
    expect(byTestId(r, 'clear-row-allocation')).toHaveLength(1);
    expect(byTestId(r, 'clear-unsynced-warning')).toHaveLength(0);
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    await act(async () => handler(r, 'clear-everything').props.onPress());
    expect(byTestId(r, 'clear-type')).toHaveLength(0);
    await act(async () => handler(r, 'clear-everything-confirm').props.onPress());
    await act(async () => undefined);
    toast.mockRestore();
    expect(await app.storedAssessment(ZED_ID)).toBeNull();
    expect(byTestId(r, 'clean-' + ZED_ID)).toHaveLength(0);
    // Not on the milestone page.
    await openAssessment(app, unit(), true);
    const m = render(app, 'AssessmentOptions', { userType: 1, allottedParamsAvailable: true });
    await act(async () => undefined);
    expect(byTestId(m, 'option-clear-data')).toHaveLength(0);
  });

  it('the login page forwards a signed-in consultant to the dashboard (end of a milestone visit)', async () => {
    const { app } = await makeApp(server());
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    const r = render(app, 'Login');
    await act(async () => undefined);
    expect(byTestId(r, 'home')).toHaveLength(1);
  });

  it("a co-consultant before the lead's allocation is told it is pending", async () => {
    const { app } = await makeApp(server());
    await app.saveDetails({ ...allocationAnswer(), userType: 2 }, SA_ID, ZED_ID);
    const r = render(app, 'CompanyProfile', { userType: 2, allottedParamsAvailable: false });
    expect(texts(r)).toContain("Waiting for the Lead Consultant's allocation");
    await act(async () => handler(r, 'option-diagnostic-study').props.onPress());
    expect(byTestId(r, 'alert-message')).toHaveLength(1);
  });
});

describe('portfolio and milestone helpers', () => {
  it('a scheduled case shows In Progress once started on the phone: the lead allocation, a punch-in or a section (2026-12-04)', () => {
    const fresh = loginAnswer({ allottedParameters: null });
    expect(stageOf(unit(), fresh)).toBe('scheduled');
    expect(stageOf(unit(), loginAnswer())).toBe('inProgress');
    // A co-consultant only receives the allotted parameters: not started by that.
    expect(stageOf(unit(), loginAnswer({ userType: 2 }))).toBe('scheduled');
    expect(stageOf(unit(), loginAnswer({ userType: 2, attendanceData: { attendanceList: [{ time: 'Thursday, December 3, 2026 at 6:11:00 PM', attendanceType: 'LOGIN' }] } as never }))).toBe('inProgress');
  });

  it('counts, search, milestones and labels', () => {
    const list = [unit(), unit({ zedId: 'B', stage: 'inProgress' }), unit({ zedId: 'C', stage: 'closed' })];
    expect(counts(list)).toEqual({ total: 3, upcoming: 1, ongoing: 1, submitted: 0 });
    expect(matches(unit(), 'consultancy', 'All')).toBe(true);
    expect(matches(unit(), 'nothing', 'All')).toBe(false);
    expect(milestonesOf(unit({ milestones: null, milestone: 2 }))).toEqual([{ no: 2, status: 'current' }]);
    expect(milestoneLabel(4)).toBe('Technology Upgradation');
  });

  it('the sections of each milestone and the progress', () => {
    const m1 = loginAnswer();
    expect(milestoneSections(m1, false).map(s => s.id)).toContain('diagnostic-study');
    expect(milestoneProgress(m1)).toMatchObject({ done: 0, total: 11 });
    expect(milestoneSections(loginAnswer({ milestone: 2 }), false).map(s => s.id)).toContain('progress-review');
    expect(milestoneSections(tuAnswer(), false).map(s => s.id)).toEqual(['attendance', 'site-photos', 'open-meeting', 'technology-upgradation']);
    // Sent sections stay as completed (the legacy list dropped them), so the progress counts them.
    const opened = milestoneSections(loginAnswer({ isOpenMeetingSubmitted: true, isSiteTourSubmitted: true }), false);
    expect(opened.filter(s => s.submitted).map(s => s.id)).toEqual(['site-photos', 'open-meeting', 'site-tour']);
    expect(milestoneProgress(loginAnswer({ isOpenMeetingSubmitted: true, isSiteTourSubmitted: true }))).toMatchObject({ done: 3, total: 11 });
  });

  // 2026-12-01: the user's exact milestone 2 lists; milestones 1 and 3 unchanged.
  it("milestone 2: the lead's and the co-consultant's exact sections", () => {
    expect(milestoneSections(loginAnswer({ milestone: 2 }), false).map(s => s.label)).toEqual([
      'Parameter Allocation',
      'Attendance',
      'Site Photos',
      'Opening Meeting',
      'Training on Handholding Implementation Plan',
      'Progress Review 1',
      'Closing Meeting',
      'Sync Data',
    ]);
    // 2026-12-17: the Training on Handholding Implementation Plan is the lead's only.
    expect(milestoneSections(loginAnswer({ milestone: 2, userType: 2 }), false).map(s => s.label)).toEqual([
      'Attendance',
      'Progress Review 1',
      'Sync Data',
      'Final Submission',
    ]);
    expect(milestoneSections(loginAnswer({ milestone: 2 }), false).map(s => s.id)).not.toContain('basic-info');
  });

  it('milestone 1: the lead\'s list unchanged; the co-consultant has no site tour (2026-12-01)', () => {
    expect(milestoneSections(loginAnswer(), false).map(s => s.id)).toEqual([
      'attendance',
      'site-photos',
      'open-meeting',
      'site-tour',
      'training-on-zed',
      'basic-info',
      'diagnostic-study',
      'handholding-action-plan',
      'technology-intervention',
      'training-on-handholding',
      'closing-meeting',
    ]);
    expect(milestoneSections(loginAnswer({ userType: 2 }), false).map(s => s.label)).toEqual([
      'Attendance',
      'Baseline Diagnostic Study',
      'Handholding Action Plan',
      'Suggestion for Technology Intervention',
      'Final Submission',
    ]);
    expect(milestoneSections(loginAnswer({ userType: 2 }), false).filter(s => !s.mandatory).map(s => s.id)).toEqual(['handholding-action-plan', 'technology-intervention']);
    expect(milestoneSections(tuAnswer(), false).map(s => s.id)).toEqual(['attendance', 'site-photos', 'open-meeting', 'technology-upgradation']);
  });

  it('milestone 3: the lead\'s and the co-consultant\'s exact sections (2026-12-01)', () => {
    expect(milestoneSections(loginAnswer({ milestone: 3 }), false).map(s => s.label)).toEqual([
      'Parameter Allocation',
      'Attendance',
      'Site Photos',
      'Opening Meeting',
      'Site Tour',
      'Basic Information',
      'Progress Review 2',
      'Owner Video Byte',
      'Closing Meeting',
      'Sync Data',
    ]);
    expect(milestoneSections(loginAnswer({ milestone: 3, userType: 2 }), false).map(s => s.label)).toEqual([
      'Attendance',
      'Progress Review 2',
      'Sync Data',
      'Final Submission',
    ]);
    expect(milestoneProgress(loginAnswer({ milestone: 3 }))).toMatchObject({ total: 10 });
    expect(milestoneProgress(loginAnswer({ milestone: 3, userType: 2 }))).toMatchObject({ total: 4 });
  });

  it('milestone 3: the Owner Video Byte section\'s status', () => {
    const status = (over: Partial<ReturnType<typeof loginAnswer>>) => milestoneSections(loginAnswer({ milestone: 3, ...over }), false).find(s => s.id === 'owner-video')!;
    expect(status({}).status).toBeNull();
    expect(status({ ownerVideo: { status: Status.IN_PROGRESS, name: 'M. R. Shah' } }).status).toBe('In Progress');
    expect(status({ ownerVideo: { status: Status.COMPLETED, videoPath: '/v.mp4' } }).status).toBe('Completed');
    expect(status({ ownerVideo: { status: Status.COMPLETED, videoPath: '/v.mp4' } }).submitted).toBeUndefined();
    // Synced (on this phone, or the server says so): completed, and it does not open again.
    expect(status({ isOwnerVideoSubmitted: true })).toMatchObject({ status: 'Completed', submitted: true });
    expect(status({ ownerVideo: { status: Status.SUBMITTED } })).toMatchObject({ status: 'Completed', submitted: true });
  });

  it('milestone 2: Parameter Allocation and Sync Data statuses and the progress', () => {
    const status = (d: ReturnType<typeof loginAnswer>, id: string, unsynced?: boolean) => milestoneSections(d, false, { unsynced }).find(s => s.id === id)?.status ?? null;
    // The allocation is completed once sent (every parameter allotted), pending before.
    expect(status(loginAnswer({ milestone: 2 }), 'parameter-allocation')).toBe('Completed');
    expect(status(loginAnswer({ milestone: 2, allottedParameters: null }), 'parameter-allocation')).toBeNull();
    // Sync Data: pending while unknown or unsynced, and on a case with no work done yet; completed once nothing is left.
    const opened = loginAnswer({ milestone: 2, isOpenMeetingSubmitted: true });
    expect(status(opened, 'sync-data')).toBeNull();
    expect(status(opened, 'sync-data', true)).toBeNull();
    expect(status(opened, 'sync-data', false)).toBe('Completed');
    expect(status(loginAnswer({ milestone: 2 }), 'sync-data', false)).toBeNull();
    // The progress follows the list: 8 sections for the lead, 5 for a co-consultant.
    expect(milestoneProgress(loginAnswer({ milestone: 2 }))).toMatchObject({ done: 1, total: 8, worked: 0 });
    expect(milestoneProgress(opened, false, { unsynced: false })).toMatchObject({ done: 4, total: 8, worked: 2 });
    expect(milestoneProgress(loginAnswer({ milestone: 2, userType: 2 }), false, { unsynced: false })).toMatchObject({ done: 0, total: 4, worked: 0 });
  });
});

describe('the case card dates (2026-12-04)', () => {
  it('shows the visit range chosen at the allotment, else the assessment date', () => {
    expect(visitRange({ assessmentDate: '2026-11-16T09:00:00', visitFromDate: '2026-11-16T00:00:00', visitToDate: '2026-11-18T00:00:00' })).toBe('16 – 18 Nov 2026');
    expect(visitRange({ assessmentDate: '2026-11-16T09:00:00' })).toBe('16 Nov 2026');
  });
});

// 2026-12-14 (the user): a visit allotted for tomorrow cannot start today.
describe('scheduledAhead', () => {
  const now = new Date(2026, 11, 14, 18, 30);
  it('holds a visit scheduled for a later day', () => {
    expect(scheduledAhead('2026-12-15T00:00:00', now)).toBe(true);
    expect(scheduledAhead('2027-01-02T00:00:00', now)).toBe(true);
  });
  it('lets a visit start on its day or after, and without a date', () => {
    expect(scheduledAhead('2026-12-14T00:00:00', now)).toBe(false);
    expect(scheduledAhead('2026-12-01T10:00:00', now)).toBe(false);
    expect(scheduledAhead(null, now)).toBe(false);
    expect(scheduledAhead('', now)).toBe(false);
  });
});

// 2027-01-02 (row 130, the user's "Yes, please go ahead"): as rule 72 in the site assessor app.
describe('a milestone the co-consultant has finally submitted', () => {
  const ID = 'ZEDRNCS0009';
  const finished = unit({ zedId: ID, stage: 'submitted', statusLabel: 'Submitted', canOpen: false, userType: 2, certificationStatus: 9 });

  it('does not open, also when a copy is still on the phone; everyone else as before', () => {
    expect(canOpenCase(finished, false)).toBe(false);
    expect(canOpenCase(finished, true)).toBe(false);
    expect(counts([finished])).toEqual({ total: 1, upcoming: 0, ongoing: 0, submitted: 1 });
    expect(canOpenCase(unit({ stage: 'inProgress', userType: 2, certificationStatus: 9 }), false)).toBe(true);
    expect(canOpenCase(unit({ stage: 'submitted', canOpen: false, userType: 1, certificationStatus: 13 }), true)).toBe(true);
  });

  it('is out of Active and has no View button in the case list', async () => {
    const { app } = await makeApp(server({ SignIn: signInAnswer({ assessments: [finished, unit()] }), Assessments: { status: '1', assessments: [finished, unit()] } }));
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    const r = render(app, 'Home', { tab: 'assessments' });
    await act(async () => {
      await new Promise(res => setTimeout(res, 50));
    });
    expect(byTestId(r, `assessment-${ZED_ID}`).length).toBeGreaterThan(0);
    expect(byTestId(r, `assessment-${ID}`)).toHaveLength(0);
    act(() => handler(r, 'filter-all').props.onPress());
    expect(byTestId(r, `assessment-${ID}`).length).toBeGreaterThan(0);
    expect(byTestId(r, `view-${ID}`)).toHaveLength(0);
    expect(byTestId(r, `view-${ZED_ID}`).length).toBeGreaterThan(0);
  });
});
