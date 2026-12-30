import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { Text } from 'react-native';
import { UiHost, zedDevice } from '@zed/shared';
import { SaAppProvider } from '../src/app/context';
import { useInlineCapture, useSaPhotoCapture } from '../src/photo/capture';
import { deletedFiles, FakeServer, makeApp } from './helpers/harness';

/**
 * 2026-12-30 (the user: "check that the app is fake GPS proof", and a picture dated 7 PM that arrived at 4 PM): no picture while the
 * phone's time can be wrong, and none at a mocked location.
 */
const SHOT = { uri: 'file:///cam/1.jpg', tempPath: '/cam/1.jpg' };
const good = { autoTime: true, utcOffsetMinutes: 330, now: 0, serverTime: 0 };

const cases: [string, () => { take: () => Promise<unknown> }][] = [
  ['meeting, site and tour pictures', () => { const c = useInlineCapture(); return { take: () => c.capture() }; }],
  ['the other pictures', () => { const c = useSaPhotoCapture(); return { take: () => c.capture('camera') }; }],
];

describe.each(cases)('%s', (_name, useTake) => {
  let take!: () => Promise<unknown>;
  let r!: ReactTestRenderer.ReactTestRenderer;
  let camera: jest.SpyInstance;

  beforeEach(async () => {
    const { app } = await makeApp(new FakeServer());
    camera = jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue(SHOT as never);
    const Probe = () => {
      take = useTake().take;
      return <Text>probe</Text>;
    };
    act(() => {
      r = ReactTestRenderer.create(
        <UiHost>
          <SaAppProvider app={app}>
            <Probe />
          </SaAppProvider>
        </UiHost>,
      );
    });
  });
  afterEach(() => {
    act(() => r.unmount());
    jest.restoreAllMocks();
  });

  /** Takes a picture; a refusal may leave a dialog open, so the picture is not waited for. */
  const press = async () => {
    let result: unknown = 'open';
    await act(async () => {
      take().then(x => { result = x; });
      for (let i = 0; i < 20; i++) await Promise.resolve();
    });
    return result;
  };

  it.each([
    ['the time is not automatic', { ...good, autoTime: false }],
    ['the time zone is not India', { ...good, utcOffsetMinutes: 240 }],
    ['the clock is three hours ahead of the server', { ...good, now: 3 * 3600_000 + 1000, serverTime: 1000 }],
  ])('opens no camera when %s', async (_what, clock) => {
    jest.spyOn(zedDevice(), 'getClock').mockReturnValue(clock);
    expect(await press()).toBeNull();
    expect(camera).not.toHaveBeenCalled();
  });

  it('opens no camera at a mocked location', async () => {
    jest.spyOn(zedDevice(), 'getCurrentLocation').mockRejectedValue(Object.assign(new Error('mocked'), { code: 'MOCKED' }));
    await press();
    expect(camera).not.toHaveBeenCalled();
  });

  it('opens the camera at a real location; a picture during which the time was changed is dropped', async () => {
    const clock = jest.spyOn(zedDevice(), 'getClock').mockReturnValue(good);
    camera.mockImplementation(async () => {
      clock.mockReturnValue({ ...good, autoTime: false });
      return SHOT;
    });
    expect(await press()).toBeNull();
    expect(camera).toHaveBeenCalledTimes(1);
    expect(deletedFiles).toContain(SHOT.tempPath);
  });
});
