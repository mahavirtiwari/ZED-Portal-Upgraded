import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice, type PhotoData } from '@zed/shared';
import { SCREENS } from '../App';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import { MsmeAppProvider } from '../src/app/context';
import type { MsmeApp } from '../src/app/MsmeApp';
import { keptTour } from '../src/screens/SiteTourScreen';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { writeLegacyLoginRow, ZED_ID } from './helpers/legacyFixture';
import { memoryDb } from './helpers/sqljs';
import { steppedCamera } from '../../../packages/shared/__tests__/helpers/steppedCamera';
import type { SceneName } from '../../../packages/shared/__tests__/helpers/twoViews';

jest.useFakeTimers();
jest.setTimeout(60000);

/** 2026-12-30 (the user, rule 59): the unit's site tour of a remote assessment, by the Admin's sections, plus "Other pictures". */
const SECTIONS = [
  { id: 'entrance', title: 'Unit entrance and signage', hint: 'Gate, unit name board', min: 1, max: 1, count: 1 },
  { id: 'store', title: 'Raw material store', hint: 'Receipt area, racks', min: 2, max: 5, count: 1 },
];
const OPEN = { status: '1', open: true, sections: SECTIONS, otherCount: 0, otherMax: 50 };
const CLOSED = { status: '1', open: false, sections: [], otherCount: 0, otherMax: 0 };

let tour: Record<string, unknown>;
let accept: (req: SentRequest) => Record<string, unknown>;

async function start(screen: string, params: Record<string, unknown>, kept: string[] = []) {
  const server = new FakeServer((req: SentRequest) => {
    if (req.url.includes('GetRemoteSiteTour')) return tour;
    if (req.url.includes('SubmitRemoteSiteTourPhoto')) return accept(req);
    return { status: '1' };
  });
  const loginDb = await memoryDb();
  await writeLegacyLoginRow(loginDb, 'PW');
  const { app } = await makeApp(server, { loginDb, mediaDb: await memoryDb() });
  await app.offlineLogin(ZED_ID, 'PW');
  const pictures: Array<{ section: string; photo: PhotoData }> = [];
  for (const [i, section] of kept.entries()) {
    const photo: PhotoData = { photoId: `P${i}`, photo: `BASE64-${i}`, photoPath: `/files/p${i}.jpg`, timeStamp: 'Dec 30, 2026 11:05 AM', associatedId: app.associatedId!, status: 0, isPdf: false };
    await app.photos.insert(photo);
    pictures.push({ section, photo: { ...photo, photo: null } });
  }
  const surveillance = params.isSurveillance === true;
  if (kept.length)
    app.user!.remoteTours = { [`${surveillance ? 'surveillance' : 'certification'}:${String(params.certificationType)}`]: { open: true, sections: SECTIONS, otherCount: 0, otherMax: 50, pictures } };
  const r = render(app, screen, params);
  await settle();
  return { app, server, r };
}

function render(app: MsmeApp, name: string, params: Record<string, unknown>) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <MsmeAppProvider app={app}>
          <AppDrawerHost>
            <StackNavigator screens={SCREENS} initial={{ name, params }} overlay={<AppDrawerOverlay />} />
          </AppDrawerHost>
        </MsmeAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const settle = () =>
  act(async () => {
    await jest.advanceTimersByTimeAsync(50);
  });
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
const pressable = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
const press = async (r: ReactTestRenderer.ReactTestRenderer, id: string) => {
  await act(async () => {
    pressable(r, id)!.props.onPress();
    await jest.advanceTimersByTimeAsync(100);
  });
};
const sent = (s: FakeServer) => s.requests.filter(q => q.url.includes('SubmitRemoteSiteTourPhoto'));

beforeEach(() => {
  tour = OPEN;
  accept = () => ({ status: '1' });
});

