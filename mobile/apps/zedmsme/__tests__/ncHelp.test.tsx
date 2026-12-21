import React from 'react';
import { Linking } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice, type SqlDb } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import type { NcHelpRequirement } from '../src/api';
import { playableVideo, videoOf } from '../src/components/NcHelp';
import { certificationDetailsOf, type CertificationDetails, type Requirement } from '../src/models';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

/** 2026-12-04: the help on an NC requirement (portal Msme/AppNcHelp): video in the app, No / Partial checkpoints, templates. */

const HELP: NcHelpRequirement = {
  sectionCode: '1',
  requirementCode: '1',
  requirementName: 'Leadership roles',
  purpose: 'Shows who leads quality in the unit.',
  video: { kind: 'youtube', src: 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ' },
  checkpoints: [
    {
      optionCode: '1',
      text: 'Roles are defined',
      answer: 'Partial',
      remarks: 'Only two roles are written down',
      whatToDo: ['Write the roles of every head of section'],
      templates: [{ id: 71, name: 'Quality policy', fileType: 'docx', fileName: 'Quality policy.docx' }],
    },
  ],
};

async function signedInApp(server: FakeServer) {
  const dbs: { loginDb: SqlDb; mediaDb: SqlDb } = { loginDb: await memoryDb(), mediaDb: await memoryDb() };
  await writeLegacyLoginRow(dbs.loginDb, 'PW');
  await writeLegacyPhotoRows(dbs.mediaDb);
  const { app } = await makeApp(server, dbs);
  await app.offlineLogin(ZED_ID, 'PW');
  await app.session.signedIn(ZED_ID, 'h1.token');
  return app;
}

function render(app: MsmeApp, name: string, params?: Record<string, unknown>) {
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
    for (let i = 0; i < 6; i++) await Promise.resolve();
  });

const pressables = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function');
const nodes = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id);
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => n.props.children != null)
    .flatMap(n => [n.props.children].flat())
    .filter((c): c is string => typeof c === 'string')
    .join('\n');

/** An open NC of the level on requirement 1.1 (with the old video link) of parameter 1. */
function withNc(app: MsmeApp, type: 'Bronze' | 'Silver') {
  const status = app.user!.MsmeDetails!.msmeStatus!;
  const r1: Requirement = { id: '9301', code: '1', options: [{ id: '1', code: '1', label: 'Roles are defined' }], assessorRemarks: 'missing', videoUrl: 'https://youtu.be/dQw4w9WgXcQ' };
  const nc = { products: [], parameters: [{ id: '41', code: '1', label: 'Leadership', requirements: [r1] }], sitePhotosSubmitted: true };
  if (type === 'Silver') status.silver = { ...(status.bronze as CertificationDetails), activeNcDetails: nc } as CertificationDetails;
  else certificationDetailsOf(status, 'Bronze')!.activeNcDetails = nc;
}

const PAGE = { isSurveillance: false, requirementId: '9301', elementName: 'Leadership', elementCode: '1', sectionCode: '1' };

