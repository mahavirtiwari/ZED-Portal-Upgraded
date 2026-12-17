import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { C, ZIcon } from '../src/ui/zed';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { isEarlyPunchOut, newAttendance } from '../src/attendance';
import { useSubmissionSuccess } from '../src/screens/FinalCommentsScreen';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp, name = 'AssessmentOptions') {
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
const handler = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const textOf = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && (x.type as unknown) === 'Text')[0]!;
  return Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '');
};
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));

const flat = (style: unknown): Record<string, unknown> =>
  Array.isArray(style) ? Object.assign({}, ...style.flat(5).filter(Boolean).map(x => (typeof x === 'function' ? {} : x))) : ((style as Record<string, unknown>) ?? {});
/** The camera icons inside a node (ZIcon elements only, not their drawing parts). */
const cameras = (node: ReactTestRenderer.ReactTestInstance) => node.findAll(n => n.type === ZIcon && n.props.name === 'camera');

const at = (h: number, m: number) => {
  const d = new Date();
  d.setHours(h, m, 0, 0);
  return d;
};

async function appWith(entries: ReturnType<typeof newAttendance>[] = []) {
  const server = new FakeServer();
  const { app } = await makeApp(server);
  // The SA date has come (yesterday), so the attendance is not locked.
  await app.saveDetails(loginAnswer({ isOpenMeetingSubmitted: true }), SA_ID, ZED_ID);
  app.details!.companyProfile = { ...(app.details!.companyProfile ?? {}), saDate: new Date(Date.now() - 86_400_000).toISOString() } as never;
  app.details!.attendanceData!.attendanceList.push(...entries);
  return { app, server };
}

/** Opens Attendance from the milestone's section list. */
async function openAttendance(app: SaApp) {
  const r = render(app);
  await act(async () => undefined);
  if (byTestId(r, 'attendance').length === 0) await act(async () => handler(r, 'option-attendance').props.onPress());
  await act(async () => undefined);
  expect(byTestId(r, 'attendance')).toHaveLength(1);
  return r;
}

