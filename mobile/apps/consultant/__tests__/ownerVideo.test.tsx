import React from 'react';
import { Alert, type AlertButton } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { BUILT_IN_TEXTS } from '../src/content/builtInTexts';
import { Status } from '../src/models';
import { deletedFiles, FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

/** The standard wording of an Admin text of the screen. */
const standard = (key: string) => BUILT_IN_TEXTS['app.consultant.' + key]!;
const OWNER_POINTS = [
  'ownerVideo.point.unitAndOwner',
  'ownerVideo.point.experience',
  'ownerVideo.point.improvements',
  'ownerVideo.point.benefits',
].map(standard);
const TICK_POINTS_FIRST = standard('ownerVideo.tickPointsFirst');
const VIDEO_TOO_LONG = standard('ownerVideo.tooLong');
const VIDEO_NOT_MP4 = standard('ownerVideo.notMp4');

function render(app: SaApp, name: string) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const byTestId = (r: ReactTestRenderer.ReactTestRenderer, id: string) =>
  r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (
  r: ReactTestRenderer.ReactTestRenderer,
  id: string,
  prop = 'onPress',
) =>
  r.root.findAll(
    n => n.props.testID === id && typeof n.props[prop] === 'function',
  )[0]!;
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n =>
      Array.isArray(n.props.children)
        ? n.props.children.join('')
        : String(n.props.children ?? ''),
    );

const VIDEO = {
  path: '/files/OwnerVideos/a.mp4',
  durationMs: 58_000,
  size: 42_000_000,
  mimeType: 'video/mp4',
  thumbnail: '',
};

async function appAtMilestone3(server = new FakeServer()) {
  const { app } = await makeApp(server);
  await app.saveDetails(
    loginAnswer({ milestone: 3, isOpenMeetingSubmitted: true }),
    SA_ID,
    ZED_ID,
  );
  app.details!.attendanceData!.attendanceList.push(
    newAttendance(null, null, 'LOGIN'),
  );
  return app;
}

