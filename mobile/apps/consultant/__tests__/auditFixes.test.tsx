// 2026-12-04: the consultant app audit fixes (H1 retried meetings, H2 the queue's retries and per-punch groups, H4 the
// closing meeting and the site photos' own geo-tags, H5 one submit per tap, H6 jobs of a case that is not open, M1 drafts).
import React from 'react';
import { Alert, type AlertButton } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import {
  closeMeetingRequest,
  jobKey,
  queueAttendance,
  queueTraining,
  readMeetingDraft,
  saveMeetingDraft,
  submitEndAssessment,
  syncOpenMeeting,
} from '../src/flows/submissions';
import { SITE_EXTERIOR_PHOTO, SITE_INTERIOR_PHOTO, Status, type Attendance, type ConsultantPhoto } from '../src/models';
import { syncNow } from '../src/sync/queue';
import { FakeServer, HttpAnswer, makeApp } from './helpers/harness';
import { allocationAnswer, CO_ID, loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';
import { steppedCamera } from '../../../packages/shared/__tests__/helpers/steppedCamera';
import type { SceneName } from '../../../packages/shared/__tests__/helpers/twoViews';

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
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');

afterEach(() => {
  for (const r of mounted.splice(0)) act(() => r.unmount());
  jest.restoreAllMocks();
});

async function openCase(server = new FakeServer(), answer = loginAnswer()) {
  const made = await makeApp(server);
  await made.app.saveDetails(answer, SA_ID, ZED_ID);
  return { ...made, server };
}

const names = (server: FakeServer) => server.requests.map(r => r.url.split('/').pop());
const photo = (id: string): ConsultantPhoto => ({
  photoId: SA_ID + id,
  associatedId: ZED_ID + SA_ID,
  photoPath: `/data/files/${id}.jpg`,
  latitude: '28.6',
  longitude: '77.2',
  timeStamp: 'Oct 24, 2026 3:05 PM',
  status: 0,
  isPdf: false,
});
const punch = (time: string, type: 'LOGIN' | 'LOGOUT' = 'LOGIN'): Attendance => ({ time, attendanceType: type, isSubmitted: false, selfie: null });

describe('H1: a retried opening / closing meeting or final submit already on the server counts as sent', () => {
  it('the opening meeting answered "already submitted" clears the saved row and its job', async () => {
    const { app, server } = await openCase(
      new FakeServer(req => (req.url.endsWith('SubmitStartAssessment') ? { status: '0', errorMessage: `MSME SA Open Meeting Submitted for the ZEDID ${ZED_ID}` } : { status: '1' })),
    );
    await app.store.saveMeeting(app.userId, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 }, true);
    const r = await syncOpenMeeting(app);
    expect(r?.status).toBe('1');
    expect(names(server)).toEqual(['SubmitStartAssessment']);
    expect(await app.store.meeting(app.userId, true)).toBeNull();
  });

  it('a closing meeting (lead) or final submit (co-consultant) already recorded is a success; another refusal is not', async () => {
    let answer = { status: '0', errorMessage: `Closing Meeting Submitted for the ZEDID ${ZED_ID}` };
    const { app } = await openCase(new FakeServer(() => answer));
    const refused = jest.fn();
    expect((await submitEndAssessment(app, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 }, refused))?.status).toBe('1');

    answer = { status: '0', errorMessage: `Final Submission done for the ZEDID ${ZED_ID}` };
    expect((await submitEndAssessment(app, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 2 }, refused))?.status).toBe('1');
    // The lead's closing text is no proof of the co-consultant's final submit.
    answer = { status: '0', errorMessage: `Closing Meeting Submitted for the ZEDID ${ZED_ID}` };
    expect((await submitEndAssessment(app, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 2 }, refused))?.status).toBe('0');
    answer = { status: '0', errorMessage: 'Please submit the parameters first' };
    expect((await submitEndAssessment(app, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 }, refused))?.errorMessage).toBe('Please submit the parameters first');
    expect(refused).not.toHaveBeenCalled();
  });
});

