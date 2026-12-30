import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import { CheckpointList } from '../src/components/CheckpointList';
import type { SaApp } from '../src/app/SaApp';
import { newAttendance } from '../src/attendance';
import { COMPLETED, SUBMITTED, type AllottedParameters, type AssessmentDetails, type ConsultantPhoto } from '../src/models';
import { moduleData } from '../src/screens/ModuleScreens';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];
afterEach(() => {
  for (const r of mounted.splice(0)) act(() => r.unmount());
  jest.restoreAllMocks();
});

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

const has = (r: R, id: string) => r.root.findAll(n => n.props.testID === id).length > 0;
const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && n.props.accessibilityState != null);
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().filter(x => typeof x === 'string' || typeof x === 'number').join(''));
const textOf = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && (n.type as unknown) === 'Text').map(n => [n.props.children].flat().filter(x => typeof x === 'string').join(''))[0];
const deepText = (r: R, id: string): string => {
  const flat = (c: unknown): string => (Array.isArray(c) ? c.map(flat).join('') : typeof c === 'string' || typeof c === 'number' ? String(c) : c && typeof c === 'object' && 'props' in c ? flat((c as { props: { children?: unknown } }).props.children) : '');
  return flat(r.root.findAll(n => n.props.testID === id && (n.type as unknown) === 'Text')[0]?.props.children);
};
const press = (r: R, id: string) => act(async () => void (await handler(r, id).props.onPress()));
const type = (r: R, id: string, value: string) => act(() => void handler(r, id, 'onChangeText').props.onChangeText(value));
async function addPoint(r: R, text: string) {
  type(r, 'cp-remark', text);
  await press(r, 'cp-remark-add');
}

const photoServer = () =>
  new FakeServer((req: SentRequest) =>
    req.url.endsWith('SubmitPhotos') ? { status: '1', fileName: `${req.fields!.photoId}.jpg`, filePath: `${ZED_ID}\\Silver\\X\\${req.fields!.photoId}.jpg` } : { status: '1' },
  );

/**
 * Parameter 1: requirement 1.1 (its only checkpoint Yes at the baseline), requirement 1.2 (checkpoint 901 Yes at the baseline,
 * 902 No, 903 Partial then Yes at review 1). Parameter 2: its one requirement Yes at the baseline.
 */
function reviewAnswer(milestone: 1 | 2 | 3 | 4, over: Partial<AssessmentDetails> = {}): AssessmentDetails {
  const answer = loginAnswer({ isOpenMeetingSubmitted: true, milestone, ...over });
  const params = answer.allottedParameters as AllottedParameters[];
  const [r1, r2] = params[0]!.requirements!;
  r1!.options = [{ id: 4, code: '1', label: 'Test records', checkpoint: { id: 904, actions: [], evidences: [], baselineAnswer: 'Yes' } }];
  r2!.questionDescription = 'The unit keeps test records';
  r2!.options = [
    { id: 1, code: '1', label: 'Policy written', checkpoint: { id: 901, actions: [], evidences: [], baselineAnswer: 'Yes' } },
    // 2026-12-15: 902's actionable item (ticked at the baseline) and its linked evidence.
    { id: 2, code: '2', label: 'Records kept', checkpoint: { id: 902, actions: ['Keep a register'], evidences: [{ name: 'Register', mandatory: true }], baselineAnswer: 'No', baselineActions: ['Keep a register'] } },
    { id: 3, code: '3', label: 'Staff trained', checkpoint: { id: 903, actions: [], evidences: [], baselineAnswer: 'Partial', review1Answer: 'Yes' } },
  ];
  params[1]!.requirements![0]!.options = [{ id: 5, code: '1', label: 'Trainer', checkpoint: { id: 905, actions: [], evidences: [], baselineAnswer: 'Yes' } }];
  return answer;
}

