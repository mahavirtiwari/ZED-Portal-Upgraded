import {
  addActionsToPlan,
  allRemarks,
  baselineCounts,
  baselineState,
  checkpointProblem,
  conformanceOf,
  dropCarried,
  hasCheckpoints,
  initialAnswers,
  isCarriedRequirement,
  plannedFrom,
  setAnswer,
  stageOf,
  stageOptions,
  toggleAction,
} from '../src/checkpoints';
import { numberedParameter, SUBMITTED, type BaselineDiagnosticStudyData, type RequirementDetails } from '../src/models';

/** 2026-11-16 (approved): checkpoints in the consultant app, and their actions in the Handholding Action Plan. */
function requirement(): RequirementDetails {
  return {
    id: '210',
    code: 'R1',
    reviewNeeded: false,
    planRequirementId: 11,
    options: [
      {
        id: 1, code: '1', label: 'Written policy',
        checkpoint: { id: 801, actions: ['Write the policy', 'Display it'], evidences: [{ name: 'Policy', mandatory: true }], baselineAnswer: 'No', baselineActions: ['Display it'] },
      },
      { id: 2, code: '2', label: 'Staff know it', checkpoint: { id: 802, actions: [], evidences: [], review1Answer: 'Partial' } },
      { id: 3, code: '3', label: 'Plain option' },
    ],
  };
}

describe('consultant checkpoints', () => {
  it('starts from the answers the server has for the stage', () => {
    const r = requirement();
    expect(hasCheckpoints(r)).toBe(true);
    expect(stageOf(1)).toBe('baseline');
    expect(stageOf(3)).toBe('review2');
    expect(stageOf(4)).toBeNull();
    expect(initialAnswers(r, 'baseline')).toEqual([
      { id: 801, answer: 'No', actions: ['Display it'], remarks: null },
      { id: 802, answer: null, actions: [], remarks: null },
    ]);
    expect(initialAnswers(r, 'review1').map(a => a.answer)).toEqual([null, 'Partial']);
  });

  it('checks the answers as the server does', () => {
    const r = requirement();
    let answers = initialAnswers(r, 'baseline');
    expect(checkpointProblem(r, answers, 'baseline', false)).toBe('Checkpoint 2: please choose Yes, Partial or No.');
    answers = setAnswer(answers, 802, 'Partial');
    // No actions listed by the Admin: what is needed must be written.
    expect(checkpointProblem(r, answers, 'baseline', false)).toBe('Checkpoint 2: please write what is needed.');
    // A progress review takes the answer only.
    expect(checkpointProblem(r, answers, 'review1', false)).toBeNull();
    answers = setAnswer(answers, 801, 'Yes');
    expect(answers[0]!.actions).toEqual([]);
    expect(checkpointProblem(r, answers, 'review1', false)).toBe('Checkpoint 1: Yes needs the mandatory evidence; please add a photo of it to this parameter first.');
    expect(checkpointProblem(r, answers, 'review1', true)).toBeNull();
    expect(conformanceOf(answers)).toBe('Partial');
    expect(conformanceOf(setAnswer(answers, 802, 'Yes'))).toBe('Yes');
    expect(conformanceOf(setAnswer(setAnswer(answers, 801, 'No'), 802, 'No'))).toBe('No');
  });

  it('adds the ticked actions of a Partial / No to the action plan once, and to its base', () => {
    const r = requirement();
    let answers = toggleAction(initialAnswers(r, 'baseline'), 801, 'Write the policy');
    answers = setAnswer(answers, 802, 'Yes');
    expect(plannedFrom(answers)).toEqual(['Display it', 'Write the policy']);

    const planRequirement: RequirementDetails = { id: '210', reviewNeeded: false, plannedActivities: ['display it', 'Train'], plannedActivitiesBase: ['display it', 'Train'] };
    const plan = { status: 'TO_START', parameters: [{ status: 0, isSelectedToSubmit: false, requirements: [planRequirement] }] } as unknown as BaselineDiagnosticStudyData;
    expect(addActionsToPlan(plan, r, plannedFrom(answers))).toBe(1);
    expect(planRequirement.plannedActivities).toEqual(['display it', 'Train', 'Write the policy']);
    expect(planRequirement.plannedActivitiesBase).toEqual(['display it', 'Train', 'Write the policy']);
    // Again: nothing new.
    expect(addActionsToPlan(plan, r, plannedFrom(answers))).toBe(0);

    // A plan already submitted is left alone.
    plan.parameters![0]!.status = SUBMITTED;
    expect(addActionsToPlan(plan, r, ['Something else'])).toBe(0);
    expect(addActionsToPlan(null, r, ['x'])).toBe(0);
  });
});

