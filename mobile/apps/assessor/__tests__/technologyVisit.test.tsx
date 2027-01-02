/** 2026-12-30 (rule 64): the onsite visit of an incentive scheme like a site assessment (schemes/technologyVisit.ts, TechnologyVisitScreens.tsx). */
import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { signIn } from '../src/flows/login';
import { schemeUser, type SchemeShot } from '../src/schemes/schemeVisits';
import { groupAnswers, itemProblems, labelMatches, POINTS, resultProblems, serialKey, slotParts, techVisitView, totals, eligibleOf, visitSteps } from '../src/schemes/technologyVisit';
import type { SchemeVisitAnswer, SchemeVisitDetail } from '../src/schemes/visits';
import { syncSchemeVisits } from '../src/sync/queue';
import { twoViews } from '../../../packages/shared/__tests__/helpers/twoViews';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { SA_ID } from './helpers/fixtures';

jest.setTimeout(120000);

const ID = 640;
const REAL = twoViews('machine in a hall', 1);
const answer = (n: number, field: string, label: string, over: Partial<SchemeVisitAnswer> = {}): SchemeVisitAnswer => ({ path: `technologies/${n}/${field}`, field, label, type: 'text', value: 'x', checkOnsite: true, ...over });
const technology = (n: number, name: string, amount: string) => ({
  index: n,
  title: name,
  answers: [
    answer(n, 'name', 'Name of the technology', { value: name }),
    answer(n, 'invoiceNo', 'Invoice number', { value: `INV-${n + 1}` }),
    answer(n, 'invoice', 'Invoice copy', { type: 'document', value: null, files: [{ name: `inv${n}.pdf`, isPdf: true }] }),
    answer(n, 'ca', 'CA certificate', { type: 'document', value: null, files: [{ name: `ca${n}.jpg`, isPdf: false }] }),
    answer(n, 'amount', 'Amount Paid', { type: 'amount', value: amount, isClaim: true, checkOnsite: false }),
  ],
});
const FIELDS = ['name', 'invoiceNo', 'invoice', 'ca'];

/** Two technologies, Rs. 4,20,000 and Rs. 2,60,000; share 60%, at most Rs. 3,00,000. */
function detail(over: Partial<SchemeVisitDetail> = {}): SchemeVisitDetail {
  return {
    applicationId: ID, zedId: 'ZEDMSME000640', unitName: 'Sharma Precision', address: 'Plot 12, Pune', schemeCode: 'TU_DIRECT', schemeName: 'Technology Upgradation',
    status: 'OnsiteWithAssessor', open: true, visitVersion: 2, verifierName: 'Anil Verma', claimAmount: 680000, eligibleAmount: 300000, sharePercent: 60, maxAmount: 300000,
    photosMin: 1, photosMax: 5, sitePhotos: [], sitePhotosMin: 2, sitePhotosMax: 5,
    sections: [{ key: 'technologies', title: 'Technologies', repeating: true, items: [technology(0, 'CNC lathe', '420000'), technology(1, 'Laser cutter', '260000')] }],
    places: [
      ...[0, 1].flatMap(n => FIELDS.map(f => ({ path: `technologies/${n}/${f}`, label: f, section: 'technologies', index: n, field: f }))),
      { path: '_bank/0/account', label: 'Account details', section: '_bank', index: 0, field: 'account' },
      { path: '_bank/0/cheque', label: 'Cancelled cheque', section: '_bank', index: 0, field: 'cheque' },
    ],
    items: [
      { section: 'technologies', index: 0, title: 'CNC lathe', photos: [], technology: true, claimed: 420000, claimMake: 'Alpha', claimModel: 'VX-45' },
      { section: 'technologies', index: 1, title: 'Laser cutter', photos: [], technology: true, claimed: 260000, claimMake: 'Beam', claimModel: 'L200' },
    ],
    checks: {},
    bank: { unitName: 'Sharma Precision', accountNo: '1234567890', ifscCode: 'SBIN0000001', bankName: 'SBI', branch: 'Pune', cheque: [{ name: 'cheque.jpg', isPdf: false }], checkOnsite: true },
    submitChecklist: [{ id: 'documents', text: 'I have checked every document.' }, { id: 'photos', text: 'The photos are real.' }],
    ...over,
  } as SchemeVisitDetail;
}