let clock = 1_800_000_000_000;
async function openReview(milestone: 1 | 2 | 3 | 4, { selfie = false, server = new FakeServer(), over = {} as Partial<AssessmentDetails> } = {}) {
  const { app } = await makeApp(server);
  await app.saveDetails(reviewAnswer(milestone, over), SA_ID, ZED_ID);
  app.details!.attendanceData!.attendanceList.push(newAttendance(null, null, 'LOGIN'));
  // A selfie taken (and sent) by an earlier build; none is asked any more (2026-12-04).
  if (selfie)
    app.details!.progressReview = {
      status: 'TO_START' as never,
      parameters: JSON.parse(JSON.stringify(app.details!.allottedParameters)),
      selfie: { photoId: 's1', associatedId: '', status: 0, isPdf: false, filePath: 'sent.jpg' } as ConsultantPhoto,
    };
  jest.spyOn(zedDevice(), 'capturePhoto').mockResolvedValue({ uri: 'file:///cache/cam.jpg', tempPath: '/cache/cam.jpg' } as never);
  jest.spyOn(Date, 'now').mockImplementation(() => (clock += 1000));
  return app;
}

async function openModule(app: SaApp, module: 'baselineDiagnostic' | 'progressReview') {
  const r = render(app, 'Module', { module });
  await act(async () => undefined);
  return r;
}

/**
 * 2026-12-14 (the user: "In consultants mobile app. In milestone 2 and 3, there are two types of confirmers. Keep only each
 * proposed activity completed section. The above yes partial no is not required."): the progress reviews answer each
 * requirement's "Is proposed activity completed" on one screen; the checkpoints are shown for reference only.
 */
describe('progress reviews drop what was confirmed before (requirement level)', () => {
  it('review 1: requirements all Yes at the baseline and parameters left empty drop out, numbers kept', async () => {
    const app = await openReview(2);
    const r = await openModule(app, 'progressReview');
    const data = moduleData(app, 'progressReview')!;
    expect(data.parameters).toHaveLength(1);
    expect(data.parameters[0]!.requirements!.map(q => q.code)).toEqual(['R2']);
    expect(has(r, 'checklist-summary')).toBe(true);
    expect(texts(r)).toEqual(expect.arrayContaining(['Progress Review', '0 of 1 requirements', 'Checkpoints: 1 of 2 answered']));
    expect(texts(r)).toContain('Tap a requirement to answer whether its proposed activity is completed.');
    expect(texts(r)).not.toContain('Test Parameter Two');
    // The requirement keeps its number (1.2) although 1.1 dropped out.
    expect(texts(r)).toEqual(expect.arrayContaining(['1.2', 'The unit keeps test records']));
    // 903 has its review 1 answer from the server already.
    expect(textOf(r, 'module-param-0-req-0-checkpoints')).toBe('1 of 2 checkpoints');
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('In progress');
    await press(r, 'module-param-0-req-0');
    // 2026-12-15 (approved design): one screen; each checkpoint not Yes before with its answer, items and linked evidences.
    expect(has(r, 'review-requirement')).toBe(true);
    expect(has(r, 'checkpoint-flow')).toBe(false);
    expect(texts(r)).toEqual(expect.arrayContaining(['Test Parameter One · 1.2', 'Progress Review 1', 'CHECKPOINTS (2)', 'Records kept', 'Staff trained']));
    expect(texts(r)).not.toContain('Policy written');
    expect(textOf(r, 'rv-checkpoint-0-baseline')).toBe('Baseline: No');
    expect(has(r, 'rv-checkpoint-1-review1')).toBe(false);
    expect(has(r, 'rv-checkpoint-0-proposed')).toBe(true);
    expect(has(r, 'cp-proposed')).toBe(false);
    expect(texts(r)).toEqual(expect.arrayContaining(['Keep a register', 'Register', 'No actionable item was planned for this checkpoint.']));
    expect(has(r, 'rv-checkpoint-0-ev-0-capture')).toBe(true);
    expect(has(r, 'rv-checkpoint-1-ev-free-capture')).toBe(true);
    expect(textOf(r, 'rv-summary')).toBe('This requirement: 1 of 2 checkpoints Yes · 1 item(s) pending.');
  });

  it('review 2: a requirement completed (Yes) at review 1 drops out; otherwise it is asked, with the earlier answers', async () => {
    const done = await openReview(3, { over: {} });
    done.details!.allottedParameters![0]!.requirements![1]!.review1ProposedActivity = 'Yes';
    await openModule(done, 'progressReview');
    expect(moduleData(done, 'progressReview')!.parameters).toHaveLength(0);

    const app = await openReview(3);
    app.details!.allottedParameters![0]!.requirements![1]!.review1ProposedActivity = 'Partial';
    app.details!.allottedParameters![0]!.requirements![1]!.options![1]!.checkpoint!.review1Answer = 'Partial';
    const r = await openModule(app, 'progressReview');
    expect(moduleData(app, 'progressReview')!.parameters[0]!.requirements!.map(q => q.code)).toEqual(['R2']);
    await press(r, 'module-param-0-req-0');
    expect(texts(r)).toContain('Progress Review 2');
    // 903 was Yes at review 1: not asked again; 902 shows its review 1 answer.
    expect(texts(r)).toContain('CHECKPOINTS (1)');
    expect(has(r, 'rv-checkpoint-1')).toBe(false);
    expect(textOf(r, 'rv-checkpoint-0-review1')).toBe('Progress Review 1: Partial');
  });
});

