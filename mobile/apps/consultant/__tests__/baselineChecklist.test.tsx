import React from 'react';
import { Alert, ToastAndroid, type AlertButton } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, VoiceInputButton, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { COMPLETED, SUBMITTED, type AllottedParameters, type AssessmentDetails, type RequirementDetails } from '../src/models';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { C } from '../src/ui/zed';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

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
const has = (r: R, id: string) => r.root.findAll(n => n.props.testID === id).length > 0;
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().filter(x => typeof x === 'string' || typeof x === 'number').join(''));
const textOf = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && (n.type as unknown) === 'Text').map(n => [n.props.children].flat().filter(x => typeof x === 'string').join(''))[0];
const shown = (r: R) => JSON.stringify(r.toJSON());
/** A text with its nested texts (the red star). */
const deepText = (r: R, id: string): string => {
  const flat = (c: unknown): string => (Array.isArray(c) ? c.map(flat).join('') : typeof c === 'string' || typeof c === 'number' ? String(c) : c && typeof c === 'object' && 'props' in c ? flat((c as { props: { children?: unknown } }).props.children) : '');
  return flat(r.root.findAll(n => n.props.testID === id && (n.type as unknown) === 'Text')[0]?.props.children);
};
const press = (r: R, id: string) => act(async () => void (await handler(r, id).props.onPress()));
const type = (r: R, id: string, value: string) => act(() => void handler(r, id, 'onChangeText').props.onChangeText(value));

afterEach(() => {
  for (const r of mounted.splice(0)) act(() => r.unmount());
  jest.restoreAllMocks();
});

/** Requirement 1.1 with two checkpoints (the first with two listed evidences and an Admin action), 1.2 without checkpoints, 2.1 with one. */
function answerWithCheckpoints(): AssessmentDetails {
  const answer = loginAnswer({ isOpenMeetingSubmitted: true });
  const params = answer.allottedParameters as AllottedParameters[];
  params[0]!.requirements![0]!.questionDescription = 'The unit has a quality policy';
  params[0]!.requirements![0]!.planRequirementId = 11;
  params[0]!.requirements![0]!.options = [
    { id: 9301, code: '1', label: 'Written policy', checkpoint: { id: 801, actions: ['Write the policy'], evidences: [{ name: 'Policy', mandatory: true }, { name: 'Display board', mandatory: false }] } },
    { id: 9311, code: '2', label: 'Staff know it', checkpoint: { id: 802, actions: [], evidences: [] } },
  ];
  params[1]!.requirements![0]!.options = [{ id: 9303, code: '1', label: 'The unit trains its test staff', checkpoint: { id: 803, actions: [], evidences: [] } }];
  return answer;
}

let clock = 1_800_000_000_000;
async function open(server = new FakeServer()) {
  const { app } = await makeApp(server);
  await app.saveDetails(answerWithCheckpoints(), SA_ID, ZED_ID);
  app.details!.attendanceData!.attendanceList.push(newAttendance(null, null, 'LOGIN'));
  jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
  // Each photo its own id (the consultant ID + the time).
  jest.spyOn(Date, 'now').mockImplementation(() => (clock += 1000));
  return app;
}

const bds = (app: SaApp) => app.details!.baselineDiagnosticStudyData!;
const req11 = (app: SaApp): RequirementDetails => bds(app).parameters[0]!.requirements![0]!;

/** Opens requirement 1.1's checkpoints from the checklist. */
async function openFlow(app: SaApp) {
  const r = render(app, 'Module', { module: 'baselineDiagnostic' });
  await act(async () => undefined);
  await press(r, 'module-param-0-req-0');
  await act(async () => undefined);
  return r;
}

async function addPoint(r: R, text: string) {
  type(r, 'cp-remark', text);
  await press(r, 'cp-remark-add');
}