const shot = (n: string): SchemeShot => ({ base64: 'IMG' + n, timeStamp: 'Dec 30, 2026 11:05 AM', coords: { latitude: 18.5204, longitude: 73.8567 } });
const name = (r: SentRequest) => r.url.split('/SchemeVisits/')[1]?.split('?')[0] ?? '';

function server(over: (r: SentRequest) => unknown = () => undefined) {
  let n = 0;
  // As the real server: the visit is under way once punched in.
  let punched = false;
  return new FakeServer(r => {
    const custom = over(r);
    if (custom !== undefined) return custom;
    if (r.url.endsWith('/SA/SignIn')) return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID, name: 'Anil Verma' }, assessments: [] };
    switch (name(r)) {
      case 'List': return { status: '1', visits: [] };
      case 'Detail': return { status: '1', visit: detail(punched ? started : {}) };
      case 'CheckFace': return { status: '1', faceStatus: 'Match', attempt: 1, attemptsAllowed: 3, retake: false };
      case 'PunchIn': punched = true; return { status: '1', visitStatus: 'OnsiteVisit', visitStartedOn: '2026-12-30T10:12:00' };
      case 'PunchOut': return { status: '1', visitEndedOn: '2026-12-30T12:40:00' };
      case 'SavePhoto': return { status: '1', name: `2026123011070000${++n}0abcdef1.jpg` };
      default: return { status: '1', message: 'Your recommendation is submitted.' };
    }
  });
}
async function signedIn(s: FakeServer) {
  const made = await makeApp(s);
  await signIn(made.app, { assessorId: SA_ID, password: 'Secret1' }, true);
  return made;
}
const calls = (s: FakeServer) => s.requests.map(name).filter(x => x && x !== 'List' && x !== 'Detail');

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];
async function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'SchemeVisit', params: { applicationId: ID } }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  for (let i = 0; i < 4; i++) await act(async () => undefined);
  return r;
}
const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const flat = (c: unknown): string => (Array.isArray(c) ? c.map(flat).join('') : typeof c === 'string' || typeof c === 'number' ? String(c) : '');
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => flat(n.props.children));
const settle = async () => {
  for (let i = 0; i < 6; i++) await act(async () => void (await new Promise(res => setImmediate(res))));
};
const press = async (r: R, id: string) => {
  const node = r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
  if (!node) throw new Error(`nothing to press: ${id}`);
  await act(async () => node.props.onPress());
  await settle();
};
const type = async (r: R, id: string, text: string) => {
  const node = r.root.findAll(n => n.props.testID === id && typeof n.props.onChangeText === 'function')[0];
  if (!node) throw new Error(`no box: ${id}`);
  await act(async () => node.props.onChangeText(text));
  const again = r.root.findAll(n => n.props.testID === id && typeof n.props.onBlur === 'function')[0];
  if (again) await act(async () => again.props.onBlur());
  await settle();
};

// ------------------------------------------------------------------ rules

const started = { visitStartedOn: '2026-12-30T10:12:00', status: 'OnsiteVisit' };
const photos = (n: number) => POINTS.map(p => ({ name: `${p}${n}.jpg`, slot: `onsite/technologies/${n}/${p}` }));
/** Everything done; the parts of `over` replaced. */
function ready(over: Partial<SchemeVisitDetail> = {}, entry0: object = {}) {
  const d = detail();
  return detail({
    ...started,
    remarks: 'Both found.',
    sitePhotos: [{ name: 's1.jpg' }, { name: 's2.jpg' }] as never,
    meeting: { on: '2026-12-30T10:22:00', remarks: 'Held', participants: [], photo: { name: 'm.jpg' } } as never,
    checks: Object.fromEntries(d.places.map(p => [p.path, { status: 'Yes' }])),
    items: d.items.map((i, n) => ({ ...i, photos: photos(n) as never, entry: { make: i.claimMake, model: i.claimModel, serial: `SN-90${n}1`, ...(n === 0 ? entry0 : {}) } })),
    ...over,
  });
}
const codes = (d: SchemeVisitDetail, decision: 'recommend' | 'reject' = 'recommend', reason = '') => resultProblems(techVisitView(d, null), decision, reason, d.remarks ?? '').map(p => p.code);