describe('Site tour of a remote assessment', () => {
  it('shows the sections with what is still needed, and no + where the section is full', async () => {
    const { server, r } = await start('SiteTour', { certificationType: 'Silver' });
    const t = texts(r);
    expect(t).toEqual(expect.arrayContaining(['Site Tour', 'Unit entrance and signage', '1 added', 'Raw material store', '1 of 2 needed', 'Other pictures', '0 added', 'Send pictures to the assessor']));
    expect(t).toContain('Take the pictures your assessor asks for in the meeting. Put each picture in its section.');
    expect(pressable(r, 'site-tour-add-entrance')).toBeUndefined();
    expect(pressable(r, 'site-tour-add-store')).toBeDefined();
    expect(pressable(r, 'site-tour-add-other')).toBeDefined();
    expect(server.requests.find(q => q.url.includes('GetRemoteSiteTour'))!.url).toContain('/mobileapi/msme/');
    act(() => r.unmount());
  });

  it('sends each picture with its section and removes it from the phone', async () => {
    const { app, server, r } = await start('SiteTour', { certificationType: 'Silver' }, ['store', '']);
    expect(texts(r)).toEqual(expect.arrayContaining(['2 added', '1 added']));
    await press(r, 'site-tour-send');
    expect(sent(server).map(q => [q.json!.section, (q.json!.photo as PhotoData).photo])).toEqual([['store', 'BASE64-0'], [undefined, 'BASE64-1']]);
    expect(sent(server)[0]!.json).toMatchObject({ certificationType: 'Silver' });
    expect(keptTour(app, 'Silver', false).pictures).toEqual([]);
    expect(await app.photos.get('P0')).toBeNull();
    act(() => r.unmount());
  });

  it('keeps on the phone what the server refused, and says why', async () => {
    accept = req => ((req.json!.photo as PhotoData).photoId === 'P1' ? { status: '0', errorMessage: 'The section is full.' } : { status: '1' });
    const { app, server, r } = await start('SiteTour', { certificationType: 'Silver' }, ['store', 'store', '']);
    await press(r, 'site-tour-send');
    expect(sent(server)).toHaveLength(2);
    expect(keptTour(app, 'Silver', false).pictures.map(p => p.photo.photoId)).toEqual(['P1', 'P2']);
    expect((await app.photos.get('P1'))!.photo).toBe('BASE64-1');
    act(() => r.unmount());
  });

  it('keeps every picture while there is no connection', async () => {
    const { app, server, r } = await start('SiteTour', { certificationType: 'Silver' }, ['store']);
    server.online = false;
    await press(r, 'site-tour-send');
    expect(keptTour(app, 'Silver', false).pictures).toHaveLength(1);
    expect((await app.photos.get('P0'))!.photo).toBe('BASE64-0');
    act(() => r.unmount());
  });

  // 2026-12-30 (the user): "Screen pictures should be blocked completely" - the unit's own tour as the assessor's.
  it.each([['store'], ['']])('keeps a real picture and refuses one of a screen (section "%s")', async section => {
    const id = section || 'other';
    const { app, r } = await start('SiteTour', { certificationType: 'Silver' });
    let scene: SceneName = 'laptop filling the picture';
    const camera = steppedCamera(zedDevice(), () => scene);
    jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///cache/cap.jpg', tempPath: '/cache/cap.jpg' } as never);
    const take = async () => {
      pressable(r, `site-tour-add-${id}`)!.props.onPress();
      for (let i = 0; i < 40; i++) await act(async () => void (await jest.advanceTimersByTimeAsync(100)));
    };
    // The refusal's button takes the picture again: Cancel at the second refusal.
    let refused = 0;
    const answer = camera.alert.getMockImplementation()!;
    camera.alert.mockImplementation((title, message, buttons = []) => {
      if (title === 'Picture not accepted' && ++refused === 2) setTimeout(() => buttons[0]?.onPress?.(), 0);
      else answer(title, message, buttons);
    });
    await take();
    expect(refused).toBe(2);
    expect(camera.steps[0]).toBe('Now take one step to the side');
    expect(keptTour(app, 'Silver', false).pictures).toEqual([]);

    scene = 'machine in a hall';
    await take();
    expect(keptTour(app, 'Silver', false).pictures.map(p => p.section)).toEqual([section]);
    act(() => r.unmount());
    camera.alert.mockRestore();
  });

  it('takes no picture once the assessment is submitted', async () => {
    tour = CLOSED;
    const { r } = await start('SiteTour', { certificationType: 'Silver' });
    expect(texts(r).join(' ')).toContain('Pictures cannot be sent now');
    expect(pressable(r, 'site-tour-add-other')).toBeUndefined();
    expect(pressable(r, 'site-tour-send')).toBeUndefined();
    act(() => r.unmount());
  });

  it('asks the surveillance service for a remote surveillance', async () => {
    const { server, r } = await start('SiteTour', { certificationType: 'Gold', isSurveillance: true }, ['store']);
    await press(r, 'site-tour-send');
    expect(server.requests.filter(q => q.url.includes('RemoteSiteTour')).every(q => q.url.includes('/surveillancemobileapi/msme/'))).toBe(true);
    expect(sent(server)).toHaveLength(1);
    act(() => r.unmount());
  });

  it('is offered on the Remote Assessment screen after the details are submitted, and only when the server takes pictures', async () => {
    const open = async (submitted: boolean) => {
      const { app, r } = await start('CertificationOptions', { certificationType: 'Silver' });
      app.user!.remoteAssessmentData = { isSelfieSubmitted: submitted, certificationType: 'Silver' };
      act(() => r.unmount());
      const d = render(app, 'RemoteAssessmentDetails', { certificationType: 'Silver' });
      await settle();
      const shown = pressable(d, 'remote-site-tour') !== undefined;
      act(() => d.unmount());
      return shown;
    };
    expect(await open(false)).toBe(false);
    expect(await open(true)).toBe(true);
    tour = CLOSED;
    expect(await open(true)).toBe(false);
  });
});
