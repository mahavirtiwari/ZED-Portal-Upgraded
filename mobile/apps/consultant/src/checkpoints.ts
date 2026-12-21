/**
 * 2026-11-16 (approved): Yes / Partial / No for each checkpoint of a requirement, as on the milestone page (server: Zed.Core
 * HandholdingCheckpoints / CheckpointAnswers, which checks the same rules again). The baseline (milestone 1) takes the actions
 * needed for Partial / No (or what is needed, when the Admin listed none), and those actions join the requirement's
 * Handholding Action Plan, where the consultant can add more or delete them. The progress reviews (milestones 2 and 3) answer
 * each checkpoint not confirmed before again (2026-12-15, reviewOptions): "Is proposed activity completed", with its actionable
 * items (the baseline's actions) Completed or Pending. A Yes on a checkpoint with mandatory evidence needs a photo on the requirement (handholding keeps its
 * photos per requirement).
 */
import { isProgressReviewValid, NO, PARTIAL, SUBMITTED, YES, type BaselineDiagnosticStudyData, type CheckpointAnswer, type CheckpointInfo, type Option, type RequirementDetails } from './models';
import { fillPlaceholders, htmlToPlain } from '@zed/shared';
import { BUILT_IN_TEXTS } from './content/builtInTexts';
import type { T } from './content/texts';

export const ANSWERS = [YES, PARTIAL, NO] as const;

/** Yes / Partial / No as shown (Admin → Texts); the stored value stays the same. Anything else is shown as it is. */
export const answerLabel = (t: T, v: string | null | undefined): string =>
  v === YES ? t('checkpoint.answer.yes') : v === PARTIAL ? t('checkpoint.answer.partial') : v === NO ? t('checkpoint.answer.no') : (v ?? '');

/** The standard wording, for a caller without the Admin texts. */
const standardT: T = (key, fields) => htmlToPlain(fillPlaceholders(BUILT_IN_TEXTS['app.consultant.' + key] ?? '', fields)).trim();

/** Which answer the consultant gives: the baseline in milestone 1, progress review 1 / 2 in milestones 2 / 3. */
export type CheckpointStage = 'baseline' | 'review1' | 'review2';

export const stageOf = (milestone: number | null | undefined): CheckpointStage | null =>
  milestone === 1 ? 'baseline' : milestone === 2 ? 'review1' : milestone === 3 ? 'review2' : null;

/** The options of the requirement that are checkpoints. */
export function checkpointOptions(q: RequirementDetails): Option[] {
  return (q.options ?? []).filter((o): o is Option => !!o?.checkpoint);
}

export const hasCheckpoints = (q: RequirementDetails) => checkpointOptions(q).length > 0;

/**
 * 2026-12-04 (the user: "whatever is confirmed, means yes marked by the consultant during the baseline diagnostic study, it will
 * not go to the next milestone"): a checkpoint answered Yes at the baseline is not asked at progress review 1, and one answered
 * Yes at the baseline or at review 1 is not asked at review 2 (server: CheckpointAnswers.Carried). It stays done (counts as Yes).
 */
export function isCarried(c: CheckpointInfo, stage: CheckpointStage): boolean {
  if (stage === 'review1') return c.baselineAnswer === YES;
  if (stage === 'review2') return c.baselineAnswer === YES || c.review1Answer === YES;
  return false;
}

/**
 * The checkpoints answered at this stage: all at the baseline, none at a progress review (2026-12-14, the user: "In milestone 2
 * and 3, there are two types of confirmers. Keep only each proposed activity completed section. The above yes partial no is not
 * required."; server: HandholdingCheckpoints.AnswersCheckpoints). A review answers each requirement's "Is proposed activity
 * completed" once, with its checkpoints shown for reference.
 */
export function stageOptions(q: RequirementDetails, stage: CheckpointStage): Option[] {
  return stage === 'baseline' ? checkpointOptions(q) : [];
}

/**
 * A requirement that drops out of a progress review (it stays done; server: HandholdingCheckpoints.RequirementCarried): every
 * checkpoint confirmed Yes before (at the baseline; at review 2 also per checkpoint at review 1, as answered before 2026-12-14),
 * or at review 2 its proposed activity completed (Yes) at review 1.
 */
