import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice, type PhotoData } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { loadCaseData, planClear } from '../src/clearData';
import { openAssessment, signIn } from '../src/flows/login';
import { COMPLETED, type AssessmentDetails } from '../src/models';
import type { AssessmentSummary } from '../src/portfolio';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

/**
 * 2026-12-04, the user on Clear data (the same in ZED SA as in ZED Consultant): the steps before the opening meeting can be
 * cleared and done again until the meeting is held; after it they are shown locked. Punching out and in again still works.
 */

type R = ReactTestRenderer.ReactTestRenderer;
const ID = SA_ID + ZED_ID;
const OWNER = ZED_ID + SA_ID;
const mounted: R[] = [];

const unit = (): AssessmentSummary => ({ zedId: ZED_ID, certificationType: 'Silver', enterpriseName: 'RN Test Enterprise', stage: 'inProgress', canOpen: true, userType: 1 });

function server(held: boolean) {
  return new FakeServer(r => {
    const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
    if (name === 'SignIn') return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID, name: 'RN Lead Assessor' }, assessments: [unit()] };
    if (name === 'Assessment') return { ...loginAnswer({ isOpenMeetingSubmitted: held } as Partial<AssessmentDetails>), appToken: 'tok-u' };
    return { status: '1' };
  });
}

const stored = (photoId: string): PhotoData => ({ photoId, photo: 'P'.repeat(800), photoPath: `/files/${photoId}.jpg`, associatedId: OWNER, status: 0, isPdf: false });
const ref = (p: PhotoData): PhotoData => ({ ...p, photo: null });

/** Opened online; today's punch-in (sent) with its selfie; a parameter answered on the phone. */
async function opened(held: boolean) {
  const fake = server(held);
  const { app } = await makeApp(fake);
  await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
  expect((await openAssessment(app, unit(), true)).kind).toBe('open');
  await app.photos.insert(stored('self-1'));
  const d = app.details!;
  d.attendanceData = { attendanceList: [{ ...newAttendance(ref(stored('self-1')), 'LOGIN', new Date(Date.now() - 2 * 3_600_000)), isSubmitted: true }] };
  d.openMeetingParticipants = [{ name: 'MD', designation: 'Owner' }];
  const p1 = d.allottedParameters![0]!;
  Object.assign(p1.requirements![0]!, { conformance: 'Yes', comments: 'Seen on site' });
  p1.status = COMPLETED;
  await app.update();
  return { app, fake };
}

function render(app: SaApp, name: string) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name }} />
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

describe('ZED SA Clear data and the opening meeting', () => {
  beforeEach(() => {
    jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('before the meeting: the steps before it are tickable and clear; attendance is punched in again', async () => {
    const { app, fake } = await opened(false);
    const sections = await app.dataSections(ZED_ID);
    for (const id of ['allocation', 'attendance', 'open-meeting']) expect(sections.find(x => x.id === id)!.locked).toBeUndefined();
    expect(await app.clearSections(ZED_ID, ['attendance', 'open-meeting'])).toBe(true);
    expect(app.details!.attendanceData!.attendanceList).toEqual([]);
    expect(app.details!.openMeetingParticipants).toBeUndefined();

    const r = render(app, 'Attendance');
    await act(async () => undefined);
    await press(r, 'punch-in');
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await press(r, 'punch-selfie');
    await press(r, 'punch-turned');
    await press(r, 'punch-done');
    expect(fake.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGIN');
    expect(app.details!.attendanceData!.attendanceList.map(a => a.attendanceType)).toEqual(['LOGIN']);
  });

  it('after the meeting: locked with the note; clearSections and planClear leave them; a parameter still clears', async () => {
    const { app } = await opened(true);
    const by = Object.fromEntries((await app.dataSections(ZED_ID)).map(x => [x.id, x]));
    for (const id of ['allocation', 'attendance', 'open-meeting']) expect(by[id]).toMatchObject({ locked: true, note: 'Locked · opening meeting submitted' });
    expect(by['parameter:9101']!.locked).toBeUndefined();
    const plan = planClear(await loadCaseData(app, SA_ID, ZED_ID, app.details), ['allocation', 'attendance', 'open-meeting']);
    expect(plan.photos).toEqual([]);
    expect(plan.jobKinds).toEqual([]);

    expect(await app.clearSections(ZED_ID, ['allocation', 'attendance', 'open-meeting', 'parameter:9101'])).toBe(true);
    const row = (await app.store.load(ID))!;
    expect(row.allottedParameters).toHaveLength(2);
    expect(row.attendanceData!.attendanceList).toHaveLength(1);
    expect(row.openMeetingParticipants).toHaveLength(1);
    expect(row.allottedParameters![0]!.requirements![0]!.conformance).toBeUndefined();
    expect(await app.photos.get('self-1')).not.toBeNull();
  });

  it('after the meeting, the sheet: locked rows not tickable; Remove everything keeps the steps before the meeting', async () => {
    const { app } = await opened(true);
    app.closeAssessment();
    const r = render(app, 'Home');
    await act(async () => undefined);
    await press(r, 'clean-' + ZED_ID);
    expect(byTestId(r, 'clear-locked-attendance')).toHaveLength(1);
    expect(disabled(r, 'clear-row-attendance')).toBe(true);
    expect(handler(r, 'clear-row-attendance')).toBeUndefined();
    const total = (await app.dataSections(ZED_ID)).filter(x => !x.locked).length;
    await press(r, 'clear-select-all');
    expect(texts(r)).toContain(`${total} of ${total} selected`);
    await press(r, 'clear-everything');
    expect(texts(r)).toContain('The steps before the Opening Meeting stay: the meeting is submitted.');
    const input = r.root.findAll(n => n.props.testID === 'clear-type' && typeof n.props.onChangeText === 'function')[0];
    if (input) await act(async () => input.props.onChangeText('CLEAR'));
    await press(r, 'clear-everything-confirm');
    const row = (await app.store.load(ID))!;
    expect(row.attendanceData!.attendanceList).toHaveLength(1);
    expect(row.allottedParameters).toHaveLength(2);
    expect(row.allottedParameters![0]!.requirements![0]!.conformance).toBeUndefined();
  });

  it('punching is never locked: punch out, then punch in again after the opening meeting', async () => {
    const { app, fake } = await opened(true);
    await app.clearSections(ZED_ID, ['attendance']);
    const r = render(app, 'Attendance');
    await act(async () => undefined);
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await press(r, 'punch-out');
    await press(r, 'punch-selfie');
    await press(r, 'punch-turned');
    await press(r, 'punch-done');
    expect(fake.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGOUT');
    await press(r, 'punch-in');
    await press(r, 'punch-selfie');
    await press(r, 'punch-turned');
    await press(r, 'punch-done');
    expect(fake.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGIN');
    expect(app.details!.attendanceData!.attendanceList.map(a => a.attendanceType)).toEqual(['LOGIN', 'LOGOUT', 'LOGIN']);
    expect(app.details!.isOpenMeetingSubmitted).toBe(true);
  });
});