describe('Owner Video Byte (milestone 3, the approved designs 08 / 08a / 11a / 11b)', () => {
  let alert: jest.SpyInstance;
  beforeEach(() => {
    alert = jest.spyOn(Alert, 'alert').mockImplementation(() => undefined);
  });
  afterEach(() => jest.restoreAllMocks());

  it("shows the design's empty state and records only once the points are ticked", async () => {
    const app = await appAtMilestone3();
    const r = render(app, 'OwnerVideo');
    expect(texts(r)).toEqual(
      expect.arrayContaining([
        'Owner Video Byte',
        'RN Consultancy Unit Pvt Ltd · Milestone 3',
        'Mandatory',
        'Lead only',
        'End of handholding',
        'Record the unit owner',
        'Maximum duration 1 minute',
        'THE OWNER SHOULD COVER',
        ...OWNER_POINTS,
        'OWNER PHOTOGRAPH',
        'One photograph of the owner',
        'Geo-tagged and time stamped',
        'Tap to capture',
        'DETAILS',
        'Name',
        'Designation',
        'The video is attached to Milestone 3 and uploaded during Sync Data. Wi-Fi is recommended.',
        'Choose from gallery',
        'Start Recording',
      ]),
    );
    const capture = jest
      .spyOn(zedDevice(), 'captureVideo')
      .mockResolvedValue(VIDEO);
    await act(async () => handler(r, 'owner-video-start').props.onPress());
    expect(alert).toHaveBeenCalledWith(
      expect.anything(),
      TICK_POINTS_FIRST,
      expect.anything(),
      expect.anything(),
    );
    expect(capture).not.toHaveBeenCalled();

    for (let i = 0; i < OWNER_POINTS.length; i++)
      await act(async () => handler(r, `owner-point-${i}`).props.onPress());
    await act(async () => handler(r, 'owner-video-start').props.onPress());
    // The camera stops by itself at the minute.
    expect(capture).toHaveBeenCalledWith(60);
    expect(texts(r)).toEqual(
      expect.arrayContaining([
        '00:58 / 01:00',
        'Retake',
        'Attach to Milestone 3',
      ]),
    );
    expect(app.details!.ownerVideo).toMatchObject({
      status: Status.IN_PROGRESS,
      videoPath: VIDEO.path,
      durationMs: 58_000,
      covered: [0, 1, 2, 3],
    });
  });

  it('refuses a video over a minute, one whose length is unknown and one that is not an MP4 (its file goes)', async () => {
    const app = await appAtMilestone3();
    const r = render(app, 'OwnerVideo');
    // 2026-12-04 (audit L3): the gallery, like the camera, waits for the points to be ticked.
    const pick = jest.spyOn(zedDevice(), 'pickVideo');
    await act(async () => handler(r, 'owner-video-gallery').props.onPress());
    expect(alert).toHaveBeenCalledWith(expect.anything(), TICK_POINTS_FIRST, expect.anything(), expect.anything());
    expect(pick).not.toHaveBeenCalled();
    for (let i = 0; i < OWNER_POINTS.length; i++)
      await act(async () => handler(r, `owner-point-${i}`).props.onPress());

    // A length that could not be read (0) does not pass as "at most a minute".
    pick.mockResolvedValueOnce({ ...VIDEO, path: '/files/OwnerVideos/zero.mp4', durationMs: 0 });
    await act(async () => handler(r, 'owner-video-gallery').props.onPress());
    expect(alert).toHaveBeenCalledWith(
      expect.anything(),
      'The length of this video could not be read. Please record it again or choose another video.',
      expect.anything(),
      expect.anything(),
    );
    expect(deletedFiles).toContain('/files/OwnerVideos/zero.mp4');

    jest
      .spyOn(zedDevice(), 'pickVideo')
      .mockResolvedValueOnce({
        ...VIDEO,
        path: '/files/OwnerVideos/long.mp4',
        durationMs: 75_000,
      });
    await act(async () => handler(r, 'owner-video-gallery').props.onPress());
    expect(alert).toHaveBeenCalledWith(
      expect.anything(),
      VIDEO_TOO_LONG,
      expect.anything(),
      expect.anything(),
    );
    expect(deletedFiles).toContain('/files/OwnerVideos/long.mp4');

    jest
      .spyOn(zedDevice(), 'pickVideo')
      .mockResolvedValueOnce({
        ...VIDEO,
        path: '/files/OwnerVideos/clip.3gp',
        mimeType: 'video/3gpp',
      });
    await act(async () => handler(r, 'owner-video-gallery').props.onPress());
    expect(alert).toHaveBeenCalledWith(
      expect.anything(),
      VIDEO_NOT_MP4,
      expect.anything(),
      expect.anything(),
    );
    expect(app.details!.ownerVideo?.videoPath ?? null).toBeNull();
    expect(byTestId(r, 'owner-video-empty')).toHaveLength(1);
  });

  it("records and takes no video while the phone's time can be wrong", async () => {
    const app = await appAtMilestone3();
    const r = render(app, 'OwnerVideo');
    for (let i = 0; i < OWNER_POINTS.length; i++)
      await act(async () => handler(r, `owner-point-${i}`).props.onPress());
    const good = { autoTime: true, utcOffsetMinutes: 330, now: 0, serverTime: 0 };
    const clock = jest.spyOn(zedDevice(), 'getClock').mockReturnValue({ ...good, autoTime: false });
    const capture = jest.spyOn(zedDevice(), 'captureVideo').mockResolvedValue(VIDEO);
    const pick = jest.spyOn(zedDevice(), 'pickVideo').mockResolvedValue(VIDEO);
    await act(async () => handler(r, 'owner-video-start').props.onPress());
    await act(async () => handler(r, 'owner-video-gallery').props.onPress());
    expect(alert).toHaveBeenCalledWith(expect.anything(), standard('autoTime.notAutomatic'), expect.anything(), expect.anything());
    expect(capture).not.toHaveBeenCalled();
    expect(pick).not.toHaveBeenCalled();

    // Changed while the camera was open: the video goes.
    clock.mockReturnValue(good);
    capture.mockImplementation(async () => {
      clock.mockReturnValue({ ...good, utcOffsetMinutes: 240 });
      return { ...VIDEO, path: '/files/OwnerVideos/late.mp4' };
    });
    await act(async () => handler(r, 'owner-video-start').props.onPress());
    expect(deletedFiles).toContain('/files/OwnerVideos/late.mp4');
    expect(app.details!.ownerVideo?.videoPath ?? null).toBeNull();
  });

  it('attaches once the video, the points, the photograph, the name and the designation are in; Sync Data uploads it', async () => {
    const server = new FakeServer();
    const app = await appAtMilestone3(server);
    const r = render(app, 'OwnerVideo');
    jest.spyOn(zedDevice(), 'pickVideo').mockResolvedValue(VIDEO);
    for (let i = 0; i < OWNER_POINTS.length; i++)
      await act(async () => handler(r, `owner-point-${i}`).props.onPress());
    await act(async () => handler(r, 'owner-video-gallery').props.onPress());
    // A point unticked after the video: Attach asks for it again.
    await act(async () => handler(r, 'owner-point-0').props.onPress());
    await act(async () => handler(r, 'owner-video-attach').props.onPress());
    expect(alert).toHaveBeenCalledWith(
      expect.anything(),
      'Please tick each point the owner covered.',
      expect.anything(),
      expect.anything(),
    );
    await act(async () => handler(r, 'owner-point-0').props.onPress());
    await act(async () => handler(r, 'owner-video-attach').props.onPress());
    expect(alert).toHaveBeenCalledWith(
      expect.anything(),
      'Please capture the photograph of the owner.',
      expect.anything(),
      expect.anything(),
    );

    jest
      .spyOn(zedDevice(), 'capturePhoto')
      .mockResolvedValue({
        uri: 'file:///cache/owner.jpg',
        tempPath: '/cache/owner.jpg',
      } as never);
    await act(async () => handler(r, 'owner-photo-capture').props.onPress());
    await act(async () => undefined);
    expect(texts(r)).toContain('Captured');
    await act(async () =>
      handler(r, 'owner-name', 'onChangeText').props.onChangeText('M. R. Shah'),
    );
    await act(async () =>
      handler(r, 'owner-designation', 'onChangeText').props.onChangeText(
        'Proprietor',
      ),
    );
    await act(async () => handler(r, 'owner-video-attach').props.onPress());
    const v = app.details!.ownerVideo!;
    expect(v).toMatchObject({
      status: Status.COMPLETED,
      name: 'M. R. Shah',
      designation: 'Proprietor',
    });
    expect(v.photo?.photoPath).toBeTruthy();
    expect(await app.hasUnsyncedWork(ZED_ID)).toBe(true);

    // Sync Data: the Owner Video Byte row, sent after the Wi-Fi note.
    alert.mockImplementation(
      (_t: string, _m: string, buttons?: AlertButton[]) =>
        buttons?.find(b => b.text === 'Sync')?.onPress?.(),
    );
    const s = render(app, 'SubmitParameters');
    await act(async () => undefined);
    expect(texts(s)).toContain('1 video · 58 sec · 40.1 MB');
    await act(async () => handler(s, 'sync-ownerVideo').props.onPress());
    await act(async () => undefined);
    const sent = server.last('SubmitOwnerVideo')!;
    expect(sent.fields).toMatchObject({
      saId: SA_ID,
      zedId: ZED_ID,
      certificationType: 'Silver',
      videoId: v.videoId,
      ownerName: 'M. R. Shah',
      ownerDesignation: 'Proprietor',
      durationSeconds: '58',
    });
    expect(sent.files?.map(f => [f.name, f.type])).toEqual([
      ['Video', 'video/mp4'],
      ['Photo', 'image/jpeg'],
    ]);
    expect(sent.files?.[0]?.uri).toContain(VIDEO.path);
    expect(app.details!.ownerVideo?.status).toBe(Status.SUBMITTED);
    expect(app.details!.isOwnerVideoSubmitted).toBe(true);
  });

  // 2026-12-01: the approved "14 Sync Data": one Sync Now, the Wi-Fi note once, the queue's order kept.
  it('Sync Now asks about Wi-Fi once, sends the opening meeting before the Owner Video Byte, then shows all synced', async () => {
    const server = new FakeServer();
    const app = await appAtMilestone3(server);
    await app.store.saveMeeting(app.userId, { saId: SA_ID, zedId: ZED_ID, certificationType: 'Silver', userType: 1 }, true);
    app.details!.ownerVideo = {
      status: Status.COMPLETED,
      videoId: 'v1',
      videoPath: VIDEO.path,
      durationMs: VIDEO.durationMs,
      size: VIDEO.size,
      photo: { photoId: 'op1', photoPath: '/files/owner.jpg', associatedId: ZED_ID + SA_ID, status: 0, isPdf: false },
      name: 'M. R. Shah',
      designation: 'Proprietor',
      covered: [0, 1, 2, 3],
    };
    alert.mockImplementation(
      (_t: string, _m: string, buttons?: AlertButton[]) =>
        buttons?.find(b => b.text === 'Sync')?.onPress?.(),
    );
    const s = render(app, 'SubmitParameters');
    await act(async () => undefined);
    expect(texts(s)).toEqual(expect.arrayContaining(['SYNC QUEUE', 'Opening Meeting', 'Owner Video Byte', '1 video · 58 sec · 40.1 MB']));
    await act(async () => handler(s, 'sync-now').props.onPress());
    await act(async () => undefined);
    const wifi = alert.mock.calls.filter(c => String(c[1]).includes('Wi-Fi recommended'));
    expect(wifi).toHaveLength(1);
    const urls = server.requests.map(q => q.url.split('/').pop());
    expect(urls.indexOf('SubmitStartAssessment')).toBeGreaterThanOrEqual(0);
    expect(urls.indexOf('SubmitStartAssessment')).toBeLessThan(urls.indexOf('SubmitOwnerVideo'));
    expect(app.details!.isOwnerVideoSubmitted).toBe(true);
    expect(texts(s)).toEqual(expect.arrayContaining(['All data synced', 'SYNCED ITEMS']));
  });

  it('a retake before sync drops the video (its file goes) and needs attaching again', async () => {
    const app = await appAtMilestone3();
    app.details!.ownerVideo = {
      status: Status.COMPLETED,
      videoId: 'v1',
      videoPath: '/files/OwnerVideos/old.mp4',
      durationMs: 40_000,
      covered: [0, 1, 2, 3],
    };
    const r = render(app, 'OwnerVideo');
    expect(texts(r)).toContain('00:40 / 01:00');
    await act(async () => handler(r, 'owner-video-retake').props.onPress());
    expect(deletedFiles).toContain('/files/OwnerVideos/old.mp4');
    expect(app.details!.ownerVideo).toMatchObject({
      status: Status.IN_PROGRESS,
      videoPath: null,
    });
    expect(byTestId(r, 'owner-video-empty')).toHaveLength(1);
  });
});
