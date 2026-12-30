import {
  addActionsToPlan,
  allRemarks,
  autoReviewAnswer,
  baselineCounts,
  baselineState,
  checkpointProblem,
  conformanceOf,
  dropCarried,
  hasCheckpoints,
  initialAnswers,
  isCarriedRequirement,
  itemsState,
  markReviewItem,
  plannedFrom,
  proposedOf,
  proposedResult,
  reviewChoices,
  reviewOptions,
  setAnswer,
  stageOf,
  stageOptions,
  toggleAction,
} from '../src/checkpoints';
import { isBaselineDiagnosticInfoValid, isProgressReviewValid, numberedParameter, SUBMITTED, type BaselineDiagnosticStudyData, type CheckpointAnswer, type CheckpointInfo, type RequirementDetails } from '../src/models';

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

// 2026-12-30 (rule 63)
describe('a Yes with optional evidences only', () => {
  const requirement = (optional: boolean, over: Partial<RequirementDetails> = {}): RequirementDetails => ({
    id: '1', reviewNeeded: false, conformance: 'Yes', isProposedActivityCompleted: 'Yes', capturedEvidences: [],
    options: [{ id: 1, code: '1', checkpoint: { id: 801, actions: [], evidences: [{ name: 'Notice', mandatory: false, ...(optional ? { optional: true } : {}) }] } }],
    checkpointAnswers: [{ id: 801, answer: 'Yes', actions: [], remarks: 'Seen' }], ...over,
  });
  it('needs no photo; before the rule, or with no evidence listed, it does', () => {
    for (const valid of [isBaselineDiagnosticInfoValid, isProgressReviewValid]) {
      expect(valid(requirement(true))).toBe(true);
      expect(valid(requirement(false))).toBe(false);
      expect(valid(requirement(true, { options: [], checkpointAnswers: null }))).toBe(false);
      expect(valid(requirement(true, { options: [], checkpointAnswers: null, evidenceOptional: true }))).toBe(true);
    }
  });
});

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
    // 2026-12-15 (approved design): a progress review answers each checkpoint not Yes before, with its completed items.
    expect(initialAnswers(r, 'review1')).toEqual([
      { id: 801, answer: null, actions: [], remarks: null, pending: [] },
      { id: 802, answer: 'Partial', actions: [], remarks: null, pending: [] },
    ]);
    r.options![0]!.checkpoint!.review1Answer = 'Partial';
    r.options![0]!.checkpoint!.review1Done = ['display it'];
    expect(initialAnswers(r, 'review1')[0]).toEqual({ id: 801, answer: 'Partial', actions: ['Display it'], remarks: null, pending: [] });
  });

  it('checks the answers as the server does', () => {
    const r = requirement();
    let answers = initialAnswers(r, 'baseline');
    expect(checkpointProblem(r, answers, 'baseline', false)).toBe('Checkpoint 2: please choose Yes, Partial or No.');
    answers = setAnswer(answers, 802, 'Partial');
    // No actions listed by the Admin: what is needed must be written.
    expect(checkpointProblem(r, answers, 'baseline', false)).toBe('Checkpoint 2: please write what is needed.');
    // A progress review asks no checkpoint (2026-12-14).
    expect(checkpointProblem(r, answers, 'review1', false)).toBeNull();
    answers = setAnswer(answers, 801, 'Yes');
    expect(answers[0]!.actions).toEqual([]);
    expect(checkpointProblem(r, answers, 'baseline', false)).toBe('Checkpoint 1: Yes needs the mandatory evidence; please add a photo of it to this parameter first.');
    expect(checkpointProblem(r, answers, 'baseline', true)).toBe('Checkpoint 2: please write what is needed.');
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

/**
 * 2026-12-14 (the user: "In milestone 2 and 3 ... Keep only each proposed activity completed section. The above yes partial no
 * is not required."): the progress reviews answer no checkpoints; a requirement confirmed before drops out (2026-12-04 carry-over,
 * now per requirement).
 */
describe('progress reviews: no checkpoint answers, requirements confirmed before drop out', () => {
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

  it('the baseline asks every checkpoint; a review those not confirmed Yes before (2026-12-15)', () => {
    const q = reviewed();
    expect(stageOptions(q, 'baseline').map(o => o.checkpoint!.id)).toEqual([901, 902, 903]);
    expect(stageOptions(q, 'review1')).toEqual([]);
    expect(reviewOptions(q, 'baseline')).toEqual([]);
    expect(reviewOptions(q, 'review1').map(o => o.checkpoint!.id)).toEqual([902, 903]);
    expect(reviewOptions(q, 'review2').map(o => o.checkpoint!.id)).toEqual([903]);
    expect(initialAnswers(q, 'review2').map(a => a.id)).toEqual([903]);
    expect(checkpointProblem(q, [], 'review1', false)).toBeNull();
  });

  it('review 1 drops a requirement all Yes at the baseline; review 2 also one completed (Yes) at review 1', () => {
    const q = reviewed();
    expect(isCarriedRequirement(q, 'review1')).toBe(false);
    // Per checkpoint (answered so before 2026-12-14): 903 was No at review 1, so it is asked at review 2.
    expect(isCarriedRequirement(q, 'review2')).toBe(false);
    q.options![2]!.checkpoint!.review1Answer = 'Yes';
    expect(isCarriedRequirement(q, 'review2')).toBe(true);
    const plain: RequirementDetails = { id: '320', reviewNeeded: false, options: [{ id: 6, code: '1', label: 'No checkpoints' }], review1ProposedActivity: 'Yes' };
    expect(isCarriedRequirement(plain, 'review1')).toBe(false);
    expect(isCarriedRequirement(plain, 'review2')).toBe(true);
    expect(isCarriedRequirement({ ...reviewed(), review1ProposedActivity: 'Partial' }, 'review2')).toBe(false);
    expect(isCarriedRequirement({ ...reviewed(), review1ProposedActivity: 'Yes' }, 'review2')).toBe(true);
    expect(isCarriedRequirement({ ...reviewed(), review1ProposedActivity: 'Yes' }, 'baseline')).toBe(false);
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

  it('the carried checkpoints count as Yes at the baseline conformance', () => {
    expect(conformanceOf([{ id: 903, answer: 'Yes', actions: [], remarks: null }])).toBe('Yes');
    expect(conformanceOf([{ id: 903, answer: 'No', actions: [], remarks: null }])).toBe('No');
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
  it('a review requirement is decided by its checkpoints (all Yes conforms; Yes needs a photo)', () => {
    const r = requirement();
    // 2026-12-15 (approved design): each checkpoint not Yes before is answered (802 has its review 1 answer from the server).
    expect(baselineCounts(r, undefined, 'review1')).toEqual({ answered: 1, total: 2 });
    expect(baselineState(r, undefined, 'review1')).toBe('inProgress');
    r.checkpointAnswers = [
      { id: 801, answer: 'Yes', actions: ['Display it'], remarks: null },
      { id: 802, answer: 'Yes', actions: [], remarks: null },
    ];
    r.isProposedActivityCompleted = proposedOf(r.checkpointAnswers);
    expect(r.isProposedActivityCompleted).toBe('Yes');
    expect(baselineCounts(r, undefined, 'review1')).toEqual({ answered: 2, total: 2 });
    expect(baselineState(r, undefined, 'review1')).toBe('inProgress');
    r.capturedEvidences = [{ photoId: 'p1', associatedId: '', status: 0, isPdf: false }];
    expect(baselineState(r, undefined, 'review1')).toBe('conforms');
    r.checkpointAnswers = [r.checkpointAnswers[0]!, { id: 802, answer: 'No', actions: [], remarks: null }];
    r.isProposedActivityCompleted = proposedOf(r.checkpointAnswers);
    expect(r.isProposedActivityCompleted).toBe('Partial');
    r.capturedEvidences = [];
    expect(baselineState(r, undefined, 'review1')).toBe('gap');
    expect(proposedOf([{ id: 1, answer: 'No', actions: [], remarks: null }])).toBe('No');
    r.reviewNeeded = true;
    expect(baselineState(r, undefined, 'review1')).toBe('inProgress');
    // A requirement without checkpoints: its one answer; Partial / No need no photo.
    const plain: RequirementDetails = { id: '330', reviewNeeded: false, options: [{ id: 7, code: '1', label: 'No checkpoints' }], isProposedActivityCompleted: 'Partial' };
    expect(baselineState(plain, undefined, 'review1')).toBe('gap');
    plain.isProposedActivityCompleted = 'Yes';
    expect(baselineState(plain, undefined, 'review1')).toBe('inProgress');
  });

  it('the result follows the proposed activity', () => {
    expect(proposedResult(null)).toEqual({ state: 'pending', reason: 'Answer whether the proposed activity is completed' });
    expect(proposedResult('Yes')).toEqual({ state: 'conforms', reason: 'The proposed activity is completed' });
    expect(proposedResult('Partial')).toEqual({ state: 'gap', reason: 'The proposed activity is partly completed' });
    expect(proposedResult('No')).toEqual({ state: 'gap', reason: 'The proposed activity is not completed' });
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

/**
 * 2026-12-21 (the user: "When actionable item is click as completed, in a particular checkpoint means all the actionable item is
 * completed. The conformance automatically will be yes. In case of any pending, it should not be yes."; server: CheckReview).
 */
describe('progress review: the answer follows the actionable items', () => {
  const c: CheckpointInfo = { id: 902, actions: [], evidences: [], baselineAnswer: 'No', baselineActions: ['Keep a register', 'Train staff'] };
  const none: CheckpointInfo = { id: 903, actions: [], evidences: [], baselineAnswer: 'Partial' };
  const blank: CheckpointAnswer = { id: 902, answer: null, actions: [], remarks: null, pending: [] };

  it('every item Completed: Yes automatically, Partial and No disabled', () => {
    const one = markReviewItem(c, blank, 'Keep a register', true);
    expect(one.answer).toBeNull();
    expect(itemsState(c, one)).toBe('unmarked');
    expect(reviewChoices(c, one)).toEqual(['Partial', 'No']);
    const all = markReviewItem(c, one, 'Train staff', true);
    expect(all).toMatchObject({ answer: 'Yes', actions: ['Keep a register', 'Train staff'], pending: [] });
    expect(itemsState(c, all)).toBe('allCompleted');
    expect(reviewChoices(c, all)).toEqual(['Yes']);
    // A Partial chosen before the last item was completed becomes Yes too.
    expect(markReviewItem(c, { ...one, answer: 'Partial' }, 'Train staff', true).answer).toBe('Yes');
  });

  it('any item Pending: Yes disabled; a Yes set before is cleared to choose Partial or No', () => {
    const all = markReviewItem(c, markReviewItem(c, blank, 'Keep a register', true), 'Train staff', true);
    const left = markReviewItem(c, all, 'Train staff', false);
    expect(left).toMatchObject({ answer: null, actions: ['Keep a register'], pending: ['Train staff'] });
    expect(itemsState(c, left)).toBe('anyPending');
    expect(reviewChoices(c, left)).toEqual(['Partial', 'No']);
    // A Partial / No is kept when an item turns Pending.
    expect(markReviewItem(c, { ...all, answer: 'No' }, 'Train staff', false).answer).toBe('No');
    const partial = markReviewItem(c, { ...left, answer: 'Partial' }, 'Keep a register', false);
    expect(partial).toMatchObject({ answer: 'Partial', actions: [], pending: ['Train staff', 'Keep a register'] });
  });

  it('items not all marked: Yes stays disabled; a stored Yes is cleared', () => {
    expect(reviewChoices(c, blank)).toEqual(['Partial', 'No']);
    expect(autoReviewAnswer(c, { ...blank, answer: 'Yes' }).answer).toBeNull();
    expect(autoReviewAnswer(c, { ...blank, answer: 'No' }).answer).toBe('No');
    // A stored Partial with every item completed (before 2026-12-21) opens as Yes.
    expect(autoReviewAnswer(c, { ...blank, answer: 'Partial', actions: ['Train staff', 'Keep a register'] }).answer).toBe('Yes');
  });

  it('no actionable items: Yes, Partial or No by hand, as before', () => {
    const a: CheckpointAnswer = { id: 903, answer: 'Partial', actions: [], remarks: null };
    expect(itemsState(none, a)).toBe('none');
    expect(reviewChoices(none, a)).toEqual(['Yes', 'Partial', 'No']);
    expect(autoReviewAnswer(none, a)).toBe(a);
    expect(autoReviewAnswer(none, { ...a, answer: 'Yes' }).answer).toBe('Yes');
  });
});