describe('progress review: one screen per requirement (2026-12-14), each checkpoint answered (2026-12-15)', () => {
  it('asks no selfie (the user: "selfie not required. punch in and punch out already there")', async () => {
    const app = await openReview(2);
    const r = await openModule(app, 'progressReview');
    expect(has(r, 'pr-selfie')).toBe(false);
    expect(has(r, 'module-param-0-req-0')).toBe(true);
  });

  // 2026-12-30 (rule 63): a handholding begun since the rule.
  it('Yes with optional evidences only needs no photo; to read only, one without a photo is not named', async () => {
    const app = await openReview(2);
    const q = app.details!.allottedParameters![0]!.requirements![1]!;
    q.options![1]!.checkpoint!.evidences = [{ name: 'Register', mandatory: false, optional: true }];
    q.options![2]!.checkpoint!.evidences = [{ name: 'Notice', mandatory: false, optional: true }];
    const r = await openModule(app, 'progressReview');
    await press(r, 'module-param-0-req-0');
    expect(has(r, 'rv-checkpoint-0-ev-0-optional')).toBe(true);
    expect(has(r, 'rv-checkpoint-0-ev-0-capture')).toBe(true);
    await press(r, 'rv-checkpoint-0-item-0-done');
    await press(r, 'rv-checkpoint-1-answer-yes');
    await addPoint(r, 'Records now kept');
    await press(r, 'cp-submit');
    expect(moduleData(app, 'progressReview')!.parameters[0]!.requirements![0]).toMatchObject({ isProposedActivityCompleted: 'Yes', capturedEvidences: [] });
    expect(moduleData(app, 'progressReview')!.parameters[0]!.status).toBe(COMPLETED);

    // The list of the checkpoints as the earlier sections show it.
    const list = (readOnly: boolean, photos: string[]) => {
      let view!: R;
      act(() => {
        view = ReactTestRenderer.create(
          <UiHost>
            <SaAppProvider app={app}>
              <CheckpointList
                requirement={{ ...q, capturedEvidences: photos.map(name => ({ photoId: name, name })) as never }}
                answers={[]}
                stage="baseline"
                error={false}
                readOnly={readOnly}
                onAnswer={() => undefined}
                onAction={() => undefined}
                onRemarks={() => undefined}
              />
            </SaAppProvider>
          </UiHost>,
        );
      });
      mounted.push(view);
      return [has(view, 'cp-902-evidence'), has(view, 'cp-903-evidence')];
    };
    expect(list(false, [])).toEqual([true, true]);
    expect(list(true, [])).toEqual([false, false]);
    expect(list(true, ['Register'])).toEqual([true, false]);
  });

  it('review 1: the earlier sections, evidence, remarks and "Is proposed activity completed"; Submit sends the answer only', async () => {
    const server = photoServer();
    const app = await openReview(2, { server });
    const r = await openModule(app, 'progressReview');
    await press(r, 'module-param-0-req-0');
    // The earlier sections of the requirement, read-only.
    expect(has(r, 'review-baselineDiagnostic')).toBe(true);
    expect(has(r, 'review-handholdingActionPlan')).toBe(true);
    expect(has(r, 'review-technologyIntervention')).toBe(true);
    await press(r, 'review-baselineDiagnostic-view');
    expect(has(r, 'requirement-review')).toBe(true);
    await act(async () => void r.root.findAll(n => n.props.testID === 'requirement-review')[0]!.findAll(n => typeof n.props.onBack === 'function')[0]!.props.onBack());
    expect(has(r, 'review-requirement')).toBe(true);

    // Nothing given: each checkpoint's answer, its items and a point are asked.
    await press(r, 'cp-submit');
    expect(texts(r)).toEqual(expect.arrayContaining(['Please choose Yes, Partial or No.', 'Please mark each actionable item Completed or Pending.', 'Please add at least one point.']));
    // 2026-12-21: Yes is disabled until every actionable item is Completed; a pending item keeps it disabled.
    expect(byTestId(r, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: false, disabled: true });
    expect(textOf(r, 'rv-checkpoint-0-answer-note')).toBe('Mark each actionable item Completed or Pending. When every item is completed, this checkpoint is Yes.');
    await press(r, 'rv-checkpoint-0-answer-yes');
    expect(byTestId(r, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: false, disabled: true });
    await press(r, 'rv-checkpoint-0-item-0-pending');
    expect(byTestId(r, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: false, disabled: true });
    expect(textOf(r, 'rv-checkpoint-0-answer-note')).toBe('An actionable item is pending, so this checkpoint cannot be Yes. Choose Partial or No.');
    // 903 has no actionable item: Yes / Partial / No by hand, no line.
    await press(r, 'rv-checkpoint-1-answer-yes');
    expect(has(r, 'rv-checkpoint-1-answer-note')).toBe(false);
    await addPoint(r, 'Records now kept');
    // Every item Completed: Yes by itself, Partial and No disabled.
    await press(r, 'rv-checkpoint-0-item-0-done');
    expect(byTestId(r, 'rv-checkpoint-0-item-0-done')[0]!.props.accessibilityState).toEqual({ selected: true });
    expect(byTestId(r, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: true });
    expect(byTestId(r, 'rv-checkpoint-0-answer-partial')[0]!.props.accessibilityState).toEqual({ selected: false, disabled: true });
    expect(byTestId(r, 'rv-checkpoint-0-answer-no')[0]!.props.accessibilityState).toEqual({ selected: false, disabled: true });
    expect(textOf(r, 'rv-checkpoint-0-answer-note')).toBe('All actionable items are completed, so this checkpoint is Yes.');
    await press(r, 'rv-checkpoint-0-answer-no');
    expect(byTestId(r, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: true });
    // Yes: each linked evidence captured, else (no evidence linked) a free photo.
    await press(r, 'cp-submit');
    expect(texts(r)).toEqual(expect.arrayContaining(['Please capture the evidence: Register.', 'Please add at least one evidence photo.']));
    expect(has(r, 'review-requirement')).toBe(true);
    await press(r, 'rv-checkpoint-0-ev-0-capture');
    await press(r, 'rv-checkpoint-1-ev-free-capture');
    expect(textOf(r, 'rv-summary')).toBe('This requirement: 2 of 2 checkpoints Yes · 0 item(s) pending.');
    await press(r, 'cp-submit');
    expect(has(r, 'review-requirement')).toBe(false);

    const data = moduleData(app, 'progressReview')!;
    const q = data.parameters[0]!.requirements![0]!;
    expect(q).toMatchObject({ isProposedActivityCompleted: 'Yes', comments: '• Records now kept', reviewNeeded: false });
    expect(q.checkpointAnswers!.map(a => [a.id, a.answer, a.actions])).toEqual([[902, 'Yes', ['Keep a register']], [903, 'Yes', []]]);
    expect(q.capturedEvidences).toHaveLength(2);
    expect(q.capturedEvidences!.map(p => p.name)).toContain('Register');
    expect(data.parameters[0]!.status).toBe(COMPLETED);
    // Back on the checklist.
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('Conforms');
    expect(textOf(r, 'module-param-0-req-0-checkpoints')).toBe('2 of 2 checkpoints');
    expect(texts(r)).toEqual(expect.arrayContaining(['1 of 1 requirements', 'Checkpoints: 2 of 2 answered']));

    // The checklist's Submit: the photos, then SubmitProgressReview with the checkpoint answers and the requirement's answer.
    await press(r, 'module-footer-proceed');
    const urls = server.requests.map(x => x.url.split('/').pop());
    expect(urls.filter(u => u === 'SubmitPhotos')).toHaveLength(2);
    expect(urls[urls.length - 1]).toBe('SubmitProgressReview');
    const sent = server.last('SubmitProgressReview')!.json!.allottedParameterObj as AllottedParameters;
    expect(sent.requirements).toHaveLength(1);
    expect(sent.requirements![0]).toMatchObject({ isProposedActivityCompleted: 'Yes', comments: '• Records now kept' });
    expect(sent.requirements![0]!.checkpointAnswers!.map(a => [a.id, a.answer, a.actions])).toEqual([[902, 'Yes', ['Keep a register']], [903, 'Yes', []]]);
    expect(sent.requirements![0]!.capturedEvidences).toHaveLength(2);
    expect(data.parameters[0]!.status).toBe(SUBMITTED);
  });

  it('Partial and No need no photo; any of them is a gap identified', async () => {
    const app = await openReview(3);
    const r = await openModule(app, 'progressReview');
    await press(r, 'module-param-0-req-0');
    // Review 2: only 902 (903 was Yes at review 1).
    await addPoint(r, 'Still no register');
    await press(r, 'rv-checkpoint-0-answer-partial');
    expect(byTestId(r, 'rv-checkpoint-0-answer-partial')[0]!.props.accessibilityState).toEqual({ selected: true });
    await press(r, 'cp-submit');
    expect(texts(r)).toContain('Please mark each actionable item Completed or Pending.');
    await press(r, 'rv-checkpoint-0-item-0-pending');
    await press(r, 'cp-submit');
    expect(has(r, 'review-requirement')).toBe(false);
    const q = moduleData(app, 'progressReview')!.parameters[0]!.requirements![0]!;
    expect(q).toMatchObject({ isProposedActivityCompleted: 'Partial', comments: '• Still no register' });
    expect(q.checkpointAnswers!.map(a => [a.id, a.answer, a.actions])).toEqual([[902, 'Partial', []]]);
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('Gap identified');
  });

  it('Back keeps the entries on the phone', async () => {
    const app = await openReview(2);
    const r = await openModule(app, 'progressReview');
    await press(r, 'module-param-0-req-0');
    await press(r, 'rv-checkpoint-0-item-0-pending');
    await press(r, 'rv-checkpoint-0-answer-partial');
    await addPoint(r, 'Half done');
    await press(r, 'cp-back');
    expect(has(r, 'review-requirement')).toBe(false);
    await press(r, 'module-param-0-req-0');
    expect(texts(r)).toContain('Half done');
    expect(byTestId(r, 'rv-checkpoint-0-answer-partial')[0]!.props.accessibilityState).toEqual({ selected: true });
    expect(byTestId(r, 'rv-checkpoint-0-item-0-pending')[0]!.props.accessibilityState).toEqual({ selected: true });
  });

  // 2026-12-21 (the user: "In case of any pending, it should not be yes."): the Yes set by the items is cleared when one turns
  // Pending, and the consultant chooses Partial or No; the answer kept on the phone opens as the items stand.
  it('a Yes set by the items is cleared when an item turns Pending; Partial or No is then chosen', async () => {
    const app = await openReview(2);
    const r = await openModule(app, 'progressReview');
    await press(r, 'module-param-0-req-0');
    await press(r, 'rv-checkpoint-0-item-0-done');
    expect(byTestId(r, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: true });
    await press(r, 'rv-checkpoint-0-item-0-pending');
    for (const v of ['yes', 'partial', 'no']) expect(byTestId(r, `rv-checkpoint-0-answer-${v}`)[0]!.props.accessibilityState.selected).toBe(false);
    expect(byTestId(r, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: false, disabled: true });
    await addPoint(r, 'Register not started');
    await press(r, 'cp-submit');
    expect(texts(r)).toContain('Please choose Yes, Partial or No.');
    await press(r, 'rv-checkpoint-0-answer-no');
    expect(byTestId(r, 'rv-checkpoint-0-answer-no')[0]!.props.accessibilityState).toEqual({ selected: true });
    await press(r, 'rv-checkpoint-1-answer-no');
    await press(r, 'cp-submit');
    expect(has(r, 'review-requirement')).toBe(false);
    const q = moduleData(app, 'progressReview')!.parameters[0]!.requirements![0]!;
    expect(q.checkpointAnswers!.map(a => [a.id, a.answer, a.actions])).toEqual([[902, 'No', []], [903, 'No', []]]);

    // A Partial kept on the phone with every item completed (before 2026-12-21) opens as Yes.
    const old = await openReview(2);
    const r2 = await openModule(old, 'progressReview');
    const req = moduleData(old, 'progressReview')!.parameters[0]!.requirements![0]!;
    req.checkpointAnswers = [
      { id: 902, answer: 'Partial', actions: ['Keep a register'], remarks: null, pending: [] },
      { id: 903, answer: 'Partial', actions: [], remarks: null },
    ];
    await press(r2, 'module-param-0-req-0');
    expect(byTestId(r2, 'rv-checkpoint-0-answer-yes')[0]!.props.accessibilityState).toEqual({ selected: true });
    expect(byTestId(r2, 'rv-checkpoint-1-answer-partial')[0]!.props.accessibilityState).toEqual({ selected: true });
  });

  it('the fourth milestone (technology upgradation, view only) keeps its list', async () => {
    const app = await openReview(4);
    const r = await openModule(app, 'progressReview');
    expect(has(r, 'checklist-summary')).toBe(false);
    expect(has(r, 'module-param-0')).toBe(true);
    expect(texts(r)).toContain('2 Question(s)');
  });
});