describe('H2: the sync queue retries what the server could not take, and one refused punch holds back no other', () => {
  it('each punch is its own group: a refused punch fails with its message, the next one is still sent', async () => {
    // The punch in is refused; the punch out (a later group) still goes.
    const server = new FakeServer(req => (req.fields?.attendanceType === 'LOGIN' ? { status: '0', errorMessage: 'Punch refused' } : { status: '1' }));
    const { app } = await openCase(server);
    const first = punch('2026-10-24T09:00:00+05:30');
    const second = punch('2026-10-24T18:00:00+05:30', 'LOGOUT');
    app.details!.attendanceData!.attendanceList.push(first, second);
    await app.update();
    await queueAttendance(app, first);
    await queueAttendance(app, second);
    const jobs = await app.queue.list(app.userId);
    expect(new Set(jobs.map(j => j.group)).size).toBe(2);

    const summary = await syncNow(app, { force: true });
    expect(server.requests.map(q => q.fields?.attendanceType)).toEqual(['LOGIN', 'LOGOUT']);
    expect(summary?.failed.map(j => j.lastError)).toEqual(['Punch refused']);
    expect((await app.queue.get(jobKey(app, 'attendance', first.time)))?.status).toBe('failed');
    // Sent: its job is gone (or done).
    expect((await app.queue.get(jobKey(app, 'attendance', second.time)))?.status ?? 'done').toBe('done');
    expect(app.details!.attendanceData!.attendanceList.find(a => a.time === second.time)!.isSubmitted).toBe(true);
  });

  it('an HTTP 503 or a refusal without a message is retried with back-off, not failed; Sync Now sends it once the server is back', async () => {
    let down: unknown = new HttpAnswer(503, 'Service Unavailable');
    const server = new FakeServer(req => (req.url.endsWith('SubmitStartAssessment') ? down : { status: '1' }));
    const { app } = await openCase(server);
    await app.store.saveMeeting(app.userId, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 }, true);
    await app.queue.enqueue({ kind: 'openMeeting', key: jobKey(app, 'openMeeting'), group: `sa:${app.userId}`, userId: app.userId, label: 'Opening Meeting', payload: { saId: SA_ID, zedId: ZED_ID } });

    let summary = await syncNow(app, { force: true });
    expect(summary?.failed).toHaveLength(0);
    expect(summary?.retrying).toHaveLength(1);
    expect(await app.queue.get(jobKey(app, 'openMeeting'))).toMatchObject({ status: 'pending', transientFailures: 1 });

    down = { status: '0', errorMessage: null };
    summary = await syncNow(app, { force: true });
    expect(summary?.retrying).toHaveLength(1);
    expect(await app.queue.get(jobKey(app, 'openMeeting'))).toMatchObject({ status: 'pending', transientFailures: 2 });

    down = { status: '1' };
    summary = await syncNow(app, { force: true, retryFailed: true });
    expect(summary?.sent).toHaveLength(1);
    expect(await app.store.meeting(app.userId, true)).toBeNull();
  });
});

describe('H6: a queued send runs on its own case, whichever case is open', () => {
  it('a training of a case that is not open is sent with that case and marked submitted in its row', async () => {
    const server = new FakeServer(req => (req.url.endsWith('SubmitPhotos') ? { status: '1', filePath: '/srv/photo.jpg' } : { status: '1' }));
    const { app } = await openCase(server);
    app.details!.zedTrainingInfo = { status: Status.IN_PROGRESS, trainingTopic: 'ZED', trainingDate: '2026-10-25', trainingTime: '10:30 AM', remarks: 'Done', trainingPhoto: [photo('1')], attendanceSheet: [photo('2')] };
    await app.update();
    server.online = false;
    await queueTraining(app, false);
    // Another unit of the same consultant is opened before the connection returns.
    await app.saveDetails(loginAnswer({ zedId: 'ZEDRNCS0002' } as never), SA_ID, 'ZEDRNCS0002');
    expect(app.zedId).toBe('ZEDRNCS0002');
    server.online = true;
    await syncNow(app, { force: true });
    const sent = server.last('SubmitZedTrainingInfo')!;
    expect(sent.json ?? sent.fields).toMatchObject({ saId: SA_ID, zedId: ZED_ID });
    expect((await app.store.load(SA_ID + ZED_ID))!.zedTrainingInfo!.status).toBe(Status.SUBMITTED);
    // The open case is untouched.
    expect(app.zedId).toBe('ZEDRNCS0002');
    expect(app.details!.zedTrainingInfo?.status).not.toBe(Status.SUBMITTED);
  });

  it("another consultant's job waits (pending, never failed)", async () => {
    const server = new FakeServer();
    const { app } = await openCase(server);
    await app.queue.enqueue({ kind: 'training', key: `${CO_ID}${ZED_ID}:training`, group: `sa:${CO_ID}${ZED_ID}`, userId: CO_ID + ZED_ID, label: 'Training', payload: { saId: CO_ID, zedId: ZED_ID, handholding: false } });
    await app.queue.run({ force: true });
    expect(await app.queue.get(`${CO_ID}${ZED_ID}:training`)).toMatchObject({ status: 'pending' });
    expect(server.requests).toHaveLength(0);
  });
});

