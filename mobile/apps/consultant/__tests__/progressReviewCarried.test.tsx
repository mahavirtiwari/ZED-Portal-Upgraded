import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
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
    { id: 2, code: '2', label: 'Records kept', checkpoint: { id: 902, actions: [], evidences: [], baselineAnswer: 'No' } },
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

describe('progress reviews skip what was confirmed Yes before (2026-12-04, the user)', () => {
  it('review 1: the checklist without the baseline Yes checkpoints; requirements and parameters left empty drop out, numbers kept', async () => {
    const app = await openReview(2);
    const r = await openModule(app, 'progressReview');
    const data = moduleData(app, 'progressReview')!;
    expect(data.parameters).toHaveLength(1);
    expect(data.parameters[0]!.requirements!.map(q => q.code)).toEqual(['R2']);
    expect(has(r, 'checklist-summary')).toBe(true);
    // 903 was answered on the web already (review 1: Yes): shown answered, not yet submitted.
    expect(texts(r)).toEqual(expect.arrayContaining(['Progress Review', '0 of 1 requirements', 'Checkpoints: 1 of 2 answered']));
    expect(texts(r)).not.toContain('Test Parameter Two');
    expect(textOf(r, 'module-param-0-name')).toBe('Test Parameter One');
    // The requirement keeps its number (1.2) although 1.1 dropped out.
    expect(texts(r)).toEqual(expect.arrayContaining(['1.2', 'The unit keeps test records']));
    expect(textOf(r, 'module-param-0-req-0-checkpoints')).toBe('1 of 2 checkpoints');
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('In progress');
    await press(r, 'module-param-0-req-0');
    expect(has(r, 'checkpoint-flow')).toBe(true);
    expect(texts(r)).toEqual(expect.arrayContaining(['Test Parameter One · 1.2', 'Checkpoint 1 of 2', 'Records kept']));
    expect(texts(r)).not.toContain('Policy written');
  });

  it('review 2: the baseline Yes and the review 1 Yes are not asked', async () => {
    const app = await openReview(3);
    const r = await openModule(app, 'progressReview');
    expect(texts(r)).toContain('Checkpoints: 0 of 1 answered');
    await press(r, 'module-param-0-req-0');
    expect(texts(r)).toEqual(expect.arrayContaining(['Checkpoint 1 of 1', 'Records kept']));
    expect(texts(r)).not.toContain('Staff trained');
    expect(texts(r)).not.toContain('Policy written');
  });
});

describe('progress review checklist and checkpoint flow (2026-12-04, the user: as the baseline)', () => {
  it('asks no selfie (the user: "selfie not required. punch in and punch out already there")', async () => {
    const app = await openReview(2);
    const r = await openModule(app, 'progressReview');
    expect(has(r, 'pr-selfie')).toBe(false);
    expect(has(r, 'module-param-0-req-0')).toBe(true);
  });

  it('review 1: the same rules, the earlier sections, "Is proposed activity completed"; Submit sends the open answers only', async () => {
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
    expect(has(r, 'checkpoint-flow')).toBe(true);

    // Yes without listed evidence: at least one photo, and a point.
    await press(r, 'cp-answer-yes');
    expect(textOf(r, 'cp-evidence-note')).toBe('Required for Yes');
    expect(deepText(r, 'cp-remarks-heading')).toBe('REMARKS *');
    await press(r, 'cp-save-next');
    expect(texts(r)).toEqual(expect.arrayContaining(['Please add at least one evidence photo.', 'Please add at least one point.']));
    await press(r, 'cp-ev-free-capture');
    await addPoint(r, 'Records now kept');
    expect(has(r, 'cp-proposed')).toBe(false);
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Checkpoint 2 of 2');

    // Partial: evidence optional, the gap identified; no action plan note at a review. No: no evidence.
    await press(r, 'cp-answer-no');
    expect(has(r, 'cp-evidence')).toBe(false);
    await press(r, 'cp-answer-partial');
    expect(textOf(r, 'cp-evidence-note')).toBe('Optional for Partial');
    expect(deepText(r, 'cp-remarks-heading')).toBe('GAP IDENTIFIED *');
    expect(has(r, 'cp-hap-note')).toBe(false);
    await addPoint(r, 'Two staff not trained');
    // The last checkpoint asks the requirement's "Is proposed activity completed".
    expect(has(r, 'cp-proposed')).toBe(true);
    expect(deepText(r, 'cp-result-state')).toBe('Gap identified');
    await press(r, 'cp-submit');
    expect(texts(r)).toContain('Please answer whether the proposed activity is completed.');
    await press(r, 'cp-proposed-yes');
    await press(r, 'cp-submit');
    expect(has(r, 'checkpoint-flow')).toBe(false);

    const data = moduleData(app, 'progressReview')!;
    const q = data.parameters[0]!.requirements![0]!;
    expect(q).toMatchObject({ isProposedActivityCompleted: 'Yes', comments: '• Records now kept\n• Two staff not trained', reviewNeeded: false });
    expect(q.checkpointAnswers!.map(a => [a.id, a.answer])).toEqual([[902, 'Yes'], [903, 'Partial']]);
    expect(q.capturedEvidences).toHaveLength(1);
    expect(data.parameters[0]!.status).toBe(COMPLETED);
    // Back on the checklist.
    expect(textOf(r, 'module-param-0-req-0-status')).toBe('Gap identified');
    expect(textOf(r, 'module-param-0-req-0-checkpoints')).toBe('2 of 2 checkpoints');
    expect(texts(r)).toContain('1 of 1 requirements');

    // The checklist's Submit: the photos, then SubmitProgressReview with the answers of this review (not the carried 901).
    await press(r, 'module-footer-proceed');
    expect(server.requests.map(x => x.url.split('/').pop())).toEqual(['SubmitPhotos', 'SubmitProgressReview']);
    const sent = server.last('SubmitProgressReview')!.json!.allottedParameterObj as AllottedParameters;
    expect(sent.requirements).toHaveLength(1);
    expect(sent.requirements![0]).toMatchObject({ isProposedActivityCompleted: 'Yes', comments: '• Records now kept\n• Two staff not trained' });
    expect(sent.requirements![0]!.checkpointAnswers!.map(a => a.id)).toEqual([902, 903]);
    expect(sent.requirements![0]!.capturedEvidences).toHaveLength(1);
    expect(data.parameters[0]!.status).toBe(SUBMITTED);
  });

  it('a proposed activity completed (Yes / Partial) needs an evidence photo, as before', async () => {
    const app = await openReview(3);
    const r = await openModule(app, 'progressReview');
    await press(r, 'module-param-0-req-0');
    await press(r, 'cp-answer-no');
    await addPoint(r, 'Still no records');
    await press(r, 'cp-proposed-partial');
    await press(r, 'cp-submit');
    expect(texts(r)).toContain('Please add at least one evidence photo to a checkpoint (needed when the activity is completed or partly completed).');
    await press(r, 'cp-proposed-no');
    await press(r, 'cp-submit');
    expect(has(r, 'checkpoint-flow')).toBe(false);
    expect(moduleData(app, 'progressReview')!.parameters[0]!.requirements![0]).toMatchObject({ isProposedActivityCompleted: 'No', comments: '• Still no records' });
  });

  it('the fourth milestone (technology upgradation, view only) keeps its list', async () => {
    const app = await openReview(4);
    const r = await openModule(app, 'progressReview');
    expect(has(r, 'checklist-summary')).toBe(false);
    expect(has(r, 'module-param-0')).toBe(true);
    expect(texts(r)).toContain('2 Question(s)');
  });
});