describe('Attendance (03a-03f): punch pairs, a selfie for every punch, the day log', () => {
  let alert: jest.SpyInstance;
  beforeEach(() => {
    alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('empty day: punch in opens the popup; submit is disabled without the selfie; with it the punch is sent', async () => {
    const { app, server } = await appWith();
    const r = await openAttendance(app);
    expect(texts(r)).toEqual(
      expect.arrayContaining(['Today is a scheduled activity day', 'No selfie yet — captured at punch-in', 'Working hours: --h --m', 'No punch pairs yet', 'No attendance recorded yet', 'Multiple punches allowed']),
    );
    expect(textOf(r, 'punch-in-value')).toBe('Tap to start');
    expect(textOf(r, 'punch-out-value')).toBe('--:-- --');

    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'punch-sheet')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['ATTENDANCE', 'Punch in', 'Starting punch pair 1 of today.', 'Selfie required', 'A geo-tagged selfie must be captured for every punch.', 'Capture selfie', 'Punch in & submit']));
    // The position is found by the phone when the popup opens.
    expect(texts(r)).toContain('28.6139, 77.209 · auto-detected');

    // One camera icon in the selfie box, and a dark filled Capture button in its middle.
    const box = byTestId(r, 'attendance-selfie-box')[0]!;
    expect(cameras(box)).toHaveLength(1);
    expect(flat(box.props.style).alignItems).toBe('center');
    expect(flat(byTestId(r, 'attendance-selfie')[0]!.props.style).backgroundColor).toBe(C.primaryDark);
    const captureText = r.root.findAll(n => (n.type as unknown) === 'Text' && n.props.children === 'Capture selfie')[0]!;
    expect(flat(captureText.props.style).color).toBe(C.tInverse);

    // Without the selfie: the button looks disabled and nothing is sent.
    const submitBefore = byTestId(r, 'punch-done')[0]!;
    expect(JSON.stringify(submitBefore.props.style)).toContain('#F1F3F6');
    await act(async () => handler(r, 'punch-done').props.onPress());
    expect(texts(r)).toContain('Please capture selfie');
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance'))).toHaveLength(0);

    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'attendance-turned').props.onPress());
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Selfie captured', 'Retake']));
    expect(byTestId(r, 'attendance-selfie-image')).toHaveLength(1);
    expect(cameras(byTestId(r, 'attendance-selfie-box')[0]!)).toHaveLength(0);
    expect(JSON.stringify(byTestId(r, 'punch-done')[0]!.props.style)).not.toContain('#F1F3F6');

    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    const sent = server.last('SubmitAttendance');
    expect(sent?.fields?.attendanceType).toBe('LOGIN');
    // 2026-12-14: the selfie and the head-turned second selfie (the server's liveness check).
    expect(sent?.files?.map(f => f.name)).toEqual(['files', 'turned']);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(1);
    expect(alert).toHaveBeenCalledWith('Alert', 'Data submitted successfully', expect.anything(), expect.anything());
  });

  it('second pair of the day: punch out closes pair 2; today\'s pairs, working hours and the milestone log', async () => {
    const yesterday = (h: number, m: number) => new Date(at(h, m).getTime() - 86_400_000);
    const { app, server } = await appWith([
      { ...newAttendance(null, null, 'LOGIN', yesterday(9, 5)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGOUT', yesterday(17, 42)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGIN', at(0, 18)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGOUT', at(4, 2)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGIN', at(5, 5)), isSubmitted: true },
    ]);
    const r = await openAttendance(app);
    expect(textOf(r, 'punch-in-value')).toBe('12:18 AM · recorded');
    expect(textOf(r, 'punch-out-value')).toBe('Tap to close pair 2');
    expect(texts(r)).toContain("TODAY'S PUNCH PAIRS · 2");
    expect(textOf(r, 'pair-1-hours')).toBe('3h 44m');
    expect(textOf(r, 'pair-2-hours')).toBe('Ongoing');
    expect(textOf(r, 'working-hours')).toBe('Working hours today: 3h 44m + ongoing');
    expect(texts(r)).toContain('MILESTONE ATTENDANCE LOG — 2 DAYS');
    expect(textOf(r, 'log-0-hours')).toBe('8h 37m');
    expect(textOf(r, 'log-0-status')).toBe('PRESENT');
    expect(textOf(r, 'log-1-status')).toBe('IN PROGRESS');
    expect(textOf(r, 'days-attended')).toBe('1 / 2');
    expect(textOf(r, 'days-summary')).toBe('1 complete · 1 in progress · Total 12h 21m');
    expect(texts(r)).toContain('50% attendance completed · Day 2 in progress');

    // The day log of today.
    await act(async () => handler(r, 'view-day-log').props.onPress());
    expect(byTestId(r, 'day-log-sheet')).toHaveLength(1);
    expect(textOf(r, 'day-log-sub')).toBe('2 punch pairs recorded · 1 ongoing');
    expect(textOf(r, 'day-log-total')).toBe('3h 44m');
    expect(textOf(r, 'day-log-day-total')).toBe('3h 44m + ongoing');
    expect(texts(r)).toEqual(expect.arrayContaining(['Punch pair 1', 'Punch pair 2', 'Closed', 'Ongoing', 'In 12:18 AM', 'Out 04:02 AM', 'Out —']));
    await act(async () => handler(r, 'day-log-close').props.onPress());
    expect(byTestId(r, 'day-log-sheet')).toHaveLength(0);

    // Punch out: its own popup and selfie.
    await act(async () => handler(r, 'punch-out').props.onPress());
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Punch out', 'Closing punch pair 2 of today.', 'Punch out & submit']));
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam2.jpg', tempPath: '/cache/cam2.jpg' } as never);
    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'attendance-turned').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGOUT');
    const list = app.details!.attendanceData!.attendanceList;
    expect(list).toHaveLength(6);
    expect(list[5]!.attendanceType).toBe('LOGOUT');
  });

  it('cancel drops the popup without a punch; a third pair can be started after closing two', async () => {
    const { app, server } = await appWith([
      { ...newAttendance(null, null, 'LOGIN', at(0, 10)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGOUT', at(1, 0)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGIN', at(1, 10)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGOUT', at(2, 0)), isSubmitted: true },
    ]);
    const r = await openAttendance(app);
    expect(textOf(r, 'punch-in-value')).toBe('Tap to start pair 3');
    expect(textOf(r, 'punch-out-value')).toBe('02:00 AM · recorded');
    expect(textOf(r, 'working-hours')).toBe('Working hours today: 1h 40m');
    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    expect(textOf(r, 'punch-sub')).toBe('Starting punch pair 3 of today.');
    await act(async () => handler(r, 'punch-cancel').props.onPress());
    expect(byTestId(r, 'punch-sheet')).toHaveLength(0);
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance'))).toHaveLength(0);
  });

  it('before the scheduled date the attendance is locked (11f)', async () => {
    const { app } = await appWith();
    app.details!.companyProfile = { ...(app.details!.companyProfile ?? {}), saDate: new Date(Date.now() + 5 * 86_400_000).toISOString() } as never;
    // The milestone does not push it before the date; open it directly.
    const r = render(app, 'Attendance');
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['No milestone activity today', 'Attendance actions are locked.', 'Not available — locked']));
    expect(byTestId(r, 'punch-in')).toHaveLength(0);
    expect(textOf(r, 'punch-in-value')).toBe('--:-- --');
  });
  // 2026-12-04 (the user): the punch selfie is matched with the registered photo on the server before the punch.
  async function popupWithSelfie(r: R) {
    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'attendance-turned').props.onPress());
    await act(async () => undefined);
  }

  it('face check: a mismatch clears the selfie and asks for a retake; the retaken selfie is punched with its number', async () => {
    const { app, server } = await appWith();
    const checks: Array<Record<string, unknown>> = [
      { status: '1', faceStatus: 'Mismatch', score: 0.1, attempt: 1, attemptsAllowed: 3, retake: true },
      { status: '1', faceStatus: 'Match', score: 0.7, attempt: 2, attemptsAllowed: 3, retake: false },
    ];
    server.responder = q => (q.url.endsWith('CheckFace') ? checks.shift() : { status: '1' });
    const r = await openAttendance(app);
    await popupWithSelfie(r);
    expect(texts(r)).toContain('Your selfie is matched with your registered photo for attendance');
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('CheckFace')!.fields).toEqual(expect.objectContaining({ saId: SA_ID, zedId: ZED_ID, attempt: '1' }));
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance'))).toHaveLength(0);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(0);
    expect(byTestId(r, 'attendance-selfie-image')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['Selfie does not match', 'Your selfie does not match your registered photo. Please retake it (attempt 2 of 3).']));

    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);

    await act(async () => handler(r, 'attendance-turned').props.onPress());

    await act(async () => undefined);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('CheckFace')!.fields!.attempt).toBe('2');
    expect(server.last('SubmitAttendance')!.fields).toEqual(expect.objectContaining({ attendanceType: 'LOGIN', faceAttempts: '2' }));
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(1);
  });

  // 2026-12-14 (the user: "Only the original picture captured from the camera ... not a computer or any screen"): after the
  // selfie the app asks at once for a second one with the head turned slightly; both go to the face check and the punch.
  it('liveness: the head-turned selfie is asked for, sent with the check, and a flat picture is asked again', async () => {
    const { app, server } = await appWith();
    const checks: Array<Record<string, unknown>> = [
      { status: '1', faceStatus: 'NotLive', score: 0.8, attempt: 1, attemptsAllowed: 3, retake: true },
      { status: '1', faceStatus: 'Match', score: 0.8, attempt: 2, attemptsAllowed: 3, retake: false },
    ];
    server.responder = q => (q.url.endsWith('CheckFace') ? checks.shift() : { status: '1' });
    const r = await openAttendance(app);
    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);

    // The prompt opens the camera for the second selfie.
    const prompt = alert.mock.calls.find(c => c[0] === 'Turn your head slightly')!;
    expect(prompt[1]).toBe('Now take a second selfie with your head turned slightly to the left or right. This shows the selfie is of a live person, not a photo.');
    expect(textOf(r, 'attendance-turned-state')).toBe('Head-turned selfie needed');
    expect(JSON.stringify(byTestId(r, 'punch-done')[0]!.props.style)).toContain('#F1F3F6');
    await act(async () => handler(r, 'punch-done').props.onPress());
    expect(texts(r)).toContain('Please take the head-turned selfie');
    expect(server.requests.filter(q => q.url.endsWith('CheckFace'))).toHaveLength(0);
    await act(async () => prompt[2][0].onPress());
    await act(async () => undefined);
    expect(textOf(r, 'attendance-turned-state')).toBe('Head-turned selfie taken');

    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('CheckFace')!.files!.map(f => f.name)).toEqual(['files', 'turned']);
    expect(texts(r)).toEqual(expect.arrayContaining(['Not a live selfie',
      'The selfie did not look like a live person. Take the selfie again, then turn your head slightly for the second one (attempt 2 of 3).']));
    expect(byTestId(r, 'attendance-selfie-image')).toHaveLength(0);
    expect(byTestId(r, 'attendance-turned-box')).toHaveLength(0);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(0);

    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'attendance-turned').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('SubmitAttendance')!.files!.map(f => f.name)).toEqual(['files', 'turned']);
    // Sent: the head-turned selfie is not kept on the phone.
    const punch = app.details!.attendanceData!.attendanceList[0]!;
    expect(punch.isSubmitted).toBe(true);
    expect(punch.turned ?? null).toBeNull();
    expect(punch.selfie).toBeTruthy();
  });

  it('face check: more than one face is "Face not clear"; offline there is no check and the punch is queued', async () => {
    const { app, server } = await appWith();
    server.responder = q => (q.url.endsWith('CheckFace') ? { status: '1', faceStatus: 'MultipleFaces', attempt: 1, attemptsAllowed: 2, retake: true } : { status: '1' });
    const r = await openAttendance(app);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Face not clear', 'Face not clear, please retake (attempt 2 of 2).']));

    server.online = false;
    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'attendance-turned').props.onPress());
    await act(async () => undefined);
    const checksBefore = server.requests.filter(q => q.url.endsWith('CheckFace')).length;
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.requests.filter(q => q.url.endsWith('CheckFace'))).toHaveLength(checksBefore);
    const list = app.details!.attendanceData!.attendanceList;
    expect(list).toHaveLength(1);
    // The second selfie of the punch (the first was checked online); the server checks this one on arrival.
    expect(list[0]!.faceAttempts).toBe(2);
    expect((await app.queue.list()).filter(j => j.kind === 'attendance')).toHaveLength(1);
  });

  it('punch reliability: an untagged timeout is queued and the Admin text is shown, not "timeout"', async () => {
    const { app, server } = await appWith();
    server.responder = q => {
      if (q.url.endsWith('SubmitAttendance')) throw new Error('timeout');
      return { status: '1' };
    };
    const r = await openAttendance(app);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(1);
    expect((await app.queue.list()).filter(j => j.kind === 'attendance')).toHaveLength(1);
    expect(alert).toHaveBeenLastCalledWith('Alert', 'The punch could not be sent now. It is saved on the phone and will be sent automatically.', expect.anything(), expect.anything());
  });

  it('punch reliability: a status "0" reply is queued with the server reason', async () => {
    const { app, server } = await appWith();
    server.responder = q => (q.url.endsWith('SubmitAttendance') ? { status: '0' } : { status: '1' });
    const r = await openAttendance(app);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect((await app.queue.list()).filter(j => j.kind === 'attendance')).toHaveLength(1);
    const [, message] = alert.mock.calls[alert.mock.calls.length - 1]!;
    expect(String(message)).toContain('saved on the phone');
  });

  it('punch reliability: a punch that cannot even be queued is taken off, so the sections stay locked', async () => {
    const { app, server } = await appWith();
    server.responder = q => {
      if (q.url.endsWith('SubmitAttendance')) throw new Error('timeout');
      return { status: '1' };
    };
    jest.spyOn(app.queue, 'enqueue').mockRejectedValue(new Error('disk full'));
    const r = await openAttendance(app);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(0);
    expect(alert).toHaveBeenLastCalledWith('Alert', 'The punch could not be saved. Please try again.', expect.anything(), expect.anything());
  });
});

