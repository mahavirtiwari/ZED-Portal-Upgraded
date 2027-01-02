import React from 'react';
import { Alert, ToastAndroid } from 'react-native';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { resetSpeechAvailabilityForTesting, setZedDeviceForTesting, StackNavigator, UiHost, zedDevice } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { actionsFor, parameterState, requirementResult, requirementState } from '../src/checkpoints';
import { adoptServerAnswers, serverDecided } from '../src/listedEvidence';
import { bulletItems } from '../src/screens/BasicInfoScreens';
import { COMPLETED, type AssessmentDetails, type RequirementDetails } from '../src/models';
import { C } from '../src/ui/zed';
import { FakeServer, makeApp } from './helpers/harness';
import { loginAnswer, SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

const CHECKPOINTS = [
  { id: 9303, code: '1', label: 'The unit trains its test staff', checkpoint: { actions: [], evidences: [] } },
  { id: 9304, code: '2', label: 'Training is recorded', checkpoint: { actions: ['Keep a training register', 'Train new staff'], evidences: [] } },
];

/** Parameter 9102's requirement with two checkpoints; checkpoint 1 has a listed evidence. */
function answer(over: Partial<RequirementDetails> = {}): AssessmentDetails {
  const a = loginAnswer();
  const p = a.allottedParameters!.find(x => x!.parameterId === '9102')!;
  p.requirements![0] = {
    ...p.requirements![0]!,
    questionDescription: 'Staff who test products are trained',
    options: CHECKPOINTS as never,
    listedEvidences: [{ id: 71, name: 'Training register', mandatory: true, checkpoint: '1', uploaded: true, verified: 'Yes' }],
    ...over,
  };
  return a;
}

async function appWith(a: AssessmentDetails) {
  const { app } = await makeApp(new FakeServer());
  await app.saveDetails(a, SA_ID, ZED_ID);
  return app;
}

function render(app: SaApp) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'ParametersPager' }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const textOf = (r: R, id: string) => {
  const n = r.root.findAll(x => x.props.testID === id && (x.type as unknown) === 'Text')[0]!;
  return Array.isArray(n.props.children) ? n.props.children.filter((c: unknown) => typeof c === 'string').join('') : String(n.props.children ?? '');
};
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.filter((c: unknown) => typeof c === 'string').join('') : String(n.props.children ?? '')));
const styleOf = (r: R, id: string) => JSON.stringify(byTestId(r, id).find(n => n.props.style !== undefined)!.props.style);
const press = (r: R, id: string) => act(async () => handler(r, id).props.onPress());
async function remark(r: R, text: string) {
  act(() => handler(r, 'cp-remark', 'onChangeText').props.onChangeText(text));
  await press(r, 'cp-remark-add');
}