describe('technology visit rules', () => {
  it('puts every field of the form in its tab', () => {
    const g = groupAnswers([...technology(0, 'CNC', '1').answers, answer(0, 'added', 'A field added by the Admin')]);
    expect(g.details.map(a => a.field)).toEqual(['name', 'added']);
    expect(g.invoice.map(a => a.field)).toEqual(['invoiceNo', 'invoice']);
    expect(g.documents.map(a => a.field)).toEqual(['ca']);
    expect(g.claims.map(a => a.field)).toEqual(['amount']);
  });

  it('compares the label and the serial number without spaces and signs', () => {
    expect(labelMatches('vx 45', 'VX-45')).toBe(true);
    expect(labelMatches('VX-46', 'VX-45')).toBe(false);
    expect(labelMatches('', 'VX-45')).toBeNull();
    expect(serialKey('VX45-0917')).toBe('VX450917');
    expect(serialKey('NA')).toBeNull();
    expect(slotParts('onsite/technologies/1/plate')).toEqual({ section: 'technologies', index: 1, point: 'plate' });
    expect(slotParts('onsite/meeting')).toBeNull();
  });

  it('Recommend needs every step; Reject only the punch in, the reason and the remarks', () => {
    expect(codes(detail())).toEqual(['punchIn']);
    expect(codes(detail(started))).toEqual(['sitePhotos', 'meeting', 'uncheckedItem', 'pictures', 'label', 'uncheckedItem', 'pictures', 'label', 'uncheckedBank', 'remarks']);
    expect(codes(ready())).toEqual([]);
    expect(codes(ready({ remarks: '' }))).toEqual(['remarks']);
    expect(codes(detail({ ...started, remarks: 'Closed' }), 'reject')).toEqual(['reason']);
    expect(codes(detail({ ...started, remarks: 'Closed' }), 'reject', 'Unit closed')).toEqual([]);
  });

  it('the amount may go up or down with a reason; the eligible amount keeps the share and the limit', () => {
    expect(codes(ready({}, { amount: 400000 }))).toEqual(['amountReason']);
    const less = techVisitView(ready({}, { amount: 100000, reason: 'Second hand' }), null);
    expect(resultProblems(less, 'recommend', '', 'x')).toEqual([]);
    expect(totals(less)).toEqual({ claimed: 680000, verified: 360000 });
    expect(eligibleOf(less)).toBe(216000);
    const more = techVisitView(ready({}, { amount: 900000, reason: 'Installation added' }), null);
    expect(resultProblems(more, 'recommend', '', 'x')).toEqual([]);
    expect(eligibleOf(more)).toBe(300000);
  });

  it('a wrong technology counts as Rs. 0 with a reason and needs no pictures; the other goes ahead', () => {
    const d = ready();
    d.checks = { ...d.checks, 'technologies/0/name': { status: 'No', remarks: 'Another machine' } };
    d.items[0] = { ...d.items[0]!, photos: [], entry: null };
    const v = techVisitView(d, null);
    expect(v.items[0]).toMatchObject({ verified: 0, notValid: true, needsPictures: false });
    expect(itemProblems(v, v.items[0]!).map(p => p.code)).toEqual(['amountReason']);
    d.items[0] = { ...d.items[0]!, entry: { reason: 'Not found at the unit' } };
    expect(codes(d)).toEqual([]);
    expect(totals(techVisitView(d, null)).verified).toBe(260000);
  });

  it('a wrong bank account stops the claim; nothing verified stops it too', () => {
    const d = ready();
    expect(codes({ ...d, checks: { ...d.checks, '_bank/0/account': { status: 'No', remarks: 'Other number' } } })).toEqual(['bankNotValid']);
    const none = ready({}, { amount: 0, reason: 'Not found' });
    none.items[1] = { ...none.items[1]!, entry: { ...none.items[1]!.entry, amount: 0, reason: 'Not found' } };
    expect(codes(none)).toEqual(['noAmount']);
  });

  it('one machine cannot be claimed twice', () => {
    const d = ready();
    d.items[1] = { ...d.items[1]!, entry: { ...d.items[1]!.entry, serial: 'sn 9001' } };
    expect(codes(d)).toEqual(['serialUsed']);
    const other = ready();
    other.items[0] = { ...other.items[0]!, serialUsedBy: 'ZEDM000012' };
    expect(codes(other)).toEqual(['serialUsed']);
  });

  it('the steps open one after the other', () => {
    const states = (d: SchemeVisitDetail) => visitSteps(techVisitView(d, null)).map(s => `${s.key}:${s.state}`);
    expect(states(detail())).toEqual(['attendance:pending', 'site:locked', 'meeting:locked', 'items:locked', 'bank:locked', 'result:locked', 'out:locked', 'final:locked']);
    expect(states(detail(started))).toEqual(['attendance:done', 'site:pending', 'meeting:locked', 'items:locked', 'bank:locked', 'result:pending', 'out:locked', 'final:locked']);
    expect(states(ready())).toEqual(['attendance:done', 'site:done', 'meeting:done', 'items:done', 'bank:done', 'result:pending', 'out:locked', 'final:locked']);
  });
});

