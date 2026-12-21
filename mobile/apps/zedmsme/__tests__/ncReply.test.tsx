import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, type Capturer, type PhotoData } from '@zed/shared';
import { MsmeAppProvider } from '../src/app/context';
import { AppDrawerHost, AppDrawerOverlay } from '../src/app/AppDrawer';
import type { MsmeApp } from '../src/app/MsmeApp';
import type { NcHelpRequirement } from '../src/api';
import { NcCameraPhotos } from '../src/components/NcCameraPhotos';
import { dedupeRemarks, dueOf, ncNodes } from '../src/components/NcReplies';
import { certificationDetailsOf, normalizeNcDetails, Status, type NcDetails, type Option, type Requirement } from '../src/models';
import { queueOutstanding } from '../src/sync/queue';
import { submitNcCheckpoint } from '../src/sync/submissions';
import { SCREENS } from '../App';
import { FakeServer, makeApp } from './helpers/harness';
import { memoryDb } from './helpers/sqljs';
import { legacyPhoto, writeLegacyLoginRow, writeLegacyPhotoRows, ZED_ID } from './helpers/legacyFixture';

jest.useFakeTimers();
jest.setTimeout(60000);

/**
 * 2026-12-21 (approved design msme-app-nc-reply-design.html; the user: "only show those checkpoints where NC is raised and
 * applicant will upload the relevant document and provide the comment against the same"; "There is no file upload. Applicant have
 * to capture the real picture through the camera"): the NC list as a tree of the raised checkpoints, the reply per checkpoint
 * (Msme/SubmitNcCheckpoint), camera only, Close only once every NC has a reply, the assessor's remark once.
 */

const help = (requirements: NcHelpRequirement[]) => (req: { url: string }) =>
  req.url.includes('/Msme/AppNcHelp') ? { status: '1', help: { certification: 'Bronze', ncCount: 1, requirements } } : { status: '1' };

async function signedInApp(server: FakeServer = new FakeServer(help([]))) {
  const dbs = { loginDb: await memoryDb(), mediaDb: await memoryDb() };
  await writeLegacyLoginRow(dbs.loginDb, 'PW');
  await writeLegacyPhotoRows(dbs.mediaDb);
  const { app } = await makeApp(server, dbs);
  await app.offlineLogin(ZED_ID, 'PW');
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
    for (let i = 0; i < 10; i++) await Promise.resolve();
  });

const hosts = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const pressables = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function');
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root
    .findAll(n => (n.type as unknown) === 'Text')
    .map(n => [n.props.children].flat().filter((c: unknown) => typeof c === 'string' || typeof c === 'number').join(''))
    .filter(t => t !== '');

const bronze = (app: MsmeApp) => certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, 'Bronze')!;
const option = (id: string, label: string, extra: Partial<Option> = {}): Option => ({ id, code: id, label, ...extra });

/**
 * NC 1: requirement 1.1 raised on checkpoint 1 only (Partial, its own remark), requirement 2.3 raised on checkpoints 1 and 3 (No,
 * Partial); checkpoints answered Yes are in the details too, never shown.
 */
function withNc(app: MsmeApp): { r11: Requirement; r23: Requirement; nc: NcDetails } {
  const r11: Requirement = {
    id: '9301',
    code: '1',
    label: 'Roles & Responsibilities at all levels are clearly defined',
    assessorRemarks: 'Organisation chart not available.\nOrganisation chart not available.\nRoles are not written down.',
    options: [
      option('1', 'Organisation chart and roles are documented and approved', { ncRaised: true, ncAnswer: 'Partial' }),
      option('2', 'Roles are communicated to the staff'),
    ],
  };
  const r23: Requirement = {
    id: '9302',
    code: '3',
    label: 'Customer complaints are recorded and resolved',
    assessorRemarks: 'No register.',
    options: [
      option('11', 'A complaint register is kept', { code: '1', ncRaised: true, ncAnswer: 'No', ncRemarks: 'Register missing' }),
      option('12', 'Complaints are answered in a week', { code: '2' }),
      option('13', 'Complaint trends are reviewed every month', { code: '3', ncRaised: true, ncAnswer: 'Partial' }),
    ],
  };
  const nc: NcDetails = {
    products: [],
    sitePhotosSubmitted: true,
    ncDueDate: '2027-02-19',
    parameters: [
      { id: '41', code: '1', label: 'Service 1', requirements: [r11] },
      { id: '42', code: '2', label: 'Service 2', requirements: [r23] },
    ],
  };
  const c = bronze(app);
  c.nc1Status = 1;
  c.activeNcDetails = nc;
  return { r11, r23, nc };
}