describe('H4: the closing meeting and the site photos', () => {
  it('the closing meeting starts from a fresh request, not the opening row with its photos', async () => {
    const { app } = await openCase();
    await app.store.saveMeeting(
      app.userId,
      { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1, assessmentPhotos: [{ photoId: 'p1', photo: 'EXT', type: 0, name: SITE_EXTERIOR_PHOTO }] },
      true,
    );
    const close = closeMeetingRequest(app);
    expect(close).toMatchObject({ saId: SA_ID, zedId: ZED_ID });
    expect(close.assessmentPhotos ?? []).toHaveLength(0);
  });

  it('each site photo keeps the geo-tag of its own capture; a photo taken before Back comes back (M1)', async () => {
    const { app } = await openCase(new FakeServer(), loginAnswer({ isOpenMeetingSubmitted: false }));
    // 2026-12-30: both photos are checked; the outside one may be kept at the third try, marked, the inside one never.
    let scene: SceneName = 'far building only, 15 to 25 m';
    const camera = steppedCamera(zedDevice(), () => scene);
    const until = async (done: () => boolean) => {
      for (let i = 0; i < 400 && !done(); i++) await act(async () => new Promise<void>(resolve => setTimeout(resolve, 25)));
      expect(done()).toBe(true);
    };
    jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
    const fix = (latitude: number, longitude: number) => ({ latitude, longitude, latitudeText: String(latitude), longitudeText: String(longitude), accuracy: 5, time: Date.now() });
    jest
      .spyOn(zedDevice(), 'getCurrentLocation')
      .mockResolvedValueOnce(fix(28.1, 77.1))
      .mockResolvedValueOnce(fix(28.2, 77.2));

    const shown = (x: R) => x.root.findAll(n => typeof n.type === 'string' && String(n.props.source?.uri ?? '').includes('INLINE')).length;
    let r = render(app, 'SiteImages');
    await act(async () => undefined);
    expect(r.root.findAll(n => typeof n.type === 'string' && String(n.props.source?.uri ?? '').includes('INLINE'))).toHaveLength(0);
    act(() => void handler(r, 'site-exterior').props.onPress());
    await until(() => shown(r) === 1);
    expect(readMeetingDraft(app, 'open')?.sitePhotos?.map(p => p.notConfirmedReal)).toEqual([true]);
    expect(camera.steps).toEqual(['Now take one step to the side', 'Please move one step', 'Please move one step']);
    expect(readMeetingDraft(app, 'open')?.sitePhotos?.map(p => p.name)).toEqual([SITE_EXTERIOR_PHOTO]);
    // Back before Proceed, then the screen again: the exterior photo is still there.
    act(() => r.unmount());
    r = render(app, 'SiteImages');
    await act(async () => undefined);
    expect(shown(r)).toBe(1);

    // 2026-12-04 (the user: "Remove option is not there. Make it like ZED SA"): × asks, Yes removes the photo and its draft.
    await act(async () => handler(r, 'site-exterior-remove').props.onPress());
    const yes = camera.messages[camera.messages.length - 1]!.buttons.find(b => b.text === 'Yes')!;
    await act(async () => yes.onPress!());
    expect(shown(r)).toBe(0);
    expect(readMeetingDraft(app, 'open')?.sitePhotos ?? []).toHaveLength(0);
    (zedDevice().getCurrentLocation as unknown as jest.Mock).mockReset().mockResolvedValueOnce(fix(28.1, 77.1)).mockResolvedValueOnce(fix(28.2, 77.2));
    scene = 'machine in a hall';
    act(() => void handler(r, 'site-exterior').props.onPress());
    await until(() => shown(r) === 1);

    act(() => void handler(r, 'site-interior').props.onPress());
    await until(() => shown(r) === 2);
    const proceed = r.root.findAll(n => typeof n.props.testID === 'string' && /proceed/i.test(n.props.testID) && typeof n.props.onPress === 'function')[0]!;
    await act(async () => proceed.props.onPress());
    await act(async () => undefined);
    const row = await app.store.meeting(app.userId, true);
    const ext = row!.assessmentPhotos!.find(p => p.name === SITE_EXTERIOR_PHOTO)!;
    const int = row!.assessmentPhotos!.find(p => p.name === SITE_INTERIOR_PHOTO)!;
    // Taken again and found real: no mark.
    expect([ext.notConfirmedReal ?? null, int.notConfirmedReal ?? null]).toEqual([null, null]);
    expect([ext.latitude, ext.longitude]).toEqual(['28.1', '77.1']);
    expect([int.latitude, int.longitude]).toEqual(['28.2', '77.2']);
    // In the row now: no longer a draft.
    expect(readMeetingDraft(app, 'open')?.sitePhotos ?? null).toBeNull();
  });
});