describe('numberedParameter (2026-12-03, migration 0126)', () => {
  it('names a parameter by its "Shown as", else its code, else just the name', () => {
    expect(numberedParameter({ parameterName: 'Leadership', parameterCode: '26', shownAs: '1' })).toBe('1. Leadership');
    expect(numberedParameter({ parameterName: 'Quality', parameterCode: '2' })).toBe('2. Quality');
    expect(numberedParameter({ parameterName: 'Safety' })).toBe('Safety');
  });
});

/** 2026-12-04 (the user): what was confirmed Yes at the baseline (or at review 1) does not go to the next milestone. */
describe('checkpoints confirmed Yes are not asked at the later progress reviews', () => {
  function reviewed(): RequirementDetails {
    return {
      id: '310',
      code: 'R1',
      reviewNeeded: false,
      options: [
        { id: 1, code: '1', label: 'Policy', checkpoint: { id: 901, actions: [], evidences: [], baselineAnswer: 'Yes' } },
        { id: 2, code: '2', label: 'Records', checkpoint: { id: 902, actions: [], evidences: [], baselineAnswer: 'No', review1Answer: 'Yes' } },
        { id: 3, code: '3', label: 'Training', checkpoint: { id: 903, actions: [], evidences: [], baselineAnswer: 'Partial', review1Answer: 'No' } },
      ],
    };
  }

  it('review 1 hides the baseline Yes; review 2 hides the baseline Yes and the review 1 Yes', () => {
    const q = reviewed();
    expect(stageOptions(q, 'baseline').map(o => o.checkpoint!.id)).toEqual([901, 902, 903]);
    expect(stageOptions(q, 'review1').map(o => o.checkpoint!.id)).toEqual([902, 903]);
    expect(stageOptions(q, 'review2').map(o => o.checkpoint!.id)).toEqual([903]);
    expect(initialAnswers(q, 'review1').map(a => a.id)).toEqual([902, 903]);
    expect(initialAnswers(q, 'review2')).toEqual([{ id: 903, answer: null, actions: [], remarks: null }]);
    // Only what is asked is checked.
    expect(checkpointProblem(q, [{ id: 903, answer: 'Yes', actions: [], remarks: null }], 'review2', false)).toBeNull();
    expect(checkpointProblem(q, [{ id: 903, answer: 'Yes', actions: [], remarks: null }], 'review1', false)).toBe('Checkpoint 2: please choose Yes, Partial or No.');
  });

  it('the carried checkpoints count as Yes: the rest all Yes conforms', () => {
    const q = reviewed();
    expect(conformanceOf([{ id: 903, answer: 'Yes', actions: [], remarks: null }])).toBe('Yes');
    expect(conformanceOf(setAnswer(initialAnswers(q, 'review1'), 902, 'Yes').map(a => ({ ...a, answer: 'Yes' })))).toBe('Yes');
    expect(conformanceOf([{ id: 903, answer: 'No', actions: [], remarks: null }])).toBe('No');
  });

  it('a requirement with nothing left drops out of the progress review, and a parameter with no requirement left', () => {
    const done: RequirementDetails = { id: '311', reviewNeeded: false, options: [{ id: 4, code: '1', checkpoint: { id: 904, actions: [], evidences: [], baselineAnswer: 'Yes' } }] };
    const plain: RequirementDetails = { id: '312', reviewNeeded: false, options: [{ id: 5, code: '1', label: 'No checkpoints' }] };
    expect(isCarriedRequirement(done, 'review1')).toBe(true);
    expect(isCarriedRequirement(done, 'baseline')).toBe(false);
    expect(isCarriedRequirement(plain, 'review1')).toBe(false);
    const data = {
      status: 'TO_START',
      parameters: [
        { parameterCode: '1', status: 0, isSelectedToSubmit: false, requirements: [reviewed(), done, plain] },
        { parameterCode: '2', status: 0, isSelectedToSubmit: false, requirements: [{ ...done, id: '313' }] },
        { parameterCode: '3', status: SUBMITTED, isSelectedToSubmit: false, requirements: [{ ...done, id: '314' }] },
      ],
    } as unknown as BaselineDiagnosticStudyData;
    expect(dropCarried(data, 'baseline')).toBe(false);
    expect(dropCarried(data, 'review1')).toBe(true);
    expect(data.parameters.map(p => p.parameterCode)).toEqual(['1', '3']);
    expect(data.parameters[0]!.requirements!.map(r => r.id)).toEqual(['310', '312']);
    expect(dropCarried(data, 'review1')).toBe(false);
  });
});