describe('co-consultant (userType 2) on their own allotted parameters', () => {
  it('milestone 1: the checkpoint flow, as before', async () => {
    const app = await openReview(1, { over: { userType: 2 } });
    expect(app.details!.userType).toBe(2);
    for (const p of app.details!.allottedParameters!)
      for (const q of p.requirements ?? []) for (const o of q.options ?? []) if (o.checkpoint) o.checkpoint.baselineAnswer = null;
    const r = await openModule(app, 'baselineDiagnostic');
    expect(textOf(r, 'checklist-checkpoints')).toBe('Checkpoints: 0 of 5 answered');
    await press(r, 'module-param-0-req-1');
    expect(texts(r)).toContain('Test Parameter One · 1.2');
    for (let i = 0; i < 3; i++) {
      await press(r, 'cp-answer-no');
      await addPoint(r, `Gap ${i + 1}`);
      if (i < 2) await press(r, 'cp-save-next');
    }
    await press(r, 'cp-submit');
    expect(has(r, 'checkpoint-flow')).toBe(false);
    expect(textOf(r, 'module-param-0-req-1-status')).toBe('Gap identified');
    const q = moduleData(app, 'baselineDiagnostic')!.parameters[0]!.requirements![1]!;
    expect(q.checkpointAnswers!.every(a => a.answer === 'No')).toBe(true);
    expect(q.checkpointAnswers).toHaveLength(3);
  });

  it.each([2, 3] as const)('milestone %i: the requirement screen', async milestone => {
    const app = await openReview(milestone, { over: { userType: 2 } });
    const r = await openModule(app, 'progressReview');
    const asked = milestone === 2 ? 2 : 1;
    expect(textOf(r, 'checklist-checkpoints')).toBe(`Checkpoints: ${asked - 1} of ${asked} answered`);
    await press(r, 'module-param-0-req-0');
    await addPoint(r, 'Not started');
    for (let k = 0; k < asked; k++) await press(r, `rv-checkpoint-${k}-answer-no`);
    await press(r, 'rv-checkpoint-0-item-0-pending');
    await press(r, 'cp-submit');
    expect(has(r, 'review-requirement')).toBe(false);
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('Gap identified');
    const q = moduleData(app, 'progressReview')!.parameters[0]!.requirements![0]!;
    expect(q.isProposedActivityCompleted).toBe('No');
    expect(q.checkpointAnswers).toHaveLength(asked);
  });
});