describe('Assessment checklist and checkpoint flow (2026-12-02)', () => {
  beforeEach(() => {
    jest.spyOn(ToastAndroid, 'show').mockImplementation(() => undefined);
  });
  afterEach(() => {
    act(() => mounted.splice(0).forEach(r => r.unmount()));
    jest.restoreAllMocks();
  });

  it('derives the statuses from the checkpoints', () => {
    const q = answer().allottedParameters![1]!.requirements![0]!;
    // Decided as the phone decides it (2026-12-04: answered but not decided is still in progress).
    const withAnswers = (list: Array<string | null>, decided = true) => ({
      ...q,
      checkpointAnswers: list.map((v, i) => ({ id: CHECKPOINTS[i]!.id, answer: v, actions: [] })),
      conformance: decided && list.every(Boolean) ? (list.every(v => v === 'Yes') ? 'Yes' : 'No') : null,
    });
    expect(requirementState(withAnswers([null, null]))).toBe('pending');
    expect(requirementState(withAnswers(['Yes', null]))).toBe('inProgress');
    expect(requirementState(withAnswers(['Yes', 'Yes']))).toBe('conforms');
    expect(requirementState(withAnswers(['Yes', 'Partial']))).toBe('nc');
    expect(requirementState(withAnswers(['No', 'Yes']))).toBe('nc');
    expect(requirementState(withAnswers(['Yes', 'Yes'], false))).toBe('inProgress');
    expect(parameterState(['conforms', 'conforms'])).toBe('conforms');
    expect(parameterState(['conforms', 'nc'])).toBe('nc');
    expect(parameterState(['pending', 'inProgress'])).toBe('inProgress');
    expect(parameterState(['pending'])).toBe('pending');
    expect(requirementResult([{ id: 1, answer: 'Yes', actions: [] }, { id: 2, answer: 'No', actions: [] }]).reason).toBe('Checkpoint 2 was answered No');
    expect(actionsFor({ actions: ['a', 'b'] }, 'No')).toEqual(['a', 'b']);
    expect(actionsFor({ actions: ['a', 'b'] }, 'Partial')).toEqual(['a', 'b']);
    expect(actionsFor({ actions: ['a', 'b'] }, 'Yes')).toEqual([]);
  });

  it('summary counts, parameter colours, the first unfinished parameter open, requirement rows', async () => {
    const a = answer({ checkpointAnswers: [{ id: 9303, answer: 'Yes', actions: [], remarks: '• ok' }, { id: 9304, answer: null, actions: [] }] });
    const p1 = a.allottedParameters![0]!;
    p1.requirements![0]!.conformance = 'Yes';
    p1.requirements![1]!.conformance = 'No';
    const app = await appWith(a);
    const r = render(app);
    expect(textOf(r, 'checklist-percent')).toBe('67%');
    expect(textOf(r, 'checklist-of')).toBe('2 of 3 requirements');
    expect(['conforms', 'inProgress', 'nc', 'pending'].map(s => textOf(r, `count-${s}-value`))).toEqual(['1', '1', '1', '0']);
    expect(textOf(r, 'checklist-checkpoints')).toBe('Checkpoints: 3 of 4 answered');
    expect(texts(r)).toContain('Tap a requirement to answer its checkpoints.');
    // Parameter 1: an NC (red badge, "1 NC"); parameter 2: in progress (blue badge), open as the first unfinished one.
    // 2026-12-07 (approved colours; no coloured side or top lines, 2026-12-08): white cards, the state in the badge and the counts.
    expect(styleOf(r, 'param-0')).not.toContain('borderLeftColor');
    expect(styleOf(r, 'param-0-header')).not.toContain(C.dangerBg);
    expect(styleOf(r, 'param-0-number')).toContain(C.dangerText);
    expect(styleOf(r, 'count-nc')).not.toContain('borderTopColor');
    expect(styleOf(r, 'count-nc-value')).toContain(C.danger);
    expect(styleOf(r, 'count-pending-value')).toContain(C.primaryText);
    expect(textOf(r, 'param-0-nc')).toBe('1 NC');
    expect(styleOf(r, 'param-1-number')).toContain(C.infoText);
    expect(byTestId(r, 'param-0-req-0')).toHaveLength(0);
    expect(byTestId(r, 'param-1-req-0')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['2.1', 'Staff who test products are trained', '1 of 2 checkpoints', 'In progress']));
    // Tapping a header folds or opens it.
    await press(r, 'param-0-header');
    expect(textOf(r, 'param-0-req-1-status')).toBe('NC');
    expect(textOf(r, 'param-0-req-0-status')).toBe('Conforms');
  });

  it('one checkpoint per screen: evidence, action points and bullet remarks by answer; Submit requirement returns to the checklist', async () => {
    const app = await appWith(answer());
    const r = render(app);
    // Parameter 1 (nothing answered) is the first unfinished one and starts open; parameter 2 opens on its header.
    expect(byTestId(r, 'param-0-req-0')).toHaveLength(1);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    expect(byTestId(r, 'checkpoint-flow')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['Test Parameter Two · 2.1', 'Checkpoint 1 of 2', 'Requirement 2.1']));
    expect(textOf(r, 'cp-text')).toBe('The unit trains its test staff');
    expect(byTestId(r, 'cp-card')).toHaveLength(1);

    // No answer.
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Please choose Yes, Partial or No.');
    // Yes: the listed evidence is required.
    await press(r, 'cp-answer-yes');
    expect(byTestId(r, 'cp-ev-71')).toHaveLength(1);
    expect(texts(r)).toContain('Required for Yes');
    expect(styleOf(r, 'cp-answer-yes')).toContain(C.success);
    await remark(r, 'Register seen');
    await press(r, 'cp-save-next');
    expect(texts(r)).toContain('Please capture the evidence: Training register.');
    // Partial: optional evidence; the remarks are bullets.
    await press(r, 'cp-answer-partial');
    expect(texts(r)).toContain('Optional for Partial');
    expect(styleOf(r, 'cp-answer-partial')).toContain(C.warning);
    await remark(r, 'Two staff untrained');
    expect(byTestId(r, 'cp-point-1')).toHaveLength(1);
    await press(r, 'cp-save-next');

    // Checkpoint 2: No hides the evidence and fixes every action point.
    expect(textOf(r, 'cp-text')).toBe('Training is recorded');
    await press(r, 'cp-answer-no');
    expect(byTestId(r, 'cp-evidence')).toHaveLength(0);
    expect(byTestId(r, 'cp-action-0')[0]!.props.accessibilityState).toEqual({ checked: true });
    await press(r, 'cp-action-0');
    expect(byTestId(r, 'cp-action-0')[0]!.props.accessibilityState).toEqual({ checked: true });
    expect(texts(r)).toContain('Fixed when the answer is No');
    // Partial: all ticked, the assessor may untick; none left is refused.
    await press(r, 'cp-answer-partial');
    expect(texts(r)).toContain('Untick any not needed');
    await press(r, 'cp-action-1');
    expect(byTestId(r, 'cp-action-1')[0]!.props.accessibilityState).toEqual({ checked: false });
    await press(r, 'cp-action-0');
    await press(r, 'cp-submit');
    expect(texts(r)).toEqual(expect.arrayContaining(['Please keep at least one action point ticked.', 'Please add at least one remark.']));
    await press(r, 'cp-action-0');
    await remark(r, 'Register not kept');
    // 2026-12-14 (the product owner): no requirement result summary at the last checkpoint.
    expect(byTestId(r, 'cp-result')).toHaveLength(0);
    await press(r, 'cp-submit');

    expect(byTestId(r, 'checkpoint-flow')).toHaveLength(0);
    expect(byTestId(r, 'parameters-pager')).toHaveLength(1);
    const q = app.details!.allottedParameters!.find(x => x!.parameterId === '9102')!.requirements![0]!;
    expect(q.conformance).toBe('No');
    expect(q.checkpointAnswers).toEqual([
      { id: 9303, answer: 'Partial', actions: [], remarks: '• Register seen\n• Two staff untrained' },
      { id: 9304, answer: 'Partial', actions: ['Keep a training register'], remarks: '• Register not kept' },
    ]);
    expect(q.comments).toBe('• Register seen\n• Two staff untrained\n• Register not kept');
    expect(q.evidenceChecks).toEqual([{ id: 71, available: 'No', photoIds: [] }]);
  });

  it('all Yes with the evidence captured: the requirement conforms and the parameter completes', async () => {
    const app = await appWith(
      answer({
        addedEvidences: [
          { photoId: 'ph1', evidenceId: 'e1', photo: 'B64', name: 'Training register', type: 1 } as never,
          { photoId: 'ph2', evidenceId: 'e2', photo: 'B64', name: 'Records', type: 1 } as never,
        ],
        evidenceChecks: [{ id: 71, available: 'Yes', photoIds: ['ph1'] }],
        // 2026-12-04: checkpoint 2 has no listed evidence; its own photo (kept on the phone).
        checkpointAnswers: [
          { id: 9303, answer: null, actions: [] },
          { id: 9304, answer: null, actions: [], photoIds: ['ph2'] },
        ],
      }),
    );
    // 2027-01-02 (rule 77): the photos an evidence takes, as the Admin set them for the case.
    app.details!.evidencePhotoLimits = { listed: 1, free: 7 };
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    await press(r, 'cp-answer-yes');
    expect(byTestId(r, 'cp-ev-71-capture')).toHaveLength(0);
    // The photo taken is shown under its evidence (2026-12-04), with its remove button.
    expect(byTestId(r, 'cp-ev-71-photo-0')).toHaveLength(1);
    expect(byTestId(r, 'cp-ev-71-photo-0-remove')).toHaveLength(1);
    await remark(r, 'Register up to date');
    await press(r, 'cp-save-next');
    await press(r, 'cp-answer-yes');
    expect(byTestId(r, 'cp-actions')).toHaveLength(0);
    // Not the evidence of checkpoint 1 here: this checkpoint's own photos (up to 5).
    expect(byTestId(r, 'cp-ev-71')).toHaveLength(0);
    expect(byTestId(r, 'cp-ev-free-photo-0')).toHaveLength(1);
    expect(texts(r)).toContain('Add evidence · 1 of 7');
    await remark(r, 'Records kept');
    expect(byTestId(r, 'cp-result')).toHaveLength(0);
    await press(r, 'cp-submit');
    const p = app.details!.allottedParameters!.find(x => x!.parameterId === '9102')!;
    expect(p.requirements![0]!.conformance).toBe('Yes');
    expect(p.requirements![0]!.evidenceChecks).toEqual([{ id: 71, available: 'Yes', photoIds: ['ph1'] }]);
    expect(p.requirements![0]!.addedEvidences!.map(x => x!.photoId)).toEqual(['ph1', 'ph2']);
    expect(p.status).toBe(COMPLETED);
    // Back on the checklist: the parameter is green with a tick.
    expect(texts(r)).toContain('Conforms');
  });

  it('the parameter band shows the number the parameter is shown as, else its code, not the list position (2026-12-03)', async () => {
    const a = answer();
    // The sector-specific Leadership parameter coded 26 is shown as 1 (Admin: Masters, Parameters, Shown as); the server sorts it first.
    const [one, two] = a.allottedParameters!;
    two!.parameterCode = '26';
    two!.shownAs = '1';
    one!.parameterCode = '5';
    a.allottedParameters = [two!, one!];
    const r = render(await appWith(a));
    expect(textOf(r, 'param-0-number')).toBe('1');
    expect(textOf(r, 'param-1-number')).toBe('5');
    // Its requirements are numbered from the shown number: 1.1, not 26.1.
    // The first unfinished parameter starts open.
    expect(texts(r)).toContain('1.1');
    expect(texts(r)).not.toContain('26.1');
    await press(r, 'param-1-header');
    expect(texts(r)).toEqual(expect.arrayContaining(['5.1', '5.2']));
  });

  it('Yes needs evidence on every checkpoint: one without listed evidence asks for its own photo (2026-12-04)', async () => {
    const app = await appWith(
      answer({
        addedEvidences: [{ photoId: 'ph1', evidenceId: 'e1', photo: 'B64', name: 'Training register', type: 1 } as never],
        evidenceChecks: [{ id: 71, available: 'Yes', photoIds: ['ph1'] }],
      }),
    );
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    await press(r, 'cp-answer-yes');
    await remark(r, 'Register up to date');
    await press(r, 'cp-save-next');
    await press(r, 'cp-answer-yes');
    expect(byTestId(r, 'cp-ev-free-capture')).toHaveLength(1);
    await remark(r, 'Records kept');
    await press(r, 'cp-submit');
    expect(texts(r)).toContain('Please add at least one evidence photo.');
  });

  // 2026-12-30 (rule 63): only a mandatory evidence holds a Yes back; an application paid before the rule has no "optional".
  it.each([[true], [undefined]])('an optional evidence without a photo and Yes (optional: %s)', async optional => {
    const app = await appWith(answer({ listedEvidences: [{ id: 71, name: 'Training register', mandatory: false, optional, checkpoint: '1', uploaded: false }] as never }));
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    await press(r, 'cp-answer-yes');
    await remark(r, 'Staff trained');
    expect(texts(r).includes('Required for Yes')).toBe(!optional);
    expect(byTestId(r, 'cp-ev-71-optional').length > 0).toBe(!!optional);
    await press(r, 'cp-save-next');
    expect(texts(r).includes('Please capture the evidence: Training register.')).toBe(!optional);
    expect(byTestId(r, 'checkpoint-1').length > 0).toBe(!!optional);
  });

  it('an evidence listed without a checkpoint but in the words of a checkpoint is asked on that checkpoint only (2026-12-04)', async () => {
    const app = await appWith(answer({ listedEvidences: [{ id: 72, name: 'Training is recorded.', mandatory: true, checkpoint: null, uploaded: true, verified: 'Yes' }] as never }));
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    await press(r, 'cp-answer-yes');
    expect(byTestId(r, 'cp-ev-72')).toHaveLength(0);
    expect(byTestId(r, 'cp-ev-free')).toHaveLength(1);
  });

  it('each untied evidence goes to its best-matching checkpoint, never all to the last; its status chips show (2026-12-14)', async () => {
    const app = await appWith(
      answer({
        listedEvidences: [
          { id: 74, name: 'Photo', mandatory: false, checkpoint: null, uploaded: true, verified: null },
          { id: 73, name: 'Staff trained certificates', mandatory: true, checkpoint: null, uploaded: false, verified: 'No' },
        ] as never,
      }),
    );
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    await press(r, 'cp-answer-yes');
    // Checkpoint 1 ("The unit trains its test staff"): the training certificates (shared words) and the photo (no words; first place).
    expect(byTestId(r, 'cp-ev-73')).toHaveLength(1);
    expect(byTestId(r, 'cp-ev-74')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['EVIDENCE OF THIS CHECKPOINT', 'Mandatory', 'Not uploaded by unit', 'Desktop: not verified', 'Uploaded by unit']));
    expect(byTestId(r, 'cp-ev-74-not-verified')).toHaveLength(0);
    // No desktop assessor's answer chip (the product owner, 2026-12-14).
    expect(texts(r).some(x => /desktop assessor/i.test(x))).toBe(false);
    await press(r, 'cp-answer-no');
    await remark(r, 'Not trained');
    await press(r, 'cp-save-next');
    await press(r, 'cp-answer-yes');
    expect(byTestId(r, 'cp-ev-73')).toHaveLength(0);
    expect(byTestId(r, 'cp-ev-74')).toHaveLength(0);
  });

  // 2026-12-15 (the user: "I have captured all the evidences in Site Assessor app but not able to sync").
  it('a mandatory evidence the unit did not upload counts for Yes once photographed here', async () => {
    const notUploaded = (photographed: boolean) =>
      answer({
        options: [
          { ...CHECKPOINTS[0], checkpoint: { actions: [], evidences: [{ id: 71, name: 'Training register', mandatory: true, uploaded: false, verified: null }] } },
          CHECKPOINTS[1],
        ] as never,
        listedEvidences: [{ id: 71, name: 'Training register', mandatory: true, checkpoint: '1', uploaded: false, verified: null }],
        addedEvidences: [{ photoId: 'ph1', evidenceId: 'e1', photo: 'B64', name: 'Training register', type: 1 } as never],
        evidenceChecks: photographed ? [{ id: 71, available: 'Yes', photoIds: ['ph1'] }] : [],
      });
    const message = 'Checkpoint 1: Yes needs every mandatory evidence; "Training register" is not uploaded.';
    const r = render(await appWith(notUploaded(true)));
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    expect(texts(r)).not.toContain('Training is recorded');
    await press(r, 'cp-answer-yes');
    await remark(r, 'Register seen');
    await press(r, 'cp-save-next');
    expect(texts(r)).not.toContain(message);
    // On to checkpoint 2.
    expect(texts(r)).toContain('Training is recorded');
  });

  it('the remarks box has the mic (2026-12-14)', async () => {
    const app = await appWith(answer());
    resetSpeechAvailabilityForTesting();
    const device = zedDevice();
    setZedDeviceForTesting({ ...device, isSpeechAvailable: () => true, recognizeSpeech: async () => null } as never);
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    await press(r, 'cp-answer-no');
    expect(r.root.findAll(n => n.props.testID === 'cp-remark-voice' && typeof n.props.onPress === 'function')).not.toHaveLength(0);
    setZedDeviceForTesting(device);
    resetSpeechAvailabilityForTesting();
  });

  it('leaving a requirement with every checkpoint answered decides it; the checklist Submit then opens (2026-12-04)', async () => {
    const app = await appWith(
      answer({
        addedEvidences: [
          { photoId: 'ph1', evidenceId: 'e1', photo: 'B64', name: 'Training register', type: 1 } as never,
          { photoId: 'ph2', evidenceId: 'e2', photo: 'B64', name: 'Records', type: 1 } as never,
        ],
        evidenceChecks: [{ id: 71, available: 'Yes', photoIds: ['ph1'] }],
        checkpointAnswers: [
          { id: 9303, answer: null, actions: [] },
          { id: 9304, answer: null, actions: [], photoIds: ['ph2'] },
        ],
      }),
    );
    // The other parameter is already done.
    for (const p of app.details!.allottedParameters!) if (p && p.parameterId !== '9102') p.status = COMPLETED;
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    await press(r, 'cp-answer-yes');
    await remark(r, 'Register up to date');
    await press(r, 'cp-save-next');
    await press(r, 'cp-answer-yes');
    await remark(r, 'Records kept');
    // Back instead of Submit requirement.
    const backs = r.root.findAll(n => n.props.testID === 'header-back' && typeof n.props.onPress === 'function');
    await act(async () => backs[backs.length - 1]!.props.onPress());
    const p = app.details!.allottedParameters!.find(x => x!.parameterId === '9102')!;
    expect(p.requirements![0]!.conformance).toBe('Yes');
    const others = p.requirements!.slice(1).filter(Boolean);
    if (others.every(q => !!q!.conformance)) expect(p.status).toBe(COMPLETED);
    // A requirement answered but not decided counts as in progress, not done.
    const q = { ...p.requirements![0]!, conformance: null };
    expect(requirementState(q)).toBe('inProgress');
  });
  // 2026-12-04: the ZED SA audit's findings.
  const yesToAll = () => jest.spyOn(Alert, 'alert').mockImplementation((_t, _m, buttons) => buttons?.find(b => b.text === 'Yes')?.onPress?.());
  const back = (r: R) => {
    const backs = r.root.findAll(n => n.props.testID === 'header-back' && typeof n.props.onPress === 'function');
    return act(async () => backs[backs.length - 1]!.props.onPress());
  };
  const req0 = (app: SaApp) => app.details!.allottedParameters!.find(x => x!.parameterId === '9102')!.requirements![0]!;

  it('a checkpoint photo removed stays removed and Back keeps the removal (audit 2026-12-04)', async () => {
    yesToAll();
    const app = await appWith(
      answer({
        listedEvidences: [],
        addedEvidences: [{ photoId: 'ph1', evidenceId: 'e1', photo: 'B64', name: 'Photo', type: 1 } as never],
        checkpointAnswers: [
          { id: 9303, answer: 'Yes', actions: [], remarks: '• ok', photoIds: ['ph1'] },
          { id: 9304, answer: 'Yes', actions: [], remarks: '• ok', photoIds: [] },
        ],
      }),
    );
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    expect(byTestId(r, 'cp-ev-free-photo-0')).toHaveLength(1);
    await press(r, 'cp-ev-free-photo-0-remove');
    expect(byTestId(r, 'cp-ev-free-photo-0')).toHaveLength(0);
    await back(r);
    expect(req0(app).checkpointAnswers![0]!.photoIds).toEqual([]);
    expect(req0(app).addedEvidences).toEqual([]);
    expect(req0(app).conformance).toBeNull();
  });

  it('a photo already synced (no row on the phone) is kept on the requirement (audit 2026-12-04)', async () => {
    const app = await appWith(
      answer({
        listedEvidences: [],
        addedEvidences: [{ photoId: 'ph9', evidenceId: 'gone', photo: null, name: 'Photo', type: 1 } as never],
        checkpointAnswers: [
          { id: 9303, answer: 'Yes', actions: [], remarks: '• ok', photoIds: ['ph9'] },
          { id: 9304, answer: 'Yes', actions: [], remarks: '• ok', photoIds: ['ph9'] },
        ],
      }),
    );
    const r = render(app);
    await press(r, 'param-1-header');
    await press(r, 'param-1-req-0');
    await act(async () => undefined);
    expect(byTestId(r, 'cp-ev-free-photo-0')).toHaveLength(1);
    await back(r);
    expect(req0(app).conformance).toBe('Yes');
    expect(req0(app).addedEvidences!.map(p => p!.photoId)).toEqual(['ph9']);
  });

  it('a requirement answered on the server before counts as decided and is sent with its answers (audit 2026-12-04)', () => {
    const q = answer({
      options: [
        { ...CHECKPOINTS[0], checkpoint: { ...CHECKPOINTS[0]!.checkpoint, siteAnswer: 'Yes' } },
        { ...CHECKPOINTS[1], checkpoint: { ...CHECKPOINTS[1]!.checkpoint, siteAnswer: 'No', siteActions: ['Train new staff'] } },
      ] as never,
      listedEvidences: [{ id: 71, name: 'Training register', mandatory: true, checkpoint: '1', uploaded: true, verified: 'Yes', available: 'Yes', photoIds: ['s1'] }],
    }).allottedParameters!.find(x => x!.parameterId === '9102')!.requirements![0]!;
    expect(serverDecided(q)).toBe(true);
    expect(serverDecided({ ...q, checkpointAnswers: [{ id: 9303, answer: 'Yes', actions: [] }] })).toBe(false);
    const sent = adoptServerAnswers(q);
    expect(sent.conformance).toBe('No');
    expect(sent.checkpointAnswers!.map(a => a.answer)).toEqual(['Yes', 'No']);
    expect(sent.evidenceChecks).toEqual([{ id: 71, available: 'Yes', photoIds: ['s1'] }]);
    expect(sent.addedEvidences!.map(p => p!.photoId)).toEqual(['s1']);
  });

  it('an older one-line Basic Info answer is split into points of at most 100 characters (audit 2026-12-04)', () => {
    const names = Array.from({ length: 12 }, (_, i) => `Customer number ${i + 1} Pvt Ltd`);
    const items = bulletItems(names.join(', '));
    expect(items.length).toBeGreaterThan(1);
    expect(items.every(i => i.length <= 100)).toBe(true);
    expect(items.join(', ')).toBe(names.join(', '));
    expect(bulletItems('• Tata\n• Bajaj')).toEqual(['Tata', 'Bajaj']);
  });
});