describe('the baseline gap identified (2026-12-04, BDS redesign)', () => {
  it('a remark stands in for ticked actions, as the server takes it', () => {
    const r = requirement();
    let answers = setAnswer(setAnswer(initialAnswers(r, 'baseline'), 802, 'Yes'), 801, 'Partial');
    answers = answers.map(a => (a.id === 801 ? { ...a, actions: [] } : a));
    expect(checkpointProblem(r, answers, 'baseline', true)).toBe('Checkpoint 1: please tick the actions needed.');
    answers = answers.map(a => (a.id === 801 ? { ...a, remarks: '• No written policy' } : a));
    expect(checkpointProblem(r, answers, 'baseline', true)).toBeNull();
  });
});

describe('the progress review checklist (2026-12-04, as the baseline)', () => {
  it('a review requirement is decided once submitted with its answers and its proposed activity (photo rule as before)', () => {
    const r = requirement();
    r.options![0]!.checkpoint!.baselineAnswer = 'Yes';
    // Review 1: only 802 is asked (801 confirmed Yes at the baseline); the web's Partial is shown, not yet submitted.
    expect(baselineCounts(r, undefined, 'review1')).toEqual({ answered: 1, total: 1 });
    expect(baselineState(r, undefined, 'review1')).toBe('inProgress');
    r.checkpointAnswers = [{ id: 802, answer: 'Partial', actions: [], remarks: '• Two not trained' }];
    r.isProposedActivityCompleted = 'Yes';
    // Yes needs a photo (isProgressReviewValid).
    expect(baselineState(r, undefined, 'review1')).toBe('inProgress');
    r.capturedEvidences = [{ photoId: 'p1', associatedId: '', status: 0, isPdf: false }];
    expect(baselineState(r, undefined, 'review1')).toBe('gap');
    r.checkpointAnswers = [{ id: 802, answer: 'Yes', actions: [], remarks: null }];
    expect(baselineState(r, undefined, 'review1')).toBe('conforms');
    // A requirement without checkpoints: its proposed activity (Yes conforms).
    const plain: RequirementDetails = { id: '9', code: 'R9', reviewNeeded: false, options: [] };
    expect(baselineState(plain, undefined, 'review2')).toBe('pending');
    plain.isProposedActivityCompleted = 'No';
    expect(baselineState(plain, undefined, 'review2')).toBe('gap');
    expect(baselineCounts(plain, undefined, 'review2')).toEqual({ answered: 1, total: 1 });
  });

  it("a review's points become the requirement's remarks, once each", () => {
    expect(
      allRemarks([
        { id: 1, answer: 'Yes', actions: [], remarks: '• Seen' },
        { id: 2, answer: 'No', actions: [], remarks: '• Missing\n• seen' },
      ]),
    ).toBe('• Seen\n• Missing');
    expect(allRemarks([{ id: 1, answer: 'Yes', actions: [], remarks: null }])).toBeNull();
  });
});