describe('Baseline Diagnostic Study checklist (2026-12-04, as ZED SA)', () => {
  it('shows the summary with "Gap identified", one card per parameter and its requirements when open', async () => {
    const app = await open();
    const r = render(app, 'Module', { module: 'baselineDiagnostic' });
    await act(async () => undefined);
    expect(texts(r)).toEqual(
      expect.arrayContaining(['Baseline Diagnostic Study', '0%', '0 of 3 requirements', 'Conforms', 'In progress', 'Gap identified', 'Pending', 'Checkpoints: 0 of 4 answered', 'Tap a requirement to answer its checkpoints.']),
    );
    expect(textOf(r, 'count-pending-value')).toBe('3');
    // The band: the parameter's number (its code here) and name, progress and its state.
    expect(textOf(r, 'module-param-0-number')).toBe('1');
    expect(textOf(r, 'module-param-0-name')).toBe('Test Parameter One');
    expect(textOf(r, 'module-param-0-done')).toBe('0/2');
    expect(textOf(r, 'module-param-0-state')).toBe('Pending');
    // The first parameter not finished is open: its requirements with code, title, checkpoints and state.
    expect(texts(r)).toEqual(expect.arrayContaining(['1.1', 'The unit has a quality policy', '1.2', 'The unit keeps test records']));
    expect(textOf(r, 'module-param-0-req-0-checkpoints')).toBe('0 of 2 checkpoints');
    expect(textOf(r, 'module-param-0-req-1-checkpoints')).toBe('0 of 1 checkpoints');
    expect(has(r, 'module-param-1-req-0')).toBe(false);
    await press(r, 'module-param-1-header');
    expect(textOf(r, 'module-param-1-req-0-checkpoints')).toBe('0 of 1 checkpoints');
    // No old list wording; the Submit is at the end of the scroll.
    expect(texts(r)).not.toContain('1 Question(s)');
    expect(has(r, 'module-footer-proceed')).toBe(true);
    expect(has(r, 'module-footer-back')).toBe(false);
  });

  it('the approved colours (2026-12-07; no coloured side or top lines, 2026-12-08): white cards, Pending in the light app colour', async () => {
    const app = await open();
    const r = render(app, 'Module', { module: 'baselineDiagnostic' });
    await act(async () => undefined);
    const style = (id: string) => JSON.stringify(r.root.findAll(n => n.props.testID === id && n.props.style !== undefined)[0]!.props.style);
    expect(style('module-param-0')).not.toContain('borderLeftColor');
    expect(style('module-param-0-header')).not.toContain(C.muted);
    expect(style('module-param-0-number')).toContain(C.primaryDark);
    expect(style('count-conforms')).not.toContain('borderTopColor');
    expect(style('count-conforms-value')).toContain(C.success);
    expect(style('count-inProgress-value')).toContain(C.warning);
    expect(style('count-gap-value')).toContain(C.danger);
    expect(style('count-pending-value')).toContain(C.primaryDark);
    expect(textOf(r, 'checklist-percent')).toBe('0%');
  });

  it('a requirement without checkpoints keeps its page; one with checkpoints opens them one per screen', async () => {
    const app = await open();
    const r = render(app, 'Module', { module: 'baselineDiagnostic' });
    await act(async () => undefined);
    await press(r, 'module-param-0-req-1');
    expect(has(r, 'requirements')).toBe(true);
    await act(async () => void r.root.findAll(n => typeof n.props.onBack === 'function')[0]!.props.onBack());
    await press(r, 'module-param-0-req-0');
    expect(has(r, 'checkpoint-flow')).toBe(true);
    expect(texts(r)).toEqual(expect.arrayContaining(['Test Parameter One · 1.1', 'Checkpoint 1 of 2', 'Requirement 1.1', 'The unit has a quality policy', 'Written policy']));
    expect(shown(r)).toContain('CHECKPOINT 1');
  });
});

