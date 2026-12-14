import React from 'react';
import { Alert, ToastAndroid, type AlertButton } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice, type PhotoData } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { planClear, loadCaseData } from '../src/clearData';
import { openAssessment, signIn } from '../src/flows/login';
import { readMeetingDraft, saveMeetingDraft, saveSitePhotos } from '../src/flows/submissions';
import { milestoneSections } from '../src/milestone';
import { actionPlanFinishedOnServer, allowCloseMeetingCapturing, allowCloseMeetingSubmission, applyServerAllocation, SITE_EXTERIOR_PHOTO, SITE_INTERIOR_PHOTO, Status, type AssessmentDetails, type ConsultantPhoto } from '../src/models';
import type { AssessmentSummary } from '../src/portfolio';
import { FakeServer, makeApp } from './helpers/harness';
import { CO_ID, loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

/**
 * 2026-12-04, the user on Clear data: "The section before opening meeting can be cleared and capture again. After opening
 * meeting it should be disabled." With item 1 (re-allocation until the opening meeting) and the confirmation that punching
 * out and in again still works after the meeting (Clear data locks only the clearing).
 */

type R = ReactTestRenderer.ReactTestRenderer;
const ID = SA_ID + ZED_ID;
const OWNER = ZED_ID + SA_ID;
const mounted: R[] = [];

const unit = (): AssessmentSummary => ({ zedId: ZED_ID, certificationType: 'Silver', enterpriseName: 'RN Unit', stage: 'inProgress', canOpen: true, userType: 1, milestone: 1 });

/** The lead's list before the opening meeting: every parameter with its consultant (the server's new field). */
const everyParameter = [
  { parameterId: '9101', parameterName: 'Test Parameter One', parameterCode: '1', isExcemptedFromSa: false, assigneeId: SA_ID, assigneeName: 'RN Lead Consultant' },
  { parameterId: '9102', parameterName: 'Test Parameter Two', parameterCode: '2', isExcemptedFromSa: false, assigneeId: SA_ID, assigneeName: 'RN Lead Consultant' },
];

/** The server's answers; `held` says whether it has the opening meeting. */
function server(held: boolean) {
  const s = { held, fake: null as unknown as FakeServer };
  s.fake = new FakeServer(r => {
    const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
    if (name === 'SignIn') return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID, name: 'RN Lead Consultant' }, assessments: [unit()] };
    if (name === 'Assessment')
      return { ...loginAnswer({ isOpenMeetingSubmitted: s.held, inputParameters: s.held ? null : everyParameter } as Partial<AssessmentDetails>), appToken: 'tok-u' };
    return { status: '1' };
  });
  return s;
}

const stored = (photoId: string): PhotoData => ({ photoId, photo: 'P'.repeat(800), photoPath: `/files/${photoId}.jpg`, associatedId: OWNER, status: 0, isPdf: false });
const ref = (p: PhotoData): ConsultantPhoto => ({ ...p, photo: null });
const hoursAgo = (h: number) => new Date(Date.now() - h * 3_600_000);

/** Signed in and the case opened online; today's punch-in (sent) with its selfie, the SA date already come. */
async function opened(held: boolean) {
  const s = server(held);
  const { app } = await makeApp(s.fake);
  await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
  expect((await openAssessment(app, unit(), true)).kind).toBe('open');
  await app.photos.insert(stored('self-1'));
  const d = app.details!;
  d.companyProfile = { ...(d.companyProfile ?? {}), saDate: new Date(Date.now() - 86_400_000).toISOString() } as never;
  d.attendanceData = { attendanceList: [{ ...newAttendance(ref(stored('self-1')), null, 'LOGIN', hoursAgo(2)), isSubmitted: true }] };
  await app.update();
  return { app, s };
}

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

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
const press = async (r: R, id: string) => {
  const node = handler(r, id);
  if (!node) throw new Error(`nothing to press: ${id}`);
  await act(async () => node.props.onPress());
  await act(async () => undefined);
};
const disabled = (r: R, id: string) => !!r.root.findAll(n => n.props.testID === id && n.props.accessibilityState)[0]!.props.accessibilityState.disabled;
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));