// ------------------------------------------------------------------ offline

describe('technology visit offline', () => {
  it('keeps everything on the phone and sends it in order, with the visit version', async () => {
    const s = server();
    const { app } = await signedIn(s);
    const d = detail();
    s.online = false;
    await app.schemes.punchIn(d, shot('S'), shot('T'));
    await app.schemes.addPhoto(d, '_site', 0, shot('E'));
    await app.schemes.submitMeeting(d, shot('G'), [{ name: 'Anil Verma', designation: 'DFO Verifier', verifier: true }, { name: 'R. Sharma', designation: 'Owner' }], 'Held');
    await app.schemes.setPoint(d, 'technologies', 0, 'plate', shot('P'), []);
    await app.schemes.setEntry(d, 'technologies', 0, { serial: 'VX45-0917' });
    await app.schemes.setEntry(d, 'technologies', 0, { amount: 400000, reason: 'Used' });
    await app.schemes.punchOut(d, shot('S2'), shot('T2'));
    expect((await app.queue.list(schemeUser(SA_ID))).map(j => j.kind)).toEqual(['schemeStart', 'schemePhoto', 'schemeMeeting', 'schemePhoto', 'schemeSave', 'schemePunchOut']);
    s.online = true;
    await syncSchemeVisits(app, true);
    expect(calls(s)).toEqual(['PunchIn', 'SavePhoto', 'Meeting', 'SavePhoto', 'Save', 'PunchOut']);
    const sent = s.requests.filter(r => calls({ requests: [r] } as FakeServer).length).map(r => r.json!);
    for (const b of sent) expect(b).toMatchObject({ saId: SA_ID, applicationId: ID, visitVersion: 2 });
    expect(sent[0]).toMatchObject({ selfie: { photo: 'IMGS' }, turned: { photo: 'IMGT' } });
    expect(sent[1]).toMatchObject({ section: '_site', index: 0 });
    expect(sent[2]).toMatchObject({ remarks: 'Held', participants: expect.arrayContaining([expect.objectContaining({ name: 'R. Sharma', designation: 'Owner' })]) });
    expect(sent[3]).toMatchObject({ section: 'technologies', index: 0, point: 'plate' });
    // One entry with everything written on the technology.
    expect(sent[4]!.entries).toEqual([expect.objectContaining({ section: 'technologies', index: 0, amount: 400000, reason: 'Used', serial: 'VX45-0917' })]);
    expect(app.schemes.hasUnsent(ID)).toBe(false);
  });

  it('a visit given to another verifier and back starts from the beginning (2027-01-02, rule 78)', async () => {
    let visit = detail();
    const s = server(r => (name(r) === 'Detail' ? { status: '1', visit } : undefined));
    const { app } = await signedIn(s);
    await app.schemes.punchIn(visit, shot('S'), shot('T'));
    await app.schemes.setEntry(visit, 'technologies', 0, { serial: 'VX45-0917' });
    // Sent, and still this officer's visit: what the phone holds stays.
    s.online = true;
    await syncSchemeVisits(app, true);
    visit = detail(started);
    expect(techVisitView((await app.schemes.detail(ID, true)).detail!, app.schemes.draftOf(ID)).started).toBe(true);
    expect(app.schemes.draftOf(ID)?.startSent).toBe(true);
    visit = detail();
    const fresh = (await app.schemes.detail(ID, true)).detail!;
    expect(app.schemes.draftOf(ID)).toBeNull();
    expect(techVisitView(fresh, null).started).toBe(false);
  });
});

// ------------------------------------------------------------------ screens

