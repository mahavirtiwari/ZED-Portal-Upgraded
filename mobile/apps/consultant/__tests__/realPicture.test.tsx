import React from 'react';
import { Alert } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { useInlineCapture, type InlinePhoto } from '../src/photo/capture';
import { EVIDENCE_SITE_TOUR, type AssessmentDetails } from '../src/models';
import { twoViews } from '../../../packages/shared/__tests__/helpers/twoViews';
import { deletedFiles, FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

/**
 * 2026-12-30 (the user: "Block completely", "Please capture the real picture."): a site tour photo is taken twice, one step
 * apart, and a picture of a screen is never saved. The check itself is tested in packages/shared (realPicture.test.ts).
 */
jest.setTimeout(60000);

const SECTIONS = [{ id: 'forge', no: 1, title: 'Forge shop', hint: 'Furnaces', min: 1, max: 3, uploaded: 0 }];
const REAL = twoViews('machine in a hall', 1);
const SCREEN = twoViews('laptop on a desk, dim room', 1);
type Picture = typeof REAL.first;

/** The camera gives these pictures one after the other. */
function camera(pictures: Picture[]) {
  const d = zedDevice() as unknown as Record<string, unknown>;
  let n = 0;
  const b64 = (b: Uint8Array) => Buffer.from(b).toString('base64');
  d.capturePhoto = async () => (n < pictures.length ? { uri: String(n), tempPath: `/tmp/${n++}.jpg` } : null);
  d.greyPicture = async (uri: string) => {
    const p = pictures[Number(uri)]!;
    return { width: p.width, height: p.height, grey: b64(p.data), detail: b64(p.detail!), detailSize: p.detailSize!, focal35: 0 };
  };
  d.processImageInlineQuality = async (uri: string) => ({ base64: `PHOTO${uri}`, timeStamp: 'Oct 24, 2026 3:05 PM', width: 960, height: 1280 });
  return () => n;
}

/** Answers every message with its right-hand button, or Cancel; the titles and texts shown. */
function answers(...go: boolean[]) {
  const shown: string[] = [];
  jest.spyOn(Alert, 'alert').mockImplementation((title, message, buttons) => {
    shown.push(`${title}|${message}`);
    const cancel = buttons?.find(b => b.style === 'cancel');
    const yes = go.shift() ?? false;
    setTimeout(() => (yes || !cancel ? buttons?.[buttons.length - 1] : cancel)?.onPress?.(), 0);
  });
  return shown;
}

const mounted: ReactTestRenderer.ReactTestRenderer[] = [];
afterEach(() => {
  act(() => mounted.splice(0).forEach(r => r.unmount()));
  jest.restoreAllMocks();
});

function show(app: SaApp, child: React.ReactElement) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>{child}</SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const handler = (r: ReactTestRenderer.ReactTestRenderer, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
async function until(done: () => boolean) {
  for (let i = 0; i < 400 && !done(); i++) await act(async () => new Promise<void>(resolve => setTimeout(resolve, 25)));
  expect(done()).toBe(true);
}

async function tourApp() {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(loginAnswer({ siteTourSections: SECTIONS } as Partial<AssessmentDetails>), SA_ID, ZED_ID);
  deletedFiles.length = 0;
  return app;
}

const COORDS = { latitude: '28.6139', longitude: '77.209', time: Date.now() } as never;
const viewfinder = (r: ReactTestRenderer.ReactTestRenderer) => JSON.stringify(r.toJSON());

describe('site tour photo', () => {
  it('a real place is taken twice and saved', async () => {
    const app = await tourApp();
    const taken = camera([REAL.first, REAL.second]);
    const shown = answers(true);
    const r = show(app, <StackNavigator screens={SCREENS} initial={{ name: 'NewSitePhoto', params: { section: 'forge', coords: COORDS } }} />);
    await until(() => viewfinder(r).includes('PHOTO0'));
    expect(taken()).toBe(2);
    expect(shown[0]).toBe('Now take one step to the side|Take a second picture of the same place from there. Keep the same things in the picture.');
    expect(deletedFiles.sort()).toEqual(['/tmp/0.jpg', '/tmp/1.jpg']);
    act(() => handler(r, 'site-photo-comment', 'onChangeText').props.onChangeText('furnace'));
    await act(async () => handler(r, 'site-photo-submit').props.onPress());
    const saved = await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR);
    expect(saved.map(p => p.photo)).toEqual(['PHOTO0']);
  });

  it('a picture of a screen is refused and nothing is saved', async () => {
    const app = await tourApp();
    camera([SCREEN.first, SCREEN.second]);
    const shown = answers(true, false);
    const r = show(app, <StackNavigator screens={SCREENS} initial={{ name: 'NewSitePhoto', params: { section: 'forge', coords: COORDS } }} />);
    await until(() => shown.length === 2 && deletedFiles.length === 2);
    expect(shown[1]).toContain('Picture not accepted|Please capture the real picture.');
    expect(viewfinder(r)).not.toContain('PHOTO');
    expect(await app.store.evidencesOfType(app.userId, EVIDENCE_SITE_TOUR)).toHaveLength(0);
  });

  it('retaking an older photo is checked too: a screen leaves the older photo as it was', async () => {
    const app = await tourApp();
    await app.store.saveEvidence(app.userId, { photoId: 'p1', evidenceId: 'e1', photo: 'OLD', type: EVIDENCE_SITE_TOUR, comment: '[Forge shop] furnace' });
    camera([SCREEN.first, SCREEN.second]);
    const shown = answers(true, false);
    const r = show(app, <StackNavigator screens={SCREENS} initial={{ name: 'NewSitePhoto', params: { evidenceId: 'e1', coords: COORDS } }} />);
    await until(() => viewfinder(r).includes('OLD'));
    act(() => {
      r.root.findAll(n => typeof n.props.onShutter === 'function')[0]!.props.onShutter();
    });
    await until(() => shown.length === 2 && deletedFiles.length === 2);
    await act(async () => handler(r, 'site-photo-submit').props.onPress());
    expect((await app.store.evidence(app.userId, 'e1'))?.photo).toBe('OLD');
  });
});

describe('capture()', () => {
  type Capture = ReturnType<typeof useInlineCapture>['capture'];
  async function hook() {
    const app = await tourApp();
    let capture!: Capture;
    const Probe = () => {
      capture = useInlineCapture().capture;
      return null;
    };
    show(app, <Probe />);
    return () => capture;
  }
  async function run(call: () => Promise<InlinePhoto | null>) {
    let out: InlinePhoto | null | undefined;
    act(() => {
      call().then(p => (out = p));
    });
    await until(() => out !== undefined);
    return out;
  }

  it('without real: one picture, as before', async () => {
    const capture = await hook();
    const taken = camera([SCREEN.first]);
    const shown = answers();
    const p = await run(() => capture()({ coords: COORDS }));
    expect(p?.base64).toBe('PHOTO0');
    expect(p).not.toHaveProperty('real');
    expect([taken(), shown.length]).toEqual([1, 0]);
  });

  it('real: says so; not moved: asks for a step; cancelled: null', async () => {
    const capture = await hook();
    camera([REAL.first, REAL.first, REAL.second]);
    const shown = answers(true, true);
    expect(await run(() => capture()({ coords: COORDS, real: true }))).toMatchObject({ base64: 'PHOTO0', real: 'real' });
    expect(shown[1]).toContain('Please move one step|');
    camera([REAL.first, REAL.first]);
    answers(true, false);
    expect(await run(() => capture()({ coords: COORDS, real: true }))).toBeNull();
  });
});