export function isCarriedRequirement(q: RequirementDetails, stage: CheckpointStage): boolean {
  if (stage === 'baseline') return false;
  const all = checkpointOptions(q);
  if (all.length > 0 && all.every(o => isCarried(o.checkpoint!, stage))) return true;
  return stage === 'review2' && q.review1ProposedActivity === YES;
}

/**
 * The progress review's copy without the requirements done before (isCarriedRequirement), and without the parameters left empty (a parameter
 * already submitted is left alone). Returns whether anything was dropped.
 */
export function dropCarried(data: BaselineDiagnosticStudyData, stage: CheckpointStage): boolean {
  if (stage === 'baseline') return false;
  let dropped = false;
  data.parameters = (data.parameters ?? []).filter(p => {
    if (!p || p.status === SUBMITTED || p.requirements == null) return true;
    const left = p.requirements.filter(q => !q || !isCarriedRequirement(q, stage));
    if (left.length === p.requirements.length) return true;
    dropped = true;
    p.requirements = left;
    return left.length > 0;
  });
  return dropped;
}

/**
 * 2026-12-15 (the user, approved design): the checkpoints a progress review answers: those not confirmed Yes before (isCarried),
 * each with "Is proposed activity completed", its actionable items and its linked evidences. None at the baseline.
 */
export function reviewOptions(q: RequirementDetails, stage: CheckpointStage): Option[] {
  return stage === 'baseline' ? [] : checkpointOptions(q).filter(o => !isCarried(o.checkpoint!, stage));
}

/** A checkpoint's actionable items at a progress review: the actions the baseline ticked for it (its action plan items). */
export const actionItems = (c: CheckpointInfo): string[] => (c.baselineActions ?? []).filter(a => !!a?.trim());

/**
 * Where a progress review checkpoint's actionable items stand: none planned, every one marked Completed, any marked Pending, or
 * some not marked yet (none Pending).
 */
export type ItemsState = 'none' | 'allCompleted' | 'anyPending' | 'unmarked';

export function itemsState(c: CheckpointInfo, a: CheckpointAnswer): ItemsState {
  const items = actionItems(c);
  if (items.length === 0) return 'none';
  if (items.every(i => a.actions.includes(i))) return 'allCompleted';
  return items.some(i => (a.pending ?? []).includes(i)) ? 'anyPending' : 'unmarked';
}

/**
 * 2026-12-21 (the user: "When actionable item is click as completed, in a particular checkpoint means all the actionable item is
 * completed. The conformance automatically will be yes. In case of any pending, it should not be yes."): the answers a progress
 * review checkpoint may take. Every item Completed: Yes only; any item Pending or not marked yet: Partial or No; no items
 * planned: any (server: CheckpointAnswers.CheckReview).
 */
export function reviewChoices(c: CheckpointInfo, a: CheckpointAnswer): readonly string[] {
  const state = itemsState(c, a);
  return state === 'none' ? ANSWERS : state === 'allCompleted' ? [YES] : [PARTIAL, NO];
}

/**
 * The answer as the items stand (reviewChoices): Yes once every item is Completed; a Yes is cleared when an item is Pending or
 * not marked, and the consultant chooses Partial or No. A checkpoint without items is left as it is.
 */
export function autoReviewAnswer(c: CheckpointInfo, a: CheckpointAnswer): CheckpointAnswer {
  const state = itemsState(c, a);
  if (state === 'allCompleted') return a.answer === YES ? a : { ...a, answer: YES };
  return state !== 'none' && a.answer === YES ? { ...a, answer: null } : a;
}

/** An actionable item marked Completed (done) or Pending, and the answer that follows from the items (autoReviewAnswer). */
export function markReviewItem(c: CheckpointInfo, a: CheckpointAnswer, item: string, done: boolean): CheckpointAnswer {
  return autoReviewAnswer(c, {
    ...a,
    actions: done ? [...a.actions.filter(x => x !== item), item] : a.actions.filter(x => x !== item),
    pending: done ? (a.pending ?? []).filter(x => x !== item) : [...(a.pending ?? []).filter(x => x !== item), item],
  });
}

