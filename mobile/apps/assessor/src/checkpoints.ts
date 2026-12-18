/**
 * V4: Yes / Partial / No for each checkpoint of a requirement, as on the web (server Zed.Core CheckpointAnswers, which
 * checks the same rules again). A requirement whose options carry a checkpoint is answered checkpoint by checkpoint; its
 * conformance follows: Yes only when every checkpoint is Yes (a Partial is not conforming).
 */
import { fillPlaceholders, htmlToPlain } from '@zed/shared';
import { BUILT_IN_TEXTS } from './content/builtInTexts';
import { APP_TEXTS, type T } from './content/texts';
import { NO, YES, type CheckpointAnswer, type CheckpointEvidence, type Option, type RequirementDetails } from './models';

export const PARTIAL = 'Partial';
export const ANSWERS = [YES, PARTIAL, NO] as const;

/** A text's standard wording (Admin → Texts not at hand): for the checks called without the screen's `t`. */
export const standardText: T = (key, fields) => htmlToPlain(fillPlaceholders(BUILT_IN_TEXTS[APP_TEXTS + key] ?? '', fields)).trim();

/** The options of the requirement that are checkpoints. */
export function checkpointOptions(q: RequirementDetails): Option[] {
  return (q.options ?? []).filter((o): o is Option => !!o?.checkpoint);
}

export const hasCheckpoints = (q: RequirementDetails) => checkpointOptions(q).length > 0;

/** The answers to start from: those saved in the requirement, else the site answers the server sent. */
export function initialAnswers(q: RequirementDetails): CheckpointAnswer[] {
  return checkpointOptions(q).map(o => {
    const saved = q.checkpointAnswers?.find(a => a.id === o.id);
    if (saved) return { ...saved, actions: [...saved.actions] };
    const c = o.checkpoint!;
    return { id: o.id, answer: c.siteAnswer ?? null, actions: [...(c.siteActions ?? [])], remarks: c.siteRemarks ?? null };
  });
}

/** Yes when every checkpoint is Yes, else No; null until every checkpoint is answered. */
export function conformanceOf(answers: CheckpointAnswer[]): string | null {
  if (answers.length === 0 || answers.some(a => !a.answer)) return null;
  return answers.every(a => a.answer === YES) ? YES : NO;
}

/**
 * 2026-12-15 (the user: "I have captured all the evidences in Site Assessor app but not able to sync"): the evidences photographed
 * here (their ids); such an evidence counts for Yes whether or not the unit uploaded it (the server's CheckpointAnswers.Check).
 */
export function capturedEvidence(
  checks: readonly { id: number; available?: string | null; photoIds: string[] }[],
  listed: readonly { id: number; name: string }[] = [],
): (e: CheckpointEvidence) => boolean {
  const ids = new Set(checks.filter(c => c.photoIds.length > 0 && c.available !== NO).map(c => c.id));
  const key = (s: string | null | undefined) => (s ?? '').trim().toLowerCase();
  // A checkpoint saved on the phone before 2026-12-15 has no evidence ids: matched by name then.
  const names = new Set(listed.filter(e => ids.has(e.id)).map(e => key(e.name)));
  return e => (e.id != null ? ids.has(e.id) : key(e.name) !== '' && names.has(key(e.name)));
}

/** The first problem with the answers (the server's wording, Admin → Texts), or null. */
export function checkpointProblem(
  q: RequirementDetails,
  answers: CheckpointAnswer[],
  t: T = standardText,
  captured: (e: CheckpointEvidence) => boolean = () => false,
): string | null {
  for (const o of checkpointOptions(q)) {
    const name = t('checkpoint.problem.name', { Code: o.code ?? '' });
    const a = answers.find(x => x.id === o.id);
    const c = o.checkpoint!;
    if (!a?.answer) return t('checkpoint.problem.choose', { Checkpoint: name });
    if (a.answer === YES) {
      const mandatory = c.evidences.filter(e => e.mandatory && !captured(e));
      const missing = mandatory.find(e => !e.uploaded);
      if (missing) return t('checkpoint.problem.notUploaded', { Checkpoint: name, Evidence: missing.name ?? '' });
      const refused = mandatory.find(e => e.verified === NO);
      if (refused) return t('checkpoint.problem.notVerified', { Checkpoint: name, Evidence: refused.name ?? '' });
    } else if (c.actions.length > 0 && a.actions.length === 0) {
      return t('checkpoint.problem.actions', { Checkpoint: name });
    } else if (c.actions.length === 0 && !(a.remarks ?? '').trim()) {
      return t('checkpoint.problem.remarks', { Checkpoint: name });
    }
  }
  return null;
}