describe('co-consultant (userType 2): the checklist and the flow on their own allotted parameters', () => {
  it.each([1, 2, 3] as const)('milestone %i', async milestone => {
    const app = await openReview(milestone, { over: { userType: 2 } });
    expect(app.details!.userType).toBe(2);
    // Nothing answered on the web yet at the baseline (M1) or review 1 (M2).
    for (const p of app.details!.allottedParameters!)
      for (const q of p.requirements ?? [])
        for (const o of q.options ?? [])
          if (o.checkpoint) {
            if (milestone === 1) o.checkpoint.baselineAnswer = null;
            if (milestone === 2) o.checkpoint.review1Answer = null;
          }
    for (const p of app.details!.progressReview?.parameters ?? [])
      for (const q of p.requirements ?? []) for (const o of q.options ?? []) if (o.checkpoint && milestone === 2) o.checkpoint.review1Answer = null;
    const module = milestone === 1 ? 'baselineDiagnostic' : 'progressReview';
    const r = await openModule(app, module);
    expect(has(r, 'checklist-summary')).toBe(true);
    // The baseline asks every checkpoint of 1.2; the reviews only those still open.
    expect(textOf(r, 'checklist-checkpoints')).toBe(milestone === 1 ? 'Checkpoints: 0 of 5 answered' : milestone === 2 ? 'Checkpoints: 0 of 2 answered' : 'Checkpoints: 0 of 1 answered');
    const reqIndex = milestone === 1 ? 1 : 0;
    await press(r, `module-param-0-req-${reqIndex}`);
    expect(texts(r)).toContain('Test Parameter One · 1.2');
    const steps = milestone === 1 ? 3 : milestone === 2 ? 2 : 1;
    for (let i = 0; i < steps; i++) {
      await press(r, 'cp-answer-no');
      await addPoint(r, `Gap ${i + 1}`);
      if (i < steps - 1) await press(r, 'cp-save-next');
    }
    if (milestone !== 1) await press(r, 'cp-proposed-no');
    await press(r, 'cp-submit');
    expect(has(r, 'checkpoint-flow')).toBe(false);
    expect(textOf(r, `module-param-0-req-${reqIndex}-status`)).toBe('Gap identified');
    const q = moduleData(app, module)!.parameters[0]!.requirements![reqIndex]!;
    expect(q.checkpointAnswers!.every(a => a.answer === 'No')).toBe(true);
    expect(q.checkpointAnswers).toHaveLength(steps);
  });
});