/** The progress review answers to start from: those saved in the requirement, else the server's (with the items it has done). */
export function initialReviewAnswers(q: RequirementDetails, stage: CheckpointStage): CheckpointAnswer[] {
  return reviewOptions(q, stage).map(o => {
    const c = o.checkpoint!;
    const saved = q.checkpointAnswers?.find(a => a.id === c.id);
    if (saved) return { ...saved, actions: [...saved.actions], pending: saved.pending ? [...saved.pending] : saved.pending };
    const answer = (stage === 'review1' ? c.review1Answer : c.review2Answer) ?? null;
    const done = (stage === 'review1' ? c.review1Done : c.review2Done) ?? [];
    const items = actionItems(c);
    const actions = items.filter(i => done.some(d => d.trim().toLowerCase() === i.trim().toLowerCase()));
    return { id: c.id, answer, actions, remarks: null, pending: answer ? items.filter(i => !actions.includes(i)) : [] };
  });
}

/** The requirement's "Is proposed activity completed" from its checkpoints: all Yes = Yes, all No = No, else Partial. */
export function proposedOf(answers: readonly CheckpointAnswer[]): string | null {
  if (answers.length === 0 || answers.some(a => !a.answer)) return null;
  if (answers.every(a => a.answer === YES)) return YES;
  return answers.every(a => a.answer === NO) ? NO : PARTIAL;
}

/** The answers to start from: those saved in the requirement, else the server's answers of this stage (its checkpoints only). */
export function initialAnswers(q: RequirementDetails, stage: CheckpointStage): CheckpointAnswer[] {
  if (stage !== 'baseline') return initialReviewAnswers(q, stage);
  return stageOptions(q, stage).map(o => {
    const c = o.checkpoint!;
    const saved = q.checkpointAnswers?.find(a => a.id === c.id);
    if (saved) return { ...saved, actions: [...saved.actions] };
    if (stage === 'baseline') return { id: c.id, answer: c.baselineAnswer ?? null, actions: [...(c.baselineActions ?? [])], remarks: c.baselineRemarks ?? null };
    return { id: c.id, answer: (stage === 'review1' ? c.review1Answer : c.review2Answer) ?? null, actions: [], remarks: null };
  });
}

/** The requirement's conformance from its checkpoints: Yes when all are Yes, No when all are No, else Partial; null until all answered. */
export function conformanceOf(answers: CheckpointAnswer[]): string | null {
  if (answers.length === 0 || answers.some(a => !a.answer)) return null;
  if (answers.every(a => a.answer === YES)) return YES;
  return answers.every(a => a.answer === NO) ? NO : PARTIAL;
}

/** The first problem with the answers (the server's wording, Admin → Texts `checkpoint.problem.*`), or null. */
export function checkpointProblem(q: RequirementDetails, answers: CheckpointAnswer[], stage: CheckpointStage, hasPhoto: boolean, t: T = standardT): string | null {
  for (const o of stageOptions(q, stage)) {
    const c = o.checkpoint!;
    const name = t('checkpoint.problem.name', { Code: o.code ?? '' });
    const a = answers.find(x => x.id === c.id);
    if (!a?.answer) return t('checkpoint.problem.choose', { Checkpoint: name });
    if (a.answer === YES) {
      if (c.evidences.some(e => e.mandatory) && !hasPhoto) return t('checkpoint.problem.evidence', { Checkpoint: name });
    } else if (stage === 'baseline' && !(a.remarks ?? '').trim()) {
      // 2026-12-04 (approved BDS redesign): the gap identified (the remark) stands in for ticked actions, which are planned in
      // the Handholding Action Plan only; the server takes either.
      if (c.actions.length > 0 && a.actions.length === 0) return t('checkpoint.problem.actions', { Checkpoint: name });
      if (c.actions.length === 0) return t('checkpoint.problem.remarks', { Checkpoint: name });
    }
  }
  return null;
}

/** A Yes keeps no actions (as the server stores it). */
export function setAnswer(answers: CheckpointAnswer[], id: number, answer: string): CheckpointAnswer[] {
  return answers.map(a => (a.id === id ? { ...a, answer, actions: answer === YES ? [] : a.actions } : a));
}

export function toggleAction(answers: CheckpointAnswer[], id: number, action: string): CheckpointAnswer[] {
  return answers.map(a => (a.id === id ? { ...a, actions: a.actions.includes(action) ? a.actions.filter(x => x !== action) : [...a.actions, action] } : a));
}

export function setRemarks(answers: CheckpointAnswer[], id: number, remarks: string): CheckpointAnswer[] {
  return answers.map(a => (a.id === id ? { ...a, remarks } : a));
}