/** A Yes keeps no actions (as the server stores it). */
export function setAnswer(answers: CheckpointAnswer[], id: number, answer: string): CheckpointAnswer[] {
  return answers.map(a => (a.id === id ? { ...a, answer, actions: answer === YES ? [] : a.actions } : a));
}

export function toggleAction(answers: CheckpointAnswer[], id: number, action: string): CheckpointAnswer[] {
  return answers.map(a =>
    a.id === id ? { ...a, actions: a.actions.includes(action) ? a.actions.filter(x => x !== action) : [...a.actions, action] } : a,
  );
}

export function setRemarks(answers: CheckpointAnswer[], id: number, remarks: string): CheckpointAnswer[] {
  return answers.map(a => (a.id === id ? { ...a, remarks } : a));
}

// ------------------------------------------------------------------ 2026-12-02: the checklist's derived statuses

/** A requirement's state on the checklist, from its checkpoints (all Yes conforms; all answered with a No or Partial is an NC). */
export type RequirementState = 'conforms' | 'nc' | 'inProgress' | 'pending';

/** The state of a requirement: its checkpoints' answers (saved, else the server's site answers); without checkpoints its conformance. */
export function requirementState(q: RequirementDetails): RequirementState {
  if (!hasCheckpoints(q)) {
    if (q.reviewNeeded) return 'inProgress';
    return q.conformance === YES ? 'conforms' : q.conformance === NO ? 'nc' : 'pending';
  }
  const answers = initialAnswers(q);
  const given = answers.filter(a => !!a.answer);
  if (given.length === 0) return 'pending';
  if (given.length < answers.length) return 'inProgress';
  // 2026-12-04: answered on the phone but not decided yet (a photo or action missing): still to finish.
  if (q.checkpointAnswers?.length && q.conformance !== conformanceOf(answers)) return 'inProgress';
  return given.every(a => a.answer === YES) ? 'conforms' : 'nc';
}

/** Checkpoints answered / in all (a requirement without checkpoints counts as one, answered once it has a conformance). */
export function checkpointCounts(q: RequirementDetails): { answered: number; total: number } {
  if (!hasCheckpoints(q)) return { answered: q.conformance ? 1 : 0, total: 1 };
  const answers = initialAnswers(q);
  return { answered: answers.filter(a => !!a.answer).length, total: answers.length };
}

/** A parameter's colour: every requirement conforms, any NC, some work done, or nothing yet. */
export type ParameterState = 'conforms' | 'nc' | 'inProgress' | 'pending';

export function parameterState(states: readonly RequirementState[]): ParameterState {
  if (states.length > 0 && states.every(s => s === 'conforms')) return 'conforms';
  if (states.some(s => s === 'nc')) return 'nc';
  if (states.some(s => s !== 'pending')) return 'inProgress';
  return 'pending';
}

/** The automatic result of a requirement and its reason (the first No, else the first Partial). */
export function requirementResult(answers: readonly CheckpointAnswer[], t: T = standardText): { state: RequirementState; reason: string } {
  const missing = answers.filter(a => !a.answer).length;
  if (answers.length === 0 || missing === answers.length) return { state: 'pending', reason: t('cpflow.reason.pending', { Count: answers.length }) };
  if (missing > 0) return { state: 'inProgress', reason: t('cpflow.reason.pending', { Count: missing }) };
  const no = answers.findIndex(a => a.answer === NO);
  if (no >= 0) return { state: 'nc', reason: t('cpflow.reason.no', { Number: no + 1 }) };
  const partial = answers.findIndex(a => a.answer === PARTIAL);
  if (partial >= 0) return { state: 'nc', reason: t('cpflow.reason.partial', { Number: partial + 1 }) };
  return { state: 'conforms', reason: t('cpflow.reason.allYes') };
}

/**
 * The action points when an answer is chosen: No ticks every one (fixed), Partial starts with every one ticked (the assessor may
 * untick some), Yes keeps none.
 */
export function actionsFor(c: { actions: string[] }, answer: string, current: readonly string[] = []): string[] {
  if (answer === YES) return [];
  if (answer === NO) return [...c.actions];
  return current.length > 0 ? current.filter(a => c.actions.includes(a)) : [...c.actions];
}

/**
 * The code of a requirement on the checklist: "<parameter number>.<requirement code>", as on the web and the reports.
 * 2026-12-18 (Admin review): the requirement's own code; its position only when the portal sent none (a deleted requirement
 * used to shift every number after it).
 */
export const requirementCode = (parameterCode: string | null | undefined, index: number, ownCode?: string | null) =>
  `${parameterCode ? parameterCode + '.' : ''}${ownCode?.trim() || index + 1}`;