// 2026-12-07 (the product owner: "If closing meeting done, you automatically take this as a punch out and open the pop-up for selfie").
describe('Attendance after the closing meeting is sent', () => {
  let alert: jest.SpyInstance;
  beforeEach(() => {
    alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  /** Stands in for the closing meeting screen at the moment SubmitEndAssessment answered "1". */
  function Sent() {
    const done = useSubmissionSuccess('Completed');
    const { Pressable } = jest.requireActual('react-native');
    return <Pressable testID="sent" onPress={done} />;
  }
  function renderSent(app: SaApp) {
    let r!: R;
    act(() => {
      r = ReactTestRenderer.create(
        <UiHost>
          <SaAppProvider app={app}>
            <StackNavigator screens={{ ...SCREENS, Sent }} initial={{ name: 'Sent' }} />
          </SaAppProvider>
        </UiHost>,
      );
    });
    mounted.push(r);
    return r;
  }
  const pressOk = async () => {
    const buttons = alert.mock.lastCall![2] as Array<{ onPress?: () => unknown }>;
    await act(async () => {
      await buttons[0]!.onPress?.();
    });
    await act(async () => undefined);
  };

  it('opens the punch out pop-up by itself; the punch out then ends the case on the phone', async () => {
    const { app, server } = await appWith([{ ...newAttendance(null, null, 'LOGIN', at(0, 10)), isSubmitted: true }]);
    const r = renderSent(app);
    await act(async () => handler(r, 'sent').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'attendance')).toHaveLength(1);
    expect(byTestId(r, 'punch-sheet')).toHaveLength(1);
    expect(textOf(r, 'punch-sub')).toBe('Closing punch pair 1 of today.');
    expect(textOf(r, 'punch-after-closing')).toBe('Closing meeting submitted. Capture a selfie to punch out; the milestone then closes on this phone.');
    expect(app.details!.isCloseMeetingSubmitted).toBe(true);

    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam9.jpg', tempPath: '/cache/cam9.jpg' } as never);
    await act(async () => handler(r, 'attendance-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'attendance-turned').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('SubmitAttendance')?.fields?.attendanceType).toBe('LOGOUT');
    await pressOk();
    expect(app.details).toBeNull();
    expect(byTestId(r, 'attendance')).toHaveLength(0);
  });

  it('without an open punch pair the case is removed at once, as before', async () => {
    const { app } = await appWith([
      { ...newAttendance(null, null, 'LOGIN', at(0, 10)), isSubmitted: true },
      { ...newAttendance(null, null, 'LOGOUT', at(1, 0)), isSubmitted: true },
    ]);
    const r = renderSent(app);
    await act(async () => handler(r, 'sent').props.onPress());
    await act(async () => undefined);
    expect(app.details).toBeNull();
    expect(byTestId(r, 'attendance')).toHaveLength(0);
    expect(alert.mock.lastCall![1]).toBe('Completed');
  });

  it('Back from the pop-up leaves the case on the phone, with Attendance still able to punch out', async () => {
    const { app } = await appWith([{ ...newAttendance(null, null, 'LOGIN', at(0, 10)), isSubmitted: true }]);
    const r = renderSent(app);
    await act(async () => handler(r, 'sent').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-cancel').props.onPress());
    expect(byTestId(r, 'punch-sheet')).toHaveLength(0);
    expect(app.details!.milestoneEnded).toBe(true);
    expect(byTestId(r, 'punch-out')).toHaveLength(1);
  });
});

// 2026-12-17 (the user: "On the milestone's last visit day, a punch-out before the closing meeting counts as a break ... The app
// says so when they punch out early").
describe('isEarlyPunchOut', () => {
  const now = new Date(2026, 11, 17, 13, 0);
  const d = (profile: Record<string, string | null>, extra: Record<string, unknown> = {}) =>
    ({ milestone: 1, isCloseMeetingSubmitted: false, milestoneEnded: false, companyProfile: profile, ...extra }) as never;

  it('is a break on or after the last visit day while the closing meeting is not held', () => {
    expect(isEarlyPunchOut(d({ bdsToDate: '12/17/2026' }), now)).toBe(true);
    expect(isEarlyPunchOut(d({ bdsToDate: '12/15/2026' }), now)).toBe(true);
    expect(isEarlyPunchOut(d({ saDate: '12/16/2026', bdsToDate: '12/18/2026' }), now)).toBe(false);
  });

  it('is not a break once the closing meeting is held, at technology upgradation, or with no visit dates', () => {
    expect(isEarlyPunchOut(d({ bdsToDate: '12/17/2026' }, { isCloseMeetingSubmitted: true }), now)).toBe(false);
    expect(isEarlyPunchOut(d({ bdsToDate: '12/17/2026' }, { milestoneEnded: true }), now)).toBe(false);
    expect(isEarlyPunchOut(d({ bdsToDate: '12/17/2026' }, { milestone: 4 }), now)).toBe(false);
    expect(isEarlyPunchOut(d({}), now)).toBe(false);
    expect(isEarlyPunchOut(null, now)).toBe(false);
  });
});