/** The ticked actions of the Partial / No answers, once each (as the server adds them to the plan). */
export function plannedFrom(answers: CheckpointAnswer[]): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const a of answers)
    if (a.answer && a.answer !== YES)
      for (const action of a.actions) {
        const key = action.trim().toLowerCase();
        if (key && !seen.has(key)) {
          seen.add(key);
          out.push(action.trim());
        }
      }
  return out;
}

/**
 * The baseline's ticked actions added to the same requirement's Handholding Action Plan (the plan screen's copy), where they
 * can be deleted or more added. They are added to the plan's base too: the server adds them when the baseline is sent, so a
 * later delete in the app is sent as a delete. A plan already submitted is left alone. Returns how many were added.
 */
export function addActionsToPlan(plan: BaselineDiagnosticStudyData | null, requirement: RequirementDetails, actions: string[]): number {
  if (!plan || actions.length === 0) return 0;
  const target = plan.parameters?.flatMap(p => (p?.status === SUBMITTED ? [] : (p?.requirements ?? []))).find(r => r && String(r.id) === String(requirement.id));
  if (!target) return 0;
  const have = new Set((target.plannedActivities ?? []).map(x => x.trim().toLowerCase()));
  const added = actions.filter(a => !have.has(a.trim().toLowerCase()));
  if (added.length === 0) return 0;
  target.plannedActivities = [...(target.plannedActivities ?? []), ...added];
  const base = new Set((target.plannedActivitiesBase ?? []).map(x => x.trim().toLowerCase()));
  target.plannedActivitiesBase = [...(target.plannedActivitiesBase ?? []), ...added.filter(a => !base.has(a.trim().toLowerCase()))];
  return added.length;
}

// ------------------------------------------------------------------ 2026-12-04 (approved redesign): the BDS checklist, as ZED SA's

/** A requirement's state on the Baseline Diagnostic Study checklist (all Yes conforms; any Partial or No is a gap identified). */
export type RequirementState = 'conforms' | 'gap' | 'inProgress' | 'pending';

/** The answers of this stage match those saved in the requirement (its Submit requirement ran with them). */
const savedWith = (q: RequirementDetails, answers: readonly CheckpointAnswer[]) =>
  !!q.checkpointAnswers && answers.every(a => q.checkpointAnswers!.find(s => s.id === a.id)?.answer === a.answer);

/**
 * The state of a requirement on the checklist: its checkpoints' answers of the stage (saved, kept on the phone, else the
 * server's); decided once the requirement was submitted with those answers (the baseline: its conformance; a progress review:
 * the saved answers and "Is proposed activity completed" with its photo rule). Without checkpoints: its conformance (a
 * progress review: its "Is proposed activity completed", Yes conforms).
 */
export function baselineState(q: RequirementDetails, answers?: CheckpointAnswer[], stage: CheckpointStage = 'baseline'): RequirementState {
  const list = answers ?? initialAnswers(q, stage);
  if (answeredOptions(q, stage).length === 0) {
    if (q.reviewNeeded) return 'inProgress';
    if (stage !== 'baseline') {
      if (!q.isProposedActivityCompleted) return 'pending';
      if (!isProgressReviewValid(q)) return 'inProgress';
      return q.isProposedActivityCompleted === YES ? 'conforms' : 'gap';
    }
    return q.conformance === YES ? 'conforms' : q.conformance ? 'gap' : 'pending';
  }
  const given = list.filter(a => !!a.answer);
  if (given.length === 0) return 'pending';
  const saved = stage === 'baseline' ? q.conformance === conformanceOf(list) : savedWith(q, list) && isProgressReviewValid(q);
  if (given.length < list.length || q.reviewNeeded || !saved) return 'inProgress';
  return given.every(a => a.answer === YES) ? 'conforms' : 'gap';
}

/** Checkpoints answered / in all at the stage (a requirement without any counts as one, answered once it has its answer). */
export function baselineCounts(q: RequirementDetails, answers?: CheckpointAnswer[], stage: CheckpointStage = 'baseline'): { answered: number; total: number } {
  if (answeredOptions(q, stage).length === 0) return { answered: (stage === 'baseline' ? q.conformance : q.isProposedActivityCompleted) ? 1 : 0, total: 1 };
  const list = answers ?? initialAnswers(q, stage);
  return { answered: list.filter(a => !!a.answer).length, total: list.length };
}