describe('NC replies per checkpoint (2026-12-21)', () => {
  it('lists only the raised checkpoints as branches of their requirement, numbered and with their conformance', async () => {
    const app = await signedInApp();
    withNc(app);
    const r = render(app, 'NcDetails', { certificationType: 'Bronze', isSurveillance: false });
    await settle();
    const all = texts(r);
    expect(all).toContain('Close your non-conformances');
    expect(all).toEqual(expect.arrayContaining(['1. Service 1', '2. Service 2', '1.1', '2.3']));
    expect(all).toContain('Roles & Responsibilities at all levels are clearly defined');
    // Raised: 1.1 checkpoint 1, 2.3 checkpoints 1 and 3. Never the Yes ones.
    expect(hosts(r, 'checkpoint-1')).toHaveLength(1);
    expect(hosts(r, 'checkpoint-11')).toHaveLength(1);
    expect(hosts(r, 'checkpoint-13')).toHaveLength(1);
    expect(hosts(r, 'checkpoint-2')).toHaveLength(0);
    expect(hosts(r, 'checkpoint-12')).toHaveLength(0);
    expect(all).not.toContain('Roles are communicated to the staff');
    expect(all.filter(t => t === 'Checkpoint 1')).toHaveLength(2);
    expect(all).toContain('Checkpoint 3');
    expect(all).not.toContain('Checkpoint 2');
    expect(hosts(r, 'nc-conformance')).toHaveLength(3);
    expect(all.filter(t => t === 'Reply needed')).toHaveLength(3);
    expect(pressables(r, 'nc-reply-9302-3')).toHaveLength(1);
    expect(all).toContain('0 of 3 NCs replied');
    // Round 1, the last day as dd-mm-yyyy.
    expect(all.some(t => t.includes('Round 1 · reply by 19-02-2027'))).toBe(true);
  });

  it('without the server flags: the checkpoints the NC help names, else one NC on the whole requirement (never every checkpoint)', async () => {
    const helpOf11: NcHelpRequirement = {
      sectionCode: '1',
      requirementCode: '1',
      requirementName: 'Roles',
      purpose: null as never,
      video: null,
      checkpoints: [{ optionCode: '2', text: 'Roles are communicated to the staff', answer: 'No', remarks: 'Not told', whatToDo: [], templates: [] }],
    };
    const app = await signedInApp(new FakeServer(help([helpOf11])));
    const { r11, r23 } = withNc(app);
    for (const o of [...r11.options!, ...r23.options!]) o.ncRaised = null;
    const r = render(app, 'NcDetails', { certificationType: 'Bronze', isSurveillance: false });
    await settle();
    // 1.1 from the help: checkpoint 2 only.
    expect(hosts(r, 'checkpoint-2')).toHaveLength(1);
    expect(hosts(r, 'checkpoint-1')).toHaveLength(0);
    // 2.3: no help either: one NC on the whole requirement, none of its checkpoints listed.
    for (const id of ['checkpoint-11', 'checkpoint-12', 'checkpoint-13']) expect(hosts(r, id)).toHaveLength(0);
    expect(texts(r)).toContain('Whole requirement');
    expect(pressables(r, 'nc-requirement-9302')).toHaveLength(1);

    const nodes = ncNodes(bronze(app).activeNcDetails, [helpOf11]);
    expect(nodes.map(n => [n.requirementNo, n.no, n.answer])).toEqual([['1.1', 2, 'No'], ['2.3', null, null]]);
  });

  it('saves one checkpoint: its photos and comment to SubmitNcCheckpoint, then the next NC', async () => {
    const server = new FakeServer(help([]));
    const app = await signedInApp(server);
    const { r23 } = withNc(app);
    const cp1 = r23.options![0]!;
    cp1.ncPhotos = [legacyPhoto('ZEDRNTEST00011700000000001', 'a1.jpg'), legacyPhoto('ZEDRNTEST00011700000000002', 'a2.jpg')];
    const r = render(app, 'NcRequirement', { certificationType: 'Bronze', isSurveillance: false, requirementId: '9302', optionCode: '1' });
    await settle();
    expect(texts(r)).toContain('NC 2 of 3');
    act(() => r.root.findAll(n => n.props.testID === 'nc-remarks' && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText('Register started on 18-12-2026'));
    await act(async () => pressables(r, 'nc-submit')[0]!.props.onPress());
    await settle();

    const sent = server.requests.filter(q => q.url.endsWith('/SubmitNcCheckpoint'));
    expect(sent).toHaveLength(2);
    expect(sent[0]!.url).toBe('http://10.0.2.2:5106/mobileapi/msme/SubmitNcCheckpoint');
    expect(sent[0]!.fields).toMatchObject({ userName: ZED_ID, certificationType: 'Bronze', requirementId: '9302', optionCode: '1', isFirst: 'true', isLast: 'false' });
    expect(sent[1]!.fields).toMatchObject({ optionCode: '1', isFirst: 'false', isLast: 'true', msmeRemarks: 'Register started on 18-12-2026' });
    expect(sent[1]!.files![0]).toMatchObject({ name: 'file_data', fileName: 'a2.jpg' });
    expect(server.requests.some(q => q.url.endsWith('/SubmitNcRequirement'))).toBe(false);
    expect(cp1.ncStatus).toBe(Status.SUBMITTED);
    expect(r23.options![2]!.ncStatus ?? null).toBeNull();
    // On to the next NC without a reply (2.3 checkpoint 3).
    expect(texts(r)).toContain('NC 3 of 3');
  });

  it('asks for a photo and a comment before saving, and keeps the reply on the phone when offline', async () => {
    const server = new FakeServer(help([]));
    const app = await signedInApp(server);
    const { r11 } = withNc(app);
    const r = render(app, 'NcRequirement', { certificationType: 'Bronze', isSurveillance: false, requirementId: '9301' });
    await settle();
    await act(async () => pressables(r, 'nc-submit')[0]!.props.onPress());
    await settle();
    expect(server.requests.some(q => q.url.endsWith('/SubmitNcCheckpoint'))).toBe(false);

    const cp = r11.options![0]!;
    cp.ncPhotos = [legacyPhoto('ZEDRNTEST00011700000000001', 'a1.jpg')];
    act(() => r.unmount());
    const again = render(app, 'NcRequirement', { certificationType: 'Bronze', isSurveillance: false, requirementId: '9301' });
    await settle();
    act(() => again.root.findAll(n => n.props.testID === 'nc-remarks' && typeof n.props.onChangeText === 'function')[0]!.props.onChangeText('Chart approved'));
    server.online = false;
    await act(async () => pressables(again, 'nc-submit')[0]!.props.onPress());
    await settle();
    expect(cp.ncStatus).toBe(Status.COMPLETED);
    const jobs = await app.queue.list(ZED_ID);
    expect(jobs.map(j => j.kind)).toContain('ncCheckpoint');

    server.online = true;
    await app.queue.run({ userId: ZED_ID, force: true });
    expect(server.last('SubmitNcCheckpoint')!.fields).toMatchObject({ requirementId: '9301', optionCode: '1', msmeRemarks: 'Chart approved', isLast: 'true' });
    expect(cp.ncStatus).toBe(Status.SUBMITTED);
  });

  it('Close stays disabled until every NC has a reply, then closes', async () => {
    const server = new FakeServer(help([]));
    const app = await signedInApp(server);
    const { r11, r23 } = withNc(app);
    r11.options![0]!.ncStatus = Status.SUBMITTED;
    r11.options![0]!.ncReplyPhotos = 2;
    const r = render(app, 'NcDetails', { certificationType: 'Bronze', isSurveillance: false });
    await settle();
    expect(pressables(r, 'nc-close')[0]!.props.disabled).toBe(true);
    expect(texts(r)).toContain('Reply to all 3 NCs to close them (2 left)');
    expect(texts(r)).toContain('2 photos · comment added');
    expect(texts(r)).toContain('✓ Replied');
    await act(async () => pressables(r, 'nc-close')[0]!.props.onPress());
    expect(server.last('FinalSubmit')).toBeUndefined();
    act(() => r.unmount());

    for (const o of r23.options!.filter(x => x.ncRaised)) o.ncStatus = Status.SUBMITTED;
    const done = render(app, 'NcDetails', { certificationType: 'Bronze', isSurveillance: false });
    await settle();
    expect(texts(done)).toContain('All 3 NCs replied');
    expect(pressables(done, 'nc-close')[0]!.props.disabled).toBe(false);
    await act(async () => pressables(done, 'nc-close')[0]!.props.onPress());
    await settle();
    expect(server.last('FinalSubmit')!.json).toMatchObject({ userName: ZED_ID, certificationType: 'Bronze' });
  });

  it("shows the assessor's remark once: the checkpoint's own, else the requirement's without repeated lines", async () => {
    const app = await signedInApp();
    withNc(app);
    const own = render(app, 'NcRequirement', { certificationType: 'Bronze', isSurveillance: false, requirementId: '9302', optionCode: '1' });
    await settle();
    expect(texts(own).filter(t => t === 'Register missing')).toHaveLength(1);
    expect(texts(own)).not.toContain('No register.');
    act(() => own.unmount());

    const shared = render(app, 'NcRequirement', { certificationType: 'Bronze', isSurveillance: false, requirementId: '9301' });
    await settle();
    expect(texts(shared)).toContain('Organisation chart not available.\nRoles are not written down.');
    expect(dedupeRemarks(' a \n\nA\nb\n a')).toBe('a\nb');
  });

  it('takes photos with the camera only (no gallery, no file, no PDF)', async () => {
    const app = await signedInApp();
    const taken: PhotoData = { ...legacyPhoto('ZEDRNTEST00011700000000001', 'a1.jpg') };
    const capture = jest.fn(async () => taken);
    const capturer: Capturer = { capture, coords: null };
    let photos: PhotoData[] = [];
    let r!: ReactTestRenderer.ReactTestRenderer;
    act(() => {
      r = ReactTestRenderer.create(
        <UiHost>
          <MsmeAppProvider app={app}>
            <NcCameraPhotos photos={photos} onChange={p => (photos = p)} capturer={capturer} store={app.photos} />
          </MsmeAppProvider>
        </UiHost>,
      );
    });
    expect(texts(r)).toContain('0 of 5');
    await act(async () => pressables(r, 'nc-reply-photos-camera')[0]!.props.onPress());
    await act(async () => pressables(r, 'nc-reply-photos-add')[0]!.props.onPress());
    expect(capture).toHaveBeenCalledTimes(2);
    expect(capture.mock.calls.every(c => (c as unknown[])[0] === 'camera')).toBe(true);
    expect(photos).toHaveLength(1);
  });

  it('reads the server reply of a checkpoint as sent, and sends a saved reply after sign-in', async () => {
    const server = new FakeServer(help([]));
    const app = await signedInApp(server);
    const nc = normalizeNcDetails({
      status: '1',
      parameters: [{ id: '41', code: '1', label: 'Service 1', requirements: [{ id: '9301', code: '1', options: [{ id: '1', code: '1', label: 'x', ncRaised: true, ncReply: 'done', ncReplyPhotos: 3 }] }] }],
    } as NcDetails);
    const o = nc.parameters![0]!.requirements![0]!.options![0]!;
    expect(o.ncStatus).toBe(Status.SUBMITTED);
    expect(o.ncComment).toBe('done');

    const { r11 } = withNc(app);
    const cp = r11.options![0]!;
    cp.ncStatus = Status.COMPLETED;
    cp.ncComment = 'fixed';
    cp.ncPhotos = [legacyPhoto('ZEDRNTEST00011700000000001', 'a1.jpg')];
    expect(await queueOutstanding(app)).toBeGreaterThanOrEqual(1);
    await app.queue.run({ userId: ZED_ID, force: true });
    expect(server.last('SubmitNcCheckpoint')!.fields).toMatchObject({ requirementId: '9301', optionCode: '1', msmeRemarks: 'fixed' });
    expect((await submitNcCheckpoint(app, 'Bronze', r11, cp)).status).toBe('0'); // already sent: nothing to send
  });

  it('due date: dd-mm-yyyy and the days left', () => {
    expect(dueOf('2027-02-19', new Date(2026, 11, 21))).toEqual({ text: '19-02-2027', days: 60 });
    expect(dueOf('2026-12-21T00:00:00', new Date(2026, 11, 21))).toEqual({ text: '21-12-2026', days: 0 });
    expect(dueOf(null)).toBeNull();
  });
});