describe('M1: drafts', () => {
  it('the meeting draft keeps each part saved (photos, participants) and belongs to its case', async () => {
    const { app } = await openCase();
    saveMeetingDraft(app, { draftOf: 'open', participants: [{ name: 'MD', designation: 'Owner' }] } as never);
    saveMeetingDraft(app, { draftOf: 'open', sitePhotos: [{ photoId: 'x', photo: 'EXT', type: 0, name: SITE_EXTERIOR_PHOTO }] });
    const draft = readMeetingDraft(app, 'open') as unknown as Record<string, unknown>;
    expect(draft.participants).toEqual([{ name: 'MD', designation: 'Owner' }]);
    expect((draft.sitePhotos as unknown[]).length).toBe(1);
    expect(readMeetingDraft(app, 'close')).toBeNull();
  });
});

describe('H5: one submit per tap', () => {
  it('two taps on Submit Allocation while the first is on its way send it once', async () => {
    let release!: () => void;
    const gate = new Promise<void>(resolve => (release = resolve));
    const server = new FakeServer(async () => {
      await gate;
      return { status: '1' };
    });
    const { app } = await makeApp(server);
    await app.saveDetails(allocationAnswer(), SA_ID, ZED_ID);
    const alert = jest.spyOn(Alert, 'alert').mockImplementation((_t, _m, buttons?: AlertButton[]) => buttons?.find(b => b.text === 'Submit')?.onPress?.());
    const r = render(app, 'Allocation');
    await act(async () => undefined);
    for (const [i, who] of [[0, SA_ID], [1, CO_ID]] as const) {
      await act(async () => handler(r, `param-${i}-assignee`).props.onPress());
      await act(async () => handler(r, `pick-${who}`).props.onPress());
      await act(async () => handler(r, 'picker-assign').props.onPress());
    }
    await act(async () => {
      handler(r, 'submit-allocation').props.onPress();
      await new Promise(resolve => setTimeout(resolve, 0));
      handler(r, 'submit-allocation').props.onPress();
      await new Promise(resolve => setTimeout(resolve, 0));
      release();
      await new Promise(resolve => setTimeout(resolve, 0));
    });
    await act(async () => undefined);
    expect(names(server).filter(n => n === 'SubmitAllocation')).toHaveLength(1);
    expect(alert).toHaveBeenCalled();
  });
});