const sitePhoto = (name: string, photoId: string) => ({ photoId, photo: 'S'.repeat(400), type: 0, name });

describe('Clear data before the opening meeting: cleared, then done again', () => {
  let alert: jest.SpyInstance;
  let toast: jest.SpyInstance;
  beforeEach(() => {
    alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('the pre-meeting sections are tickable; a cleared allocation comes back online and the lead re-allocates it', async () => {
    const { app, s } = await opened(false);
    const sections = await app.dataSections(ZED_ID);
    for (const id of ['allocation', 'attendance']) expect(sections.find(x => x.id === id)!.locked).toBeUndefined();
    expect(await app.clearSections(ZED_ID, ['allocation'])).toBe(true);
    expect((await app.store.load(ID))!.allottedParameters).toBeUndefined();

    // Back online: the parameters again, with the lead's list to change them.
    app.closeAssessment();
    expect((await openAssessment(app, unit(), true)).kind).toBe('open');
    expect(app.details!.allottedParameters).toHaveLength(2);
    expect(app.details!.inputParameters).toHaveLength(2);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(1);

    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    expect(texts(r)).toContain('Tap to re-allocate before the Opening Meeting');
    await press(r, 'start-alloc-button');
    expect(byTestId(r, 'allocation')).toHaveLength(1);
    expect(texts(r)).toContain('2 of 2 allotted');
    // Parameter 2 to the co-consultant, then Save: the re-allocation is confirmed first.
    await press(r, 'param-1-assignee');
    await press(r, `pick-${CO_ID}`);
    await press(r, 'picker-assign');
    alert.mockImplementation((title, _m, buttons?: AlertButton[]) => {
      if (title === 'Re-allocate parameters?') buttons?.find(b => b.text === 'Re-allocate')?.onPress?.();
    });
    await press(r, 'submit-allocation');
    await act(async () => undefined);
    expect(s.fake.last('SubmitAllocation')!.json!.allocatedParameters).toEqual([
      expect.objectContaining({ parameterId: '9101', assigneeId: SA_ID }),
      expect.objectContaining({ parameterId: '9102', assigneeId: CO_ID }),
    ]);
    expect(toast).toHaveBeenCalledWith('Parameters re-allocated', expect.anything());
    expect(byTestId(r, 'allocation')).toHaveLength(0);
  });

  it('cleared site photos and opening meeting draft: Site Photos is to capture again, then the meeting opens again', async () => {
    const { app } = await opened(false);
    const request = { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 };
    expect(await saveSitePhotos(app, { ...request }, sitePhoto(SITE_EXTERIOR_PHOTO, 'ext-1'), sitePhoto(SITE_INTERIOR_PHOTO, 'int-1'))).toBe(true);
    saveMeetingDraft(app, { draftOf: 'open', participants: [{ name: 'MD', designation: 'Owner' }], inputComment: 'Agenda' });
    const section = (await app.dataSections(ZED_ID)).find(x => x.id === 'open-meeting')!;
    expect(section).toMatchObject({ unsent: true });
    expect(section.locked).toBeUndefined();

    expect(await app.clearSections(ZED_ID, ['open-meeting'])).toBe(true);
    expect(await app.store.meeting(ID, true)).toBeNull();
    expect(readMeetingDraft(app, 'open')).toBeNull();
    expect(milestoneSections(app.details!, false).find(x => x.id === 'site-photos')!.status).toBeNull();

    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    // The meeting waits for the site photos again; Site Photos opens to capture them.
    await press(r, 'option-open-meeting');
    expect(byTestId(r, 'meeting')).toHaveLength(0);
    expect(toast).toHaveBeenCalled();
    await press(r, 'option-site-photos');
    expect(byTestId(r, 'site-images')).toHaveLength(1);
    act(() => mounted.splice(0).forEach(x => x.unmount()));

    // Captured again: the meeting opens.
    expect(await saveSitePhotos(app, { ...request }, sitePhoto(SITE_EXTERIOR_PHOTO, 'ext-2'), sitePhoto(SITE_INTERIOR_PHOTO, 'int-2'))).toBe(true);
    const again = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    await press(again, 'option-open-meeting');
    expect(byTestId(again, 'meeting')).toHaveLength(1);
  });

  it('cleared attendance: punched in again from the Attendance screen', async () => {
    const { app, s } = await opened(false);
    expect(await app.clearSections(ZED_ID, ['attendance'])).toBe(true);
    expect(app.details!.attendanceData!.attendanceList).toEqual([]);
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    await press(r, 'option-attendance');
    expect(byTestId(r, 'attendance')).toHaveLength(1);
    await press(r, 'punch-in');
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await press(r, 'attendance-selfie');
    await press(r, 'attendance-turned');
    await press(r, 'punch-done');
    expect(s.fake.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGIN');
    expect(app.details!.attendanceData!.attendanceList.map(a => a.attendanceType)).toEqual(['LOGIN']);
  });
});

describe('Clear data after the opening meeting: the sections before it are locked', () => {
  let alert: jest.SpyInstance;
  let toast: jest.SpyInstance;
  beforeEach(() => {
    alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  /** The meeting is on the server; a diagnostic study is being captured on the phone. */
  async function held() {
    const out = await opened(true);
    const d = out.app.details!;
    d.openMeetingParticipants = [{ name: 'MD', designation: 'Owner' }];
    d.baselineDiagnosticStudyData = { status: Status.IN_PROGRESS, parameters: JSON.parse(JSON.stringify(d.allottedParameters)) };
    await out.app.update();
    return out;
  }

  it('listed locked with the note; planClear and clearSections leave them, the other sections still clear', async () => {
    const { app } = await held();
    const sections = await app.dataSections(ZED_ID);
    const by = Object.fromEntries(sections.map(x => [x.id, x]));
    for (const id of ['allocation', 'attendance', 'open-meeting']) expect(by[id]).toMatchObject({ locked: true, note: 'Locked · opening meeting submitted' });
    expect(by['diagnostic-study']!.locked).toBeUndefined();

    const plan = planClear(await loadCaseData(app, SA_ID, ZED_ID, app.details), ['allocation', 'attendance', 'open-meeting']);
    expect(plan.photos).toEqual([]);
    expect(plan.openMeeting).toBe(false);
    expect(plan.jobKinds).toEqual([]);

    expect(await app.clearSections(ZED_ID, ['allocation', 'attendance', 'open-meeting', 'diagnostic-study'])).toBe(true);
    const row = (await app.store.load(ID))!;
    expect(row.allottedParameters).toHaveLength(2);
    expect(row.attendanceData!.attendanceList).toHaveLength(1);
    expect(row.openMeetingParticipants).toHaveLength(1);
    expect(row.isOpenMeetingSubmitted).toBe(true);
    expect(row.baselineDiagnosticStudyData).toBeUndefined();
    expect(await app.photos.get('self-1')).not.toBeNull();
  });

  it('the sheet: locked rows are not tickable, Select all takes the others, Remove everything keeps the locked ones', async () => {
    const { app } = await held();
    app.closeAssessment();
    const r = render(app, 'Home');
    await act(async () => undefined);
    await press(r, 'clean-' + ZED_ID);
    expect(byTestId(r, 'clear-locked-attendance')).toHaveLength(1);
    expect(disabled(r, 'clear-row-attendance')).toBe(true);
    expect(handler(r, 'clear-row-attendance')).toBeUndefined();
    const total = (await app.dataSections(ZED_ID)).filter(x => !x.locked).length;
    expect(texts(r)).toContain(`0 of ${total} selected`);
    await press(r, 'clear-select-all');
    expect(texts(r)).toContain(`${total} of ${total} selected`);

    await press(r, 'clear-everything');
    expect(texts(r)).toContain('The sections before the Opening Meeting stay: the meeting is submitted.');
    const input = r.root.findAll(n => n.props.testID === 'clear-type' && typeof n.props.onChangeText === 'function')[0];
    if (input) await act(async () => input.props.onChangeText('CLEAR'));
    await press(r, 'clear-everything-confirm');
    const row = (await app.store.load(ID))!;
    expect(row).not.toBeNull();
    expect(row.attendanceData!.attendanceList).toHaveLength(1);
    expect(row.allottedParameters).toHaveLength(2);
    expect(row.baselineDiagnosticStudyData).toBeUndefined();
    expect(toast).toHaveBeenCalledWith('Case data removed from the phone', expect.anything());
    void alert;
  });

  it('punching is never locked: punch out, then punch in again after the opening meeting', async () => {
    const { app, s } = await held();
    // Clear data was tried on the attendance: nothing changed.
    await app.clearSections(ZED_ID, ['attendance']);
    const r = render(app, 'AssessmentOptions');
    await act(async () => undefined);
    await press(r, 'option-attendance');
    expect(byTestId(r, 'attendance')).toHaveLength(1);
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);

    await press(r, 'punch-out');
    await press(r, 'attendance-selfie');
    await press(r, 'attendance-turned');
    await press(r, 'punch-done');
    expect(s.fake.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGOUT');

    await press(r, 'punch-in');
    await press(r, 'attendance-selfie');
    await press(r, 'attendance-turned');
    await press(r, 'punch-done');
    expect(s.fake.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGIN');
    expect(app.details!.attendanceData!.attendanceList.map(a => a.attendanceType)).toEqual(['LOGIN', 'LOGOUT', 'LOGIN']);
    expect(app.details!.isOpenMeetingSubmitted).toBe(true);
  });
});

describe('Re-allocation and the action plan from the server (models)', () => {
  it('applyServerAllocation: before the meeting the server allocation replaces the phone one, keeping the work of a parameter that stays', () => {
    const phone = loginAnswer();
    phone.allottedParameters![0]!.requirements![0]!.conformance = 'Yes';
    const fresh = loginAnswer({ allottedParameters: [loginAnswer().allottedParameters![0]!], inputParameters: everyParameter } as Partial<AssessmentDetails>);
    expect(applyServerAllocation(phone, fresh)).toBe(true);
    expect(phone.allottedParameters).toHaveLength(1);
    expect(phone.allottedParameters![0]!.requirements![0]!.conformance).toBe('Yes');
    expect(phone.inputParameters).toHaveLength(2);
    // After the meeting nothing moves.
    const after = loginAnswer({ isOpenMeetingSubmitted: true });
    expect(applyServerAllocation(after, fresh)).toBe(false);
    expect(after.allottedParameters).toHaveLength(2);
  });

  it('an action plan finished on the consultancy web portal lets the closing meeting and final submission through', () => {
    const plan = (all: boolean) => {
      const a = loginAnswer();
      a.allottedParameters!.forEach((p, i) => p.requirements!.forEach((r, j) => (r.plannedActivities = all || i + j === 0 ? ['Train the staff'] : [])));
      return a;
    };
    expect(actionPlanFinishedOnServer(plan(false))).toBe(false);
    expect(actionPlanFinishedOnServer(plan(true))).toBe(true);
    expect(actionPlanFinishedOnServer(loginAnswer({ allottedParameters: [] }))).toBe(false);

    const co = loginAnswer({ userType: 2, isOpenMeetingSubmitted: true });
    co.baselineDiagnosticStudyData = { status: Status.SUBMITTED, parameters: [] };
    expect(allowCloseMeetingCapturing(co)).toBe(false);
    expect(allowCloseMeetingSubmission(co)).toBe(false);
    co.handholdingActionPlanOnServer = true;
    expect(allowCloseMeetingCapturing(co)).toBe(true);
    expect(allowCloseMeetingSubmission(co)).toBe(true);
    expect(milestoneSections(co, false).find(x => x.id === 'handholding-action-plan')!.status).toBe('Completed');
  });

  it('an online open reads whether the plan is finished on the server', async () => {
    const answer = loginAnswer();
    answer.allottedParameters!.forEach(p => p.requirements!.forEach(r => (r.plannedActivities = ['From the web'])));
    const fake = new FakeServer(r => {
      const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
      if (name === 'SignIn') return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID }, assessments: [unit()] };
      if (name === 'Assessment') return { ...answer, appToken: 'tok-u' };
      return { status: '1' };
    });
    const { app } = await makeApp(fake);
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    await openAssessment(app, unit(), true);
    expect(app.details!.handholdingActionPlanOnServer).toBe(true);
  });
});