describe('NC help (2026-12-04)', () => {
  let openURL: jest.SpyInstance;
  beforeEach(() => {
    openURL = jest.spyOn(Linking, 'openURL').mockResolvedValue(undefined);
  });
  afterEach(() => openURL.mockRestore());

  // 2026-12-21 (NC design): one NC per raised checkpoint; "How to close it" lists what to do, the template (Download) and the video.
  it('Silver: the checkpoint the help names, its remark once, what to do, its template and the video', async () => {
    const server = new FakeServer(req => (req.url.includes('/Msme/AppNcHelp') ? { status: '1', help: { certification: 'Silver', ncCount: 1, requirements: [HELP] } } : { status: '1' }));
    const app = await signedInApp(server);
    withNc(app, 'Silver');
    const r = render(app, 'NcRequirement', { certificationType: 'Silver', ...PAGE });
    await settle();

    const asked = server.requests.find(q => q.url.includes('/Msme/AppNcHelp'))!;
    expect(asked.url).toContain('certification=Silver&surveillance=false');
    expect(nodes(r, 'nc-how-to').length).toBeGreaterThan(0);
    // The NC details on the phone do not mark the checkpoint: the help does (checkpoint 1, Partial).
    expect(nodes(r, 'checkpoint-1').length).toBeGreaterThan(0);
    const all = texts(r);
    expect(all).toContain('Checkpoint 1');
    expect(all).toContain('Partial');
    // The checkpoint's own remark, not the requirement's.
    expect(all).toContain('Only two roles are written down');
    expect(all).not.toContain('missing');
    expect(all).toContain('Write the roles of every head of section');
    expect(all).toContain('Quality policy');
    // The options' link out is gone on this screen; the submit is unchanged.
    expect(pressables(r, 'req-video-1')).toHaveLength(0);
    expect(pressables(r, 'nc-submit').length).toBeGreaterThan(0);

    const device = zedDevice() as unknown as Record<string, unknown>;
    const playVideo = jest.fn();
    const openFile = jest.fn();
    device.playVideo = playVideo;
    device.openFile = openFile;
    const download = jest.spyOn(zedDevice(), 'downloadFile');

    await act(async () => pressables(r, 'nc-help-video')[0]!.props.onPress());
    await settle();
    expect(playVideo).toHaveBeenCalledWith('youtube', 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ', '1. Leadership');
    expect(openURL).not.toHaveBeenCalled();

    await act(async () => pressables(r, 'nc-help-template-71')[0]!.props.onPress());
    await settle();
    expect(download).toHaveBeenCalledWith(
      'http://10.0.2.2:5106/Msme/AppNcSample?certification=Silver&surveillance=false&evidenceId=71',
      'Quality policy.docx',
      'h1.token',
    );
    expect(openFile).toHaveBeenCalledWith(
      '/cache/downloads/Quality policy.docx',
      'Quality policy.docx',
      'application/vnd.openxmlformats-officedocument.wordprocessingml.document',
    );
    delete device.playVideo;
    delete device.openFile;
  });

  // 2026-12-15 (the user, on a Bronze Desktop + Onsite case: the NC screen "is not as per instruction (checkpoint wise)"): Bronze
  // has NC rounds too, so its NC screen asks for the help and lists the checkpoints answered No / Partial, as Silver's.
  it('Bronze: the help is asked and the checkpoints are shown, as for Silver', async () => {
    const server = new FakeServer(req => (req.url.includes('/Msme/AppNcHelp') ? { status: '1', help: { certification: 'Bronze', ncCount: 1, requirements: [HELP] } } : { status: '1' }));
    const app = await signedInApp(server);
    withNc(app, 'Bronze');
    const r = render(app, 'NcRequirement', { certificationType: 'Bronze', ...PAGE });
    await settle();
    expect(server.requests.some(q => q.url.includes('AppNcHelp'))).toBe(true);
    expect(nodes(r, 'nc-how-to').length).toBeGreaterThan(0);
    expect(texts(r)).toContain('Write the roles of every head of section');
  });

  // 2026-12-21: neither the server nor the help says which checkpoints: one NC on the whole requirement (never every checkpoint),
  // with the requirement's video under "How to close it", for Bronze too.
  it('Bronze without help from the portal: one NC on the whole requirement, the requirement video in the app', async () => {
    const server = new FakeServer(req => (req.url.includes('/Msme/AppNcHelp') ? { status: '1', help: { certification: 'Bronze', ncCount: 0, requirements: [] } } : { status: '1' }));
    const app = await signedInApp(server);
    withNc(app, 'Bronze');
    const r = render(app, 'NcRequirement', { certificationType: 'Bronze', ...PAGE });
    await settle();
    expect(texts(r)).toContain('Whole requirement');
    expect(nodes(r, 'checkpoint-1')).toHaveLength(0);
    expect(pressables(r, 'nc-help-video')).toHaveLength(1);
    expect(pressables(r, 'req-video-1')).toHaveLength(0);
  });

  it('without the help (older portal): the requirement video still plays inside the app', async () => {
    const server = new FakeServer(req => (req.url.includes('/Msme/AppNcHelp') ? { status: '0', errorMessage: 'x' } : { status: '1' }));
    const app = await signedInApp(server);
    withNc(app, 'Silver');
    const r = render(app, 'NcRequirement', { certificationType: 'Silver', ...PAGE });
    await settle();
    expect(nodes(r, 'nc-help-checkpoints')).toHaveLength(0);
    const device = zedDevice() as unknown as Record<string, unknown>;
    const playVideo = jest.fn();
    device.playVideo = playVideo;
    await act(async () => pressables(r, 'nc-help-video')[0]!.props.onPress());
    await settle();
    expect(playVideo).toHaveBeenCalledWith('youtube', 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ', '1. Leadership');
    delete device.playVideo;
  });

  it('plays only YouTube embeds and https addresses', () => {
    expect(videoOf('https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=10')).toEqual({ kind: 'youtube', src: 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ' });
    expect(videoOf('https://youtu.be/dQw4w9WgXcQ?si=abc')).toEqual({ kind: 'youtube', src: 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ' });
    expect(videoOf('https://m.youtube.com/shorts/dQw4w9WgXcQ')).toEqual({ kind: 'youtube', src: 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ' });
    expect(videoOf(' https://videos.example.org/a.mp4 ')).toEqual({ kind: 'file', src: 'https://videos.example.org/a.mp4' });
    expect(videoOf('https://example.org/watch/page')).toEqual({ kind: 'page', src: 'https://example.org/watch/page' });
    expect(videoOf('http://example.org/a.mp4')).toBeNull();
    expect(videoOf('javascript:alert(1)')).toBeNull();
    expect(videoOf('https://user@example.org/a.mp4')).toBeNull();
    expect(videoOf(null)).toBeNull();
    expect(playableVideo({ kind: 'youtube', src: 'https://www.youtube.com/embed/dQw4w9WgXcQ' })).toBeNull();
    expect(playableVideo({ kind: 'page', src: 'http://example.org' })).toBeNull();
    expect(playableVideo({ kind: 'file', src: 'https://example.org/a.mp4' })).toEqual({ kind: 'file', src: 'https://example.org/a.mp4' });
  });
});