describe('Baseline checkpoint flow (2026-12-04, as ZED SA)', () => {
  it('Yes with listed evidence: every listed evidence captured, remarks required; Save and next', async () => {
    const app = await open();
    const r = await openFlow(app);
    expect(has(r, 'cp-evidence')).toBe(false);
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Please choose Yes, Partial or No.');
    await press(r, 'cp-answer-yes');
    expect(textOf(r, 'cp-evidence-note')).toBe('Required for Yes');
    expect(deepText(r, 'cp-remarks-heading')).toBe('REMARKS *');
    expect(texts(r)).toEqual(expect.arrayContaining(['Policy', 'Display board']));
    expect(has(r, 'cp-hap-note')).toBe(false);
    await press(r, 'cp-save-next');
    expect(texts(r)).toEqual(expect.arrayContaining(['Please capture the evidence: Policy.', 'Please add at least one point.']));
    await press(r, 'cp-ev-0-capture');
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Please capture the evidence: Display board.');
    await press(r, 'cp-ev-1-capture');
    expect(has(r, 'cp-ev-0-photo-0')).toBe(true);
    expect(has(r, 'cp-ev-1-photo-0')).toBe(true);
    // The photos are the requirement's, named after their evidence; the checkpoint knows its own.
    expect(req11(app).capturedEvidences!.map(p => p.name)).toEqual(['Policy', 'Display board']);
    await addPoint(r, 'Policy displayed at the gate');
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Checkpoint 2 of 2');
    const kept = Object.values(bds(app).drafts ?? {})[0]!.answers![0]!;
    expect(kept).toMatchObject({ id: 801, answer: 'Yes', remarks: '• Policy displayed at the gate' });
    expect(kept.photoIds).toHaveLength(2);
    // Previous goes back with the answer kept.
    await press(r, 'cp-previous');
    expect(texts(r)).toEqual(expect.arrayContaining(['Checkpoint 1 of 2', 'Policy displayed at the gate']));
  });

  // 2026-12-30 (rule 63): a handholding begun since the rule: the server marks the evidences that are not mandatory.
  it('Yes waits for the mandatory evidence only; with optional ones only it needs no photo', async () => {
    const app = await open();
    const [first, second] = app.details!.allottedParameters![0]!.requirements![0]!.options!;
    first!.checkpoint!.evidences[1]!.optional = true;
    second!.checkpoint!.evidences = [{ name: 'Notice', mandatory: false, optional: true }];
    const r = await openFlow(app);
    await press(r, 'cp-answer-yes');
    expect(has(r, 'cp-ev-0-mandatory')).toBe(true);
    expect(has(r, 'cp-ev-1-optional')).toBe(true);
    await addPoint(r, 'Policy seen');
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Please capture the evidence: Policy.');
    await press(r, 'cp-ev-0-capture');
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Checkpoint 2 of 2');
    await press(r, 'cp-answer-yes');
    expect(textOf(r, 'cp-evidence-note')).toBe('Optional');
    expect(has(r, 'cp-ev-0-capture')).toBe(true);
    await addPoint(r, 'Staff could explain it');
    await press(r, 'cp-submit');
    expect(req11(app)).toMatchObject({ conformance: 'Yes' });
    expect(req11(app).capturedEvidences!.map(p => p.name)).toEqual(['Policy']);
  });

  it('takes as many photos as the Admin set for the handholding (2027-01-02, rule 77)', async () => {
    const app = await open();
    app.details!.evidencePhotoLimits = { listed: 1, free: 2 };
    const r = await openFlow(app);
    await press(r, 'cp-answer-yes');
    await press(r, 'cp-ev-0-capture');
    expect(has(r, 'cp-ev-0-capture')).toBe(false);
    await press(r, 'cp-ev-1-capture');
    await addPoint(r, 'Policy on the wall');
    await press(r, 'cp-save-next');
    await press(r, 'cp-answer-yes');
    expect(texts(r)).toContain('Evidence photos (0 of 2)');
    for (let i = 0; i < 2; i++) await press(r, 'cp-ev-free-capture');
    expect(has(r, 'cp-ev-free-capture')).toBe(false);
  });

  it('Yes with no evidence listed: free capture, up to five photos and at least one; a photo comes off after asking', async () => {
    const app = await open();
    const r = await openFlow(app);
    await press(r, 'cp-answer-no');
    await addPoint(r, 'No written policy');
    await press(r, 'cp-save-next');
    await press(r, 'cp-answer-yes');
    expect(texts(r)).toContain('Evidence photos (0 of 5)');
    await addPoint(r, 'Staff could explain it');
    await press(r, 'cp-submit');
    expect(texts(r)).toContain('Please add at least one evidence photo.');
    for (let i = 0; i < 5; i++) await press(r, 'cp-ev-free-capture');
    expect(texts(r)).toContain('Evidence photos (5 of 5)');
    expect(has(r, 'cp-ev-free-capture')).toBe(false);
    expect(texts(r)).toContain('5/5');
    jest.spyOn(Alert, 'alert').mockImplementation((_t, _m, buttons?: AlertButton[]) => buttons?.find(b => b.text === 'Yes')?.onPress?.());
    await press(r, 'cp-ev-free-photo-0-remove');
    expect(texts(r)).toContain('Evidence photos (4 of 5)');
    expect(has(r, 'cp-ev-free-capture')).toBe(true);
    expect(req11(app).capturedEvidences).toHaveLength(4);
  });

  it('Partial: evidence optional, "GAP IDENTIFIED" with voice typing, the action plan note and no action ticks; No: no evidence', async () => {
    const app = await open();
    const r = await openFlow(app);
    await press(r, 'cp-answer-partial');
    expect(textOf(r, 'cp-evidence-note')).toBe('Optional for Partial');
    expect(deepText(r, 'cp-remarks-heading')).toBe('GAP IDENTIFIED *');
    expect(texts(r)).toContain('Actions for this gap are planned in the Handholding Action Plan.');
    expect(has(r, 'cp-action-0')).toBe(false);
    expect(texts(r)).not.toContain('Write the policy');
    // The microphone (voice typing) beside the point box.
    expect(r.root.findAll(n => n.type === VoiceInputButton && n.props.testID === 'cp-remark')).toHaveLength(1);
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Please add at least one point.');
    expect(texts(r)).not.toContain('Please add at least one evidence photo.');
    await addPoint(r, 'Policy not displayed');
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Checkpoint 2 of 2');
    await press(r, 'cp-answer-no');
    expect(has(r, 'cp-evidence')).toBe(false);
    expect(deepText(r, 'cp-remarks-heading')).toBe('GAP IDENTIFIED *');
    expect(has(r, 'cp-hap-note')).toBe(true);
  });

  it('the last checkpoint shows no result summary (2026-12-14); no Review button; Submit requirement saves the same fields as before', async () => {
    const app = await open();
    const toast = jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
    const r = await openFlow(app);
    expect(has(r, 'cp-result')).toBe(false);
    await press(r, 'cp-answer-partial');
    await addPoint(r, 'Policy not displayed');
    await press(r, 'cp-save-next');
    expect(has(r, 'cp-submit')).toBe(true);
    expect(has(r, 'cp-save-next')).toBe(false);
    expect(has(r, 'req-review')).toBe(false);
    expect(texts(r)).not.toContain('Review');
    expect(texts(r)).not.toContain('Requirement result (automatic)');
    expect(has(r, 'cp-result')).toBe(false);
    await press(r, 'cp-answer-yes');
    await press(r, 'cp-answer-no');
    expect(has(r, 'cp-result')).toBe(false);
    // Typed but not added: Submit takes the point too.
    type(r, 'cp-remark', 'Staff not trained');
    await press(r, 'cp-submit');
    expect(has(r, 'checkpoint-flow')).toBe(false);
    const q = req11(app);
    expect(q).toMatchObject({
      // As before: a mix of answers is Partial (all No would be No).
      conformance: 'Partial',
      gapsIdentified: ['Policy not displayed', 'Staff not trained'],
      comments: null,
      reviewNeeded: false,
      checkpointAnswers: [
        { id: 801, answer: 'Partial', actions: [], remarks: '• Policy not displayed' },
        { id: 802, answer: 'No', actions: [], remarks: '• Staff not trained', photoIds: null },
      ],
    });
    expect(bds(app).drafts?.[Object.keys(bds(app).drafts ?? {})[0] ?? ''] ?? null).toBeNull();
    // Back on the checklist: a gap identified.
    expect(textOf(r, 'count-gap-value')).toBe('1');
    expect(textOf(r, 'module-param-0-gaps')).toBe('1 gap(s)');
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('Gap identified');
    expect(textOf(r, 'module-param-0-req-0-checkpoints')).toBe('2 of 2 checkpoints');
    expect(texts(r)).toContain('1 of 3 requirements');
    toast.mockRestore();
  });

  it('all Yes conforms; Back keeps what was entered; the parameter is sent with the same request as before', async () => {
    const server = new FakeServer((req: SentRequest) =>
      req.url.endsWith('SubmitPhotos') ? { status: '1', fileName: `${req.fields!.photoId}.jpg`, filePath: `${ZED_ID}\\Silver\\X\\${req.fields!.photoId}.jpg` } : { status: '1' },
    );
    const app = await open(server);
    let r = await openFlow(app);
    await press(r, 'cp-answer-yes');
    await press(r, 'cp-ev-0-capture');
    await press(r, 'cp-ev-1-capture');
    await addPoint(r, 'Seen');
    // Back: the entries stay on the phone.
    await act(async () => void r.root.findAll(n => n.props.testID === 'checkpoint-flow')[0]!.findAll(n => typeof n.props.onBack === 'function')[0]!.props.onBack());
    expect(Object.values(bds(app).drafts ?? {})[0]!.answers![0]).toMatchObject({ answer: 'Yes', remarks: '• Seen' });
    expect(textOf(r, 'module-param-0-req-0-checkpoints')).toBe('1 of 2 checkpoints');
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('In progress');
    act(() => r.unmount());
    r = await openFlow(app);
    expect(texts(r)).toEqual(expect.arrayContaining(['Checkpoint 2 of 2']));
    await press(r, 'cp-previous');
    expect(texts(r)).toContain('Seen');
    expect(has(r, 'cp-ev-0-photo-0')).toBe(true);
    await press(r, 'cp-save-next');
    await press(r, 'cp-answer-yes');
    await press(r, 'cp-ev-free-capture');
    await addPoint(r, 'Staff explained it');
    expect(has(r, 'cp-result')).toBe(false);
    await press(r, 'cp-submit');
    const q = req11(app);
    expect(q).toMatchObject({ conformance: 'Yes', gapsIdentified: null, comments: '• Seen\n• Staff explained it' });
    expect(q.capturedEvidences).toHaveLength(3);
    expect(textOf(r, 'count-conforms-value')).toBe('1');

    // Requirement 1.2 (no checkpoints) on its page, then the checklist's Submit sends the completed parameter as before.
    const param = bds(app).parameters[0]!;
    param.requirements![1]!.conformance = 'No';
    param.requirements![1]!.gapsIdentified = ['No records'];
    param.status = COMPLETED;
    await press(r, 'module-footer-proceed');
    expect(server.requests.map(x => x.url.split('/').pop())).toEqual(['SubmitPhotos', 'SubmitPhotos', 'SubmitPhotos', 'SubmitBaselineDiagnostic']);
    const sent = server.last('SubmitBaselineDiagnostic')!.json!.allottedParameterObj as AllottedParameters;
    expect(sent.requirements![0]).toMatchObject({ conformance: 'Yes', checkpointAnswers: [{ id: 801, answer: 'Yes' }, { id: 802, answer: 'Yes' }] });
    expect(sent.requirements![0]!.capturedEvidences).toHaveLength(3);
    expect(param.status).toBe(SUBMITTED);
  });
});
