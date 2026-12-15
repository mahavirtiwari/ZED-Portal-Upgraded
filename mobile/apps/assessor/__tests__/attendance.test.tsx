import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { C, ZIcon } from '../src/ui/zed';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance, timeOf } from '../src/attendance';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Attendance' }} />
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

const at = (h: number, m: number, daysBack = 0) => {
  const d = new Date(Date.now() - daysBack * 86_400_000);
  d.setHours(h, m, 0, 0);
  return d;
};

async function appWith(entries: ReturnType<typeof newAttendance>[] = []) {
  const server = new FakeServer();
  const { app } = await makeApp(server);
  await app.saveDetails(loginAnswer(), SA_ID, ZED_ID);
  app.details!.attendanceData!.attendanceList.push(...entries);
  return { app, server };
}

describe('ZED SA Attendance (22 / 07b, day log as the consultant 03d)', () => {
  beforeEach(() => {
    jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('empty (22_Attendance_Empty): the assessment-day strip, no selfie card, Tap to punch in, punch-out locked', async () => {
    const { app } = await appWith();
    const r = render(app);
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Today is an Assessment day', 'Attendance actions are unlocked.', 'Tap to punch in', 'Locked', 'Working hours: —']));
    // The selfie is taken in the punch popup now: no capture card on the screen.
    expect(texts(r)).not.toContain('ASSESSOR SELFIE');
    expect(texts(r)).not.toContain('Tap to capture selfie');
    expect(texts(r)).not.toContain('Capture selfie first');
    expect(byTestId(r, 'attendance-selfie')).toHaveLength(0);
    expect(byTestId(r, 'log-0')).toHaveLength(0);
  });

  it('punch in opens the popup; one tap on submit records the selfie, the position and the time together', async () => {
    const { app, server } = await appWith();
    const r = render(app);
    await act(async () => undefined);

    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'punch-sheet')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['ATTENDANCE', 'Punch in', 'Capture your selfie & confirm to start the day.', 'TIME', 'Selfie required', 'Geo-tagged', 'Capture', 'Cancel', 'Punch in & submit']));
    expect(texts(r)).toContain('28.6139, 77.209 · auto-detected');
    // 2026-12-15 (the user: the buttons fell below a tall popup): the middle scrolls; Cancel and Submit stay outside it.
    const scroll = byTestId(r, 'punch-scroll')[0]!;
    expect(scroll.findAll(n => n.props.testID === 'punch-selfie-box')).not.toHaveLength(0);
    expect(scroll.findAll(n => n.props.testID === 'punch-done' || n.props.testID === 'punch-cancel')).toHaveLength(0);

    // One camera icon in the selfie box, and a dark filled Capture button in its middle.
    const box = byTestId(r, 'punch-selfie-box')[0]!;
    expect(cameras(box)).toHaveLength(1);
    expect(flat(box.props.style).alignItems).toBe('center');
    const capture = flat(byTestId(r, 'punch-selfie')[0]!.props.style);
    expect(capture.backgroundColor).toBe(C.primaryText);
    const captureText = r.root.findAll(n => (n.type as unknown) === 'Text' && n.props.children === 'Capture')[0]!;
    expect(flat(captureText.props.style).color).toBe(C.tInverse);

    // Without the selfie nothing is sent.
    expect(JSON.stringify(byTestId(r, 'punch-done')[0]!.props.style)).toContain('#F1F3F6');
    await act(async () => handler(r, 'punch-done').props.onPress());
    expect(texts(r)).toContain('Please capture selfie');
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance'))).toHaveLength(0);

    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'punch-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-turned').props.onPress());
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Selfie captured', 'Retake']));
    expect(byTestId(r, 'punch-selfie-image')).toHaveLength(1);
    // Still one camera icon (the photo replaces the tile; the button has none).
    expect(cameras(byTestId(r, 'punch-selfie-box')[0]!)).toHaveLength(0);
    expect(JSON.stringify(byTestId(r, 'punch-done')[0]!.props.style)).not.toContain('#F1F3F6');

    const before = Date.now();
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    const sent = server.last('SubmitAttendance');
    expect(sent?.fields?.attendanceType).toBe('LOGIN');
    // 2026-12-14: the selfie and the head-turned second selfie (the server's liveness check).
    expect(sent?.files?.map(f => f.name)).toEqual(['files', 'turned']);
    const list = app.details!.attendanceData!.attendanceList;
    expect(list).toHaveLength(1);
    expect(list[0]!.attendanceType).toBe('LOGIN');
    expect(list[0]!.selfie).toBeTruthy();
    // The punch-in time is the moment of the submit (with the selfie, in the same entry).
    expect(timeOf(list[0]!)).toBeGreaterThanOrEqual(before - 60_000);
    expect(timeOf(list[0]!)).toBeLessThanOrEqual(Date.now() + 60_000);
    expect(byTestId(r, 'punch-sheet')).toHaveLength(0);

    // Punched in: today's selfie read-only, punch-in time on the tile, punch-out open.
    expect(byTestId(r, 'attendance-selfie')).toHaveLength(1);
    expect(texts(r).some(t => t.startsWith('Selfie captured · '))).toBe(true);
    expect(textOf(r, 'punch-out-value')).toBe('Tap to punch out');
    expect(byTestId(r, 'punch-in')).toHaveLength(0);
    expect(byTestId(r, 'punch-in-done')).toHaveLength(1);
  });

  it('cancel closes the punch-in popup without a punch', async () => {
    const { app, server } = await appWith();
    const r = render(app);
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-cancel').props.onPress());
    expect(byTestId(r, 'punch-sheet')).toHaveLength(0);
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance'))).toHaveLength(0);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(0);
  });

  it('captured (22_Attendance_Captured): log with Present / Today, the punch-out popup needs its selfie, the day log', async () => {
    const { app, server } = await appWith([
      { ...newAttendance(null, 'LOGIN', at(9, 5, 1)), isSubmitted: true },
      { ...newAttendance(null, 'LOGOUT', at(17, 42, 1)), isSubmitted: true },
      { ...newAttendance(null, 'LOGIN', at(0, 1)), isSubmitted: true },
    ]);
    const r = render(app);
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Today is an Assessment day', 'Punch-out', 'Tap to punch out', 'ASSESSMENT ATTENDANCE LOG', 'Total days attended']));
    expect(textOf(r, 'log-0-hours')).toBe('8h 37m');
    expect(textOf(r, 'log-0-status')).toBe('Present');
    expect(textOf(r, 'log-1-status')).toBe('Today');
    expect(textOf(r, 'days-attended')).toBe('2');
    expect(textOf(r, 'working-hours')).toMatch(/^Working hours: \d+h \d+m$/);

    // The day log of yesterday.
    await act(async () => handler(r, 'log-0').props.onPress());
    expect(byTestId(r, 'day-log-sheet')).toHaveLength(1);
    expect(textOf(r, 'day-log-sub')).toBe('1 punch pair recorded');
    expect(textOf(r, 'day-log-day-total')).toBe('8h 37m');
    await act(async () => handler(r, 'day-log-close').props.onPress());
    expect(byTestId(r, 'day-log-sheet')).toHaveLength(0);

    // 07b: the punch-out popup; the time and position are taken by the phone.
    await act(async () => handler(r, 'punch-out').props.onPress());
    await act(async () => undefined);
    expect(byTestId(r, 'punch-sheet')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['ATTENDANCE', 'Punch out', 'Capture your selfie & confirm to close the day.', 'Selfie required', 'Capture', 'Punch out & submit']));
    expect(texts(r)).toContain('28.6139, 77.209 · auto-detected');
    // Disabled look without the selfie, and nothing is sent.
    expect(JSON.stringify(byTestId(r, 'punch-done')[0]!.props.style)).toContain('#F1F3F6');
    await act(async () => handler(r, 'punch-done').props.onPress());
    expect(texts(r)).toContain('Please capture selfie');
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance'))).toHaveLength(0);

    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'punch-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-turned').props.onPress());
    await act(async () => undefined);
    expect(texts(r)).toEqual(expect.arrayContaining(['Selfie captured', 'Retake']));
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance')).length).toBeGreaterThan(0);
    const list = app.details!.attendanceData!.attendanceList;
    expect(list[list.length - 1]!.attendanceType).toBe('LOGOUT');
  });

  it('two pairs today: the pairs are listed and the day log totals both', async () => {
    const { app } = await appWith([
      { ...newAttendance(null, 'LOGIN', at(0, 10)), isSubmitted: true },
      { ...newAttendance(null, 'LOGOUT', at(1, 0)), isSubmitted: true },
      { ...newAttendance(null, 'LOGIN', at(1, 10)), isSubmitted: true },
      { ...newAttendance(null, 'LOGOUT', at(2, 0)), isSubmitted: true },
    ]);
    const r = render(app);
    await act(async () => undefined);
    expect(texts(r)).toContain("TODAY'S PUNCH PAIRS · 2");
    expect(textOf(r, 'pair-1-hours')).toBe('0h 50m');
    expect(textOf(r, 'working-hours')).toBe('Working hours: 1h 40m');
    await act(async () => handler(r, 'log-0').props.onPress());
    expect(textOf(r, 'day-log-sub')).toBe('2 punch pairs recorded');
    expect(textOf(r, 'day-log-total')).toBe('1h 40m');
  });

  // 2026-12-04 (the user): the punch selfie is matched with the registered photo on the server before the punch.
  async function popupWithSelfie(r: R) {
    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'punch-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-turned').props.onPress());
    await act(async () => undefined);
  }

  it('face check: a mismatch clears the selfie and asks for a retake; the next selfie is punched with its number', async () => {
    const { app, server } = await appWith();
    const checks: Array<Record<string, unknown>> = [
      { status: '1', faceStatus: 'Mismatch', score: 0.12, attempt: 1, attemptsAllowed: 3, retake: true },
      { status: '1', faceStatus: 'NoFace', attempt: 2, attemptsAllowed: 3, retake: true },
      { status: '1', faceStatus: 'Match', score: 0.8, attempt: 3, attemptsAllowed: 3, retake: false },
    ];
    server.responder = q => (q.url.endsWith('CheckFace') ? checks.shift() : { status: '1' });
    const r = render(app);
    await act(async () => undefined);
    await popupWithSelfie(r);
    expect(texts(r)).toContain('Your selfie is matched with your registered photo for attendance');

    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    const first = server.last('CheckFace')!;
    expect(first.fields).toEqual(expect.objectContaining({ saId: SA_ID, zedId: ZED_ID, attempt: '1' }));
    expect(first.files?.map(f => f.name)).toEqual(['files', 'turned']);
    // Not punched: the selfie is cleared and the retake message names the next attempt.
    expect(server.requests.filter(q => q.url.endsWith('SubmitAttendance'))).toHaveLength(0);
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(0);
    expect(byTestId(r, 'punch-sheet')).toHaveLength(1);
    expect(byTestId(r, 'punch-selfie-image')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['Selfie does not match', 'Your selfie does not match your registered photo. Please retake it (attempt 2 of 3).']));

    await act(async () => handler(r, 'punch-selfie').props.onPress());
    await act(async () => undefined);

    await act(async () => handler(r, 'punch-turned').props.onPress());

    await act(async () => undefined);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('CheckFace')!.fields!.attempt).toBe('2');
    expect(texts(r)).toEqual(expect.arrayContaining(['Face not clear', 'Face not clear, please retake (attempt 3 of 3).']));

    await act(async () => handler(r, 'punch-selfie').props.onPress());
    await act(async () => undefined);

    await act(async () => handler(r, 'punch-turned').props.onPress());

    await act(async () => undefined);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    const sent = server.last('SubmitAttendance')!;
    expect(sent.fields).toEqual(expect.objectContaining({ attendanceType: 'LOGIN', faceAttempts: '3' }));
    expect(app.details!.attendanceData!.attendanceList).toHaveLength(1);
    expect(byTestId(r, 'punch-sheet')).toHaveLength(0);
  });

  // 2026-12-14 (the user: "Only the original picture captured from the camera ... not a computer or any screen"): after the
  // selfie the app asks at once for a second one with the head turned slightly; both go to the face check and the punch.
  it('liveness: the head-turned selfie is asked for, sent with the check, and a flat picture is asked again', async () => {
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const { app, server } = await appWith();
    const checks: Array<Record<string, unknown>> = [
      { status: '1', faceStatus: 'NotLive', score: 0.8, attempt: 1, attemptsAllowed: 3, retake: true },
      { status: '1', faceStatus: 'Match', score: 0.8, attempt: 2, attemptsAllowed: 3, retake: false },
    ];
    server.responder = q => (q.url.endsWith('CheckFace') ? checks.shift() : { status: '1' });
    const r = render(app);
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-in').props.onPress());
    await act(async () => undefined);
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    await act(async () => handler(r, 'punch-selfie').props.onPress());
    await act(async () => undefined);

    const prompt = alert.mock.calls.find(c => c[0] === 'Turn your head slightly')!;
    expect(prompt[1]).toBe('Now take a second selfie with your head turned slightly to the left or right. This shows the selfie is of a live person, not a photo.');
    expect(textOf(r, 'punch-turned-state')).toBe('Head-turned selfie needed');
    await act(async () => handler(r, 'punch-done').props.onPress());
    expect(texts(r)).toContain('Please take the head-turned selfie');
    expect(server.requests.filter(q => q.url.endsWith('CheckFace'))).toHaveLength(0);
    await act(async () => prompt[2]![0]!.onPress!());
    await act(async () => undefined);
    expect(textOf(r, 'punch-turned-state')).toBe('Head-turned selfie taken');

    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('CheckFace')!.files!.map(f => f.name)).toEqual(['files', 'turned']);
    expect(texts(r)).toEqual(expect.arrayContaining(['Not a live selfie',
      'The selfie did not look like a live person. Take the selfie again, then turn your head slightly for the second one (attempt 2 of 3).']));
    expect(byTestId(r, 'punch-selfie-image')).toHaveLength(0);
    expect(byTestId(r, 'punch-turned-box')).toHaveLength(0);

    await act(async () => handler(r, 'punch-selfie').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-turned').props.onPress());
    await act(async () => undefined);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('SubmitAttendance')!.files!.map(f => f.name)).toEqual(['files', 'turned']);
    const punch = app.details!.attendanceData!.attendanceList[0]!;
    expect(punch.isSubmitted).toBe(true);
    expect(punch.turned ?? null).toBeNull();
  });

  it('face check: after the last attempt the punch is recorded anyway (the server flags it)', async () => {
    const { app, server } = await appWith();
    server.responder = q => (q.url.endsWith('CheckFace') ? { status: '1', faceStatus: 'Mismatch', attempt: 1, attemptsAllowed: 1, retake: false } : { status: '1' });
    const r = render(app);
    await act(async () => undefined);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.last('SubmitAttendance')!.fields!.faceAttempts).toBe('1');
    expect(app.details!.attendanceData!.attendanceList[0]!.isSubmitted).toBe(true);
  });

  it('face check: a check that fails never blocks the punch', async () => {
    const { app, server } = await appWith();
    server.responder = q => {
      if (q.url.endsWith('CheckFace')) throw new Error('boom');
      return { status: '1' };
    };
    const r = render(app);
    await act(async () => undefined);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    const sent = server.last('SubmitAttendance')!;
    expect(sent.fields!.faceAttempts).toBeUndefined();
    expect(app.details!.attendanceData!.attendanceList[0]!.isSubmitted).toBe(true);
  });

  it('offline: no face check in the app; the punch is queued and the server checks it on arrival', async () => {
    const { app, server } = await appWith();
    server.online = false;
    const r = render(app);
    await act(async () => undefined);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect(server.requests.filter(q => q.url.endsWith('CheckFace'))).toHaveLength(0);
    const list = app.details!.attendanceData!.attendanceList;
    expect(list).toHaveLength(1);
    expect(list[0]!.faceAttempts).toBeUndefined();
    expect((await app.queue.list()).filter(j => j.kind === 'attendance')).toHaveLength(1);
  });

  it('punch reliability: an online punch that fails without a network error is queued, with the Admin text (not "timeout")', async () => {
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const { app, server } = await appWith();
    server.responder = q => {
      if (q.url.endsWith('SubmitAttendance')) throw new Error('timeout');
      return { status: '1' };
    };
    const r = render(app);
    await act(async () => undefined);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    const list = app.details!.attendanceData!.attendanceList;
    expect(list).toHaveLength(1);
    expect(list[0]!.isSubmitted).toBe(false);
    expect((await app.queue.list()).filter(j => j.kind === 'attendance')).toHaveLength(1);
    const [, message] = alert.mock.calls[alert.mock.calls.length - 1]!;
    expect(message).toBe('The punch could not be sent now. It is saved on the phone and will be sent automatically.');
    expect(String(message)).not.toContain('timeout');
  });

  it('punch reliability: a status "0" reply is queued too, with the server\'s reason', async () => {
    const alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
    const { app, server } = await appWith();
    server.responder = q => (q.url.endsWith('SubmitAttendance') ? { status: '0', errorMessage: 'Try later.' } : { status: '1' });
    const r = render(app);
    await act(async () => undefined);
    await popupWithSelfie(r);
    await act(async () => handler(r, 'punch-done').props.onPress());
    await act(async () => undefined);
    expect((await app.queue.list()).filter(j => j.kind === 'attendance')).toHaveLength(1);
    const [, message] = alert.mock.calls[alert.mock.calls.length - 1]!;
    expect(message).toContain('Try later.');
    expect(message).toContain('saved on the phone');
  });
});