describe('technology visit screens', () => {
  let toast: jest.SpyInstance;
  let alerts: jest.SpyInstance;
  beforeEach(() => {
    toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    // The last button is pressed: "Capture" of the turned head, "Submit" of the confirmation.
    alerts = jest.spyOn(Alert, 'alert').mockImplementation((_t, _m, buttons) => void buttons?.at(-1)?.onPress?.());
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });
  // The camera's pictures come in twos, one step apart, as the check of a real picture wants them.
  let shots = 0;
  const camera = (views = REAL) => {
    const b64 = (b: Uint8Array) => Buffer.from(b).toString('base64');
    const file = () => ({ uri: `file:///cache/cam${shots}.jpg`, tempPath: `/cache/cam${shots++}.jpg` }) as never;
    shots = 0;
    jest.spyOn(zedDevice(), 'capturePhotoFront').mockResolvedValue({ uri: 'file:///cache/front.jpg', tempPath: '/cache/front.jpg' } as never);
    jest.spyOn(zedDevice(), 'capturePhoto').mockImplementation(async () => file());
    jest.spyOn(zedDevice(), 'greyPicture').mockImplementation(async uri => {
      const p = Number(/cam(\d+)/.exec(uri)![1]) % 2 ? views.second : views.first;
      return { width: p.width, height: p.height, grey: b64(p.data), detail: b64(p.detail!), detailSize: p.detailSize!, focal35: 0 } as never;
    });
    jest.spyOn(zedDevice(), 'downloadFile').mockResolvedValue('/cache/x' as never);
    jest.spyOn(zedDevice(), 'openPdf').mockImplementation(() => undefined as never);
    jest.spyOn(zedDevice(), 'openImage').mockImplementation(() => undefined as never);
  };
  /** Takes a picture that is checked, and waits until it is there (the check takes a moment). */
  const snap = async (r: R, id: string, added: () => number, by = 1) => {
    const before = added();
    await press(r, id);
    for (let i = 0; i < 400 && added() < before + by; i++) await act(async () => new Promise<void>(resolve => setTimeout(resolve, 25)));
    expect(added()).toBe(before + by);
  };
  const selfies = async (r: R) => {
    await press(r, 'visit-selfie-front');
    if (!byTestId(r, 'visit-selfie-turned-image').length) await press(r, 'visit-selfie-turned');
  };

  it('the whole visit, from the punch in to the final submission', async () => {
    const s = server();
    const { app } = await signedIn(s);
    camera();
    const r = await render(app);
    expect(texts(r)).toEqual(expect.arrayContaining(['Technology Visit', 'Anil Verma (DFO Verifier)', 'Rs. 6,80,000']));
    // A closed step says what it needs.
    await press(r, 'visit-step-meeting');
    expect(toast.mock.calls.at(-1)![0]).toBe('Punch in and take the site photos first.');

    await press(r, 'visit-step-attendance');
    await press(r, 'visit-punch-in');
    expect(calls(s)).toEqual([]);
    await selfies(r);
    await press(r, 'visit-punch-in');
    expect(calls(s)).toEqual(['CheckFace', 'PunchIn']);
    await act(async () => void r.root.findAll(n => typeof n.props.onBack === 'function')[0]!.props.onBack());

    await press(r, 'visit-step-site');
    const photos = () => s.requests.filter(q => name(q) === 'SavePhoto').length;
    await snap(r, 'visit-site-add-tap', photos);
    await snap(r, 'visit-site-add-tap', photos);
    expect(shots).toBe(4); // each one twice, the second a step aside
    await press(r, 'visit-site-done');
    expect(byTestId(r, 'visit-steps')).toHaveLength(1);

    await press(r, 'visit-step-meeting');
    expect(byTestId(r, 'visit-participant-fixed')).toHaveLength(1);
    expect(byTestId(r, 'visit-participant-0-remove')).toHaveLength(0);
    await press(r, 'visit-meeting-photo');
    await type(r, 'visit-meeting-remarks', 'Purpose explained');
    await press(r, 'visit-meeting-submit');
    expect(toast.mock.calls.at(-1)![0]).toBe('Please add at least one person from the unit.');
    act(() => void r.root.findAll(n => n.props.testID === 'visit-participant-add' && typeof n.props.onPress === 'function')[0]!.props.onPress());
    await type(r, 'participant-name', 'R. Sharma');
    await type(r, 'participant-designation', 'Owner');
    await press(r, 'participant-add');
    await press(r, 'visit-meeting-submit');
    expect(calls(s)).toContain('Meeting');

    await press(r, 'visit-step-items');
    await press(r, 'visit-item-technologies/0');
    await press(r, 'visit-check-technologies/0/name-valid');
    await type(r, 'visit-amount-verified', '4,00,000');
    expect(byTestId(r, 'visit-amount-reason').length).toBeGreaterThan(0);
    await type(r, 'visit-amount-reason', 'Discount on the invoice');
    await press(r, 'visit-tab-documents');
    await press(r, 'visit-check-technologies/0/invoiceNo-valid');
    // Closed until the document is opened.
    expect(r.root.findAll(n => n.props.testID === 'visit-check-technologies/0/invoice-valid' && typeof n.props.onPress === 'function')).toHaveLength(0);
    await press(r, 'visit-file-inv0.pdf');
    await press(r, 'visit-check-technologies/0/invoice-valid');
    await press(r, 'visit-file-ca0.jpg');
    await press(r, 'visit-check-technologies/0/ca-valid');
    await press(r, 'visit-tab-pictures');
    for (const p of POINTS) await snap(r, `visit-point-${p}-tap`, photos);
    await type(r, 'visit-label-make', 'Alpha');
    await type(r, 'visit-label-model', 'vx45');
    expect(texts(r)).toContain('Make and model match the claim.');
    await press(r, 'visit-item-save');
    expect(byTestId(r, 'visit-item')).toHaveLength(1);
    await type(r, 'visit-label-serial', 'VX45-0917');
    await press(r, 'visit-item-save');
    expect(byTestId(r, 'visit-items')).toHaveLength(1);

    // The second one is another machine: Rs. 0 with the reason, no pictures.
    await press(r, 'visit-item-technologies/1');
    await press(r, 'visit-check-technologies/1/name-notvalid');
    await type(r, 'visit-remark-technologies/1/name', 'Not at the unit');
    await type(r, 'visit-amount-reason', 'Not found');
    await press(r, 'visit-tab-documents');
    await press(r, 'visit-check-technologies/1/invoiceNo-valid');
    await press(r, 'visit-file-inv1.pdf');
    await press(r, 'visit-check-technologies/1/invoice-valid');
    await press(r, 'visit-file-ca1.jpg');
    await press(r, 'visit-check-technologies/1/ca-valid');
    await press(r, 'visit-item-save');
    await press(r, 'visit-items-done');

    await press(r, 'visit-step-bank');
    await press(r, 'visit-file-cheque.jpg');
    await press(r, 'visit-check-_bank/0/cheque-valid');
    await press(r, 'visit-check-_bank/0/account-valid');
    await press(r, 'visit-bank-save');

    await press(r, 'visit-step-result');
    await press(r, 'visit-decision-recommend');
    await press(r, 'visit-result-save');
    expect(byTestId(r, 'visit-result')).toHaveLength(1); // the remarks are missing
    await type(r, 'visit-result-remarks', 'One technology found');
    expect(texts(r)).toEqual(expect.arrayContaining(['4,00,000', '6,80,000', 'Rs. 2,40,000']));
    await press(r, 'visit-result-save');

    await press(r, 'visit-step-final');
    expect(toast.mock.calls.at(-1)![0]).toBe('Punch out first.');
    await press(r, 'visit-step-out');
    await selfies(r);
    await press(r, 'visit-punch-out');
    await act(async () => void r.root.findAll(n => typeof n.props.onBack === 'function')[0]!.props.onBack());

    await press(r, 'visit-step-final');
    expect(texts(r)).toEqual(expect.arrayContaining(['4,20,000 changed to 4,00,000', '2,60,000 changed to 0', 'vx45, same as claim']));
    await press(r, 'visit-preview-continue');
    await press(r, 'visit-tick-documents');
    await press(r, 'visit-final-submit');
    expect(texts(r)).toContain('Final submit (1 point(s) left)');
    expect(calls(s)).not.toContain('Submit');
    await press(r, 'visit-tick-photos');
    await press(r, 'visit-final-submit');
    expect(alerts.mock.calls.some(c => String(c[1]).includes('4,00,000'))).toBe(true);
    const sent = s.last('SchemeVisits/Submit')!.json!;
    expect(sent).toMatchObject({ applicationId: ID, visitVersion: 2, decision: 'recommend', remarks: 'One technology found', submitChecklist: ['documents', 'photos'] });
    const saves = s.requests.filter(q => name(q) === 'Save').map(q => q.json!);
    const entries = Object.assign({}, ...saves.flatMap(b => (b.entries as Array<{ index: number }> | undefined ?? []).map(e => ({ [e.index]: e }))));
    expect(entries[0]).toMatchObject({ amount: 400000, reason: 'Discount on the invoice', make: 'Alpha', model: 'vx45', serial: 'VX45-0917' });
    // As the portal counts it (Not valid = Rs. 0): no amount of its own is sent.
    expect(entries[1]).toMatchObject({ reason: 'Not found' });
    expect(entries[1].amount ?? null).toBeNull();
    // Every wording exists.
    expect(texts(r).filter(x => /\bschemes\.|{{/.test(x))).toEqual([]);
  });

  it('a selfie the face check does not accept is taken again, nothing is sent', async () => {
    const s = server(q => (name(q) === 'CheckFace' ? { status: '1', faceStatus: 'NotLive', attempt: 1, attemptsAllowed: 3, retake: true } : undefined));
    const { app } = await signedIn(s);
    camera();
    const r = await render(app);
    await press(r, 'visit-step-attendance');
    await selfies(r);
    await press(r, 'visit-punch-in');
    expect(byTestId(r, 'visit-face-retake')).toHaveLength(1);
    expect(byTestId(r, 'visit-selfie-front-image')).toHaveLength(0);
    expect(calls(s)).toEqual(['CheckFace']);
  });

  it('a site picture taken from a screen is not kept, and the message says so', async () => {
    const s = server(q => (name(q) === 'Detail' ? { status: '1', visit: detail(started) } : undefined));
    const { app } = await signedIn(s);
    const views = twoViews('laptop on a desk, dim room', 1);
    camera(views);
    // "Take second picture", then Cancel of the refusal.
    const shown: string[] = [];
    alerts.mockImplementation((title, message, buttons) => {
      shown.push(`${title}|${message}`);
      void (shown.length > 1 ? buttons?.[0] : buttons?.at(-1))?.onPress?.();
    });
    const r = await render(app);
    await press(r, 'visit-step-site');
    await snap(r, 'visit-site-add-tap', () => shown.length, 2);
    expect(shown[1]).toContain('Please capture the real picture.');
    expect(calls(s)).not.toContain('SavePhoto');
    expect(app.schemes.hasUnsent(ID)).toBe(false);
  });

  it('a building too far away to tell is kept at the third try and sent marked for the agency', async () => {
    const s = server(q => (name(q) === 'Detail' ? { status: '1', visit: detail(started) } : undefined));
    const { app } = await signedIn(s);
    const far = twoViews('far building only, 15 to 25 m', 1);
    const r = await render(app);
    const photos = () => s.requests.filter(q => name(q) === 'SavePhoto').length;
    camera(far);
    // The first of the pictures, then the same step again and again.
    jest.spyOn(zedDevice(), 'greyPicture').mockImplementation(async uri => {
      const p = /cam0\D/.exec(uri) ? far.first : far.second;
      const b64 = (b: Uint8Array) => Buffer.from(b).toString('base64');
      return { width: p.width, height: p.height, grey: b64(p.data), detail: b64(p.detail!), detailSize: p.detailSize!, focal35: 0 } as never;
    });
    await press(r, 'visit-step-site');
    await snap(r, 'visit-site-add-tap', photos);
    expect(shots).toBe(4);
    expect((s.requests.filter(q => name(q) === 'SavePhoto').at(-1)!.json as { photo: { notConfirmedReal?: boolean } }).photo.notConfirmedReal).toBe(true);
  });

  it('a closed unit: rejected after the punch in, without a meeting or pictures', async () => {
    const s = server(q => (name(q) === 'Detail' ? { status: '1', visit: detail(started) } : undefined));
    const { app } = await signedIn(s);
    camera();
    const r = await render(app);
    await press(r, 'visit-step-result');
    await press(r, 'visit-decision-reject');
    await type(r, 'visit-reject-reason', 'Unit closed');
    await type(r, 'visit-result-remarks', 'Shutter down');
    await press(r, 'visit-result-save');
    expect(byTestId(r, 'visit-steps')).toHaveLength(1);
    await press(r, 'visit-step-out');
    await selfies(r);
    await press(r, 'visit-punch-out');
    expect(calls(s)).toContain('PunchOut');
  });

  it('an application submitted before the rule keeps the earlier visit', async () => {
    const s = server(q => (name(q) === 'Detail' ? { status: '1', visit: detail({ visitVersion: null }) } : undefined));
    const { app } = await signedIn(s);
    camera();
    const r = await render(app);
    expect(byTestId(r, 'scheme-unit')).toHaveLength(1);
    expect(byTestId(r, 'visit-steps')).toHaveLength(0);
  });
});