/** The checkpoints answered at the stage: the baseline's, or (2026-12-15) a progress review's. */
const answeredOptions = (q: RequirementDetails, stage: CheckpointStage) => (stage === 'baseline' ? stageOptions(q, stage) : reviewOptions(q, stage));

/** A parameter's colour: every requirement conforms, any gap, some work done, or nothing yet. */
export function parameterState(states: readonly RequirementState[]): RequirementState {
  if (states.length > 0 && states.every(s => s === 'conforms')) return 'conforms';
  if (states.some(s => s === 'gap')) return 'gap';
  if (states.some(s => s !== 'pending')) return 'inProgress';
  return 'pending';
}

/** The automatic result of a requirement and its reason (the first No, else the first Partial). */
export function requirementResult(answers: readonly CheckpointAnswer[], t: T = standardT): { state: RequirementState; reason: string } {
  const missing = answers.filter(a => !a.answer).length;
  if (answers.length === 0 || missing === answers.length) return { state: 'pending', reason: t('cpflow.reason.pending', { Count: answers.length }) };
  if (missing > 0) return { state: 'inProgress', reason: t('cpflow.reason.pending', { Count: missing }) };
  const no = answers.findIndex(a => a.answer === NO);
  if (no >= 0) return { state: 'gap', reason: t('cpflow.reason.no', { Number: no + 1 }) };
  const partial = answers.findIndex(a => a.answer === PARTIAL);
  if (partial >= 0) return { state: 'gap', reason: t('cpflow.reason.partial', { Number: partial + 1 }) };
  return { state: 'conforms', reason: t('cpflow.reason.allYes') };
}

/**
 * 2026-12-14: a progress review requirement's automatic result, from its "Is proposed activity completed" (Yes conforms, Partial
 * and No are a gap identified; none yet: pending).
 */
export function proposedResult(proposed: string | null | undefined, t: T = standardT): { state: RequirementState; reason: string } {
  if (proposed === YES) return { state: 'conforms', reason: t('cpflow.reason.proposedYes') };
  if (proposed === PARTIAL) return { state: 'gap', reason: t('cpflow.reason.proposedPartial') };
  if (proposed === NO) return { state: 'gap', reason: t('cpflow.reason.proposedNo') };
  return { state: 'pending', reason: t('cpflow.reason.proposedPending') };
}

/** The code of a requirement on the checklist: "<parameter number>.<n>". */
export const requirementCode = (parameterNo: string | null | undefined, index: number) => `${parameterNo ? parameterNo + '.' : ''}${index + 1}`;

/** A remark's points ("• point" lines; a free-text remark of an older version gives one point per line). */
export const remarkPoints = (remarks: string | null | undefined): string[] =>
  (remarks ?? '')
    .split('\n')
    .map(l => l.replace(/^\s*[•\-*]\s*/, '').trim())
    .filter(l => l !== '');

/** The gaps identified of a requirement: the points of its Partial / No checkpoints, once each (the requirement's gap bullets). */
export function gapPoints(answers: readonly CheckpointAnswer[]): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const a of answers)
    if (a.answer === PARTIAL || a.answer === NO)
      for (const p of remarkPoints(a.remarks)) {
        const key = p.toLowerCase();
        if (!seen.has(key)) {
          seen.add(key);
          out.push(p);
        }
      }
  return out;
}

/** Every checkpoint's points as "• point" lines, once each (a progress review's requirement remarks), or null. */
export function allRemarks(answers: readonly CheckpointAnswer[]): string | null {
  const seen = new Set<string>();
  const text = answers
    .flatMap(a => remarkPoints(a.remarks))
    .filter(p => !seen.has(p.toLowerCase()) && !!seen.add(p.toLowerCase()))
    .map(p => '• ' + p)
    .join('\n');
  return text === '' ? null : text;
}

/** The remarks of the Yes checkpoints as "• point" lines (the requirement's remarks), or null. */
export function yesRemarks(answers: readonly CheckpointAnswer[]): string | null {
  const text = answers
    .filter(a => a.answer === YES)
    .flatMap(a => remarkPoints(a.remarks))
    .map(p => '• ' + p)
    .join('\n');
  return text === '' ? null : text;
}
