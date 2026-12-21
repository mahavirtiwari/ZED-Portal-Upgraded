import type { NcHelpCheckpoint, NcHelpRequirement } from '../api';
import { elementNo, Status, type Element, type NcDetails, type Option, type Requirement } from '../models';
import { requirementNo } from './RequirementCard';

/**
 * 2026-12-21 (approved design msme-app-nc-reply-design.html; the user: "only show those checkpoints where NC is raised and applicant
 * will upload the relevant document and provide the comment against the same"): the NCs of a round's questionnaire, one per raised
 * checkpoint, each answered on its own (live camera photos and a comment, Msme/SubmitNcCheckpoint).
 *
 * The raised checkpoints: those the server marks (`ncRaised`); else, for NC details kept on the phone from before, those the NC help
 * lists (the same rule on the server); else, when neither says, one NC on the whole requirement, answered as before
 * (Msme/SubmitNcRequirement). Never every checkpoint.
 */
export type NcNode = {
  /** Unique in the round: requirement id, then the checkpoint's code ("" for the whole requirement). */
  key: string;
  element: Element;
  /** The parameter's number on screen ("1"). */
  major: string;
  requirement: Requirement;
  /** "1.1" */
  requirementNo: string;
  /** The checkpoint, or null: the NC is on the whole requirement. */
  option: Option | null;
  /** The checkpoint's number in its requirement (1, 2…); null for the whole requirement. */
  no: number | null;
  /** "No" or "Partial" when known. */
  answer: 'No' | 'Partial' | null;
  /** The NC help of this checkpoint (or of every raised checkpoint, for the whole requirement). */
  help: NcHelpCheckpoint[];
};

const code = (c: string | null | undefined) => {
  const t = (c ?? '').trim();
  return /^\d+$/.test(t) ? String(Number(t)) : t.toLowerCase();
};
const text = (t: string | null | undefined) => (t ?? '').replace(/\s+/g, ' ').trim().toLowerCase();

function answerOf(...values: Array<string | null | undefined>): 'No' | 'Partial' | null {
  for (const v of values) {
    const a = (v ?? '').trim().toLowerCase();
    if (a === 'no') return 'No';
    if (a === 'partial') return 'Partial';
  }
  return null;
}

/** The help entry of one checkpoint: by its code, else by its text. */
export function helpCheckpointOf(help: NcHelpRequirement | null | undefined, option: Option): NcHelpCheckpoint | null {
  const list = help?.checkpoints ?? [];
  return list.find(c => code(c.optionCode) === code(option.code)) ?? list.find(c => !!text(c.text) && text(c.text) === text(option.label)) ?? null;
}

/** The NCs of one requirement (see the type): its raised checkpoints in their order, else one on the whole requirement. */
export function requirementNodes(element: Element, requirement: Requirement, index: number, help: NcHelpRequirement | null): NcNode[] {
  const major = elementNo(element);
  const no = requirementNo(major, requirement.code, index);
  const options = requirement.options ?? [];
  const base = { element, major, requirement, requirementNo: no };
  const marked = options.some(o => o.ncRaised === true);
  const picked = options
    .map((option, i) => ({ option, n: i + 1, h: helpCheckpointOf(help, option) }))
    .filter(x => (marked ? x.option.ncRaised === true : x.h != null));
  if (picked.length > 0)
    return picked.map(x => ({
      ...base,
      key: `${requirement.id}/${x.option.code}`,
      option: x.option,
      no: x.n,
      answer: answerOf(x.option.ncAnswer, x.h?.answer),
      help: x.h ? [x.h] : [],
    }));
  return [{ ...base, key: `${requirement.id}/`, option: null, no: null, answer: null, help: help?.checkpoints ?? [] }];
}

/** Every NC of the round's questionnaire, parameter by parameter (the reply screen walks through them). */
export function ncNodes(nc: NcDetails | null | undefined, help: NcHelpRequirement[] | null | undefined): NcNode[] {
  const out: NcNode[] = [];
  for (const element of nc?.parameters ?? [])
    (element.requirements ?? []).forEach((r, i) => {
      const h = help?.find(x => String(x.sectionCode).trim() === String(element.code).trim() && String(x.requirementCode).trim() === String(r.code).trim()) ?? null;
      out.push(...requirementNodes(element, r, i, h));
    });
  return out;
}

/** Sent (the server has it). */
export function nodeReplied(n: NcNode): boolean {
  return n.option ? n.option.ncStatus === Status.SUBMITTED : n.requirement.status === Status.SUBMITTED;
}

/** Saved on the phone and waiting for the connection. */
export function nodeSaved(n: NcNode): boolean {
  return n.option ? n.option.ncStatus === Status.COMPLETED : n.requirement.status === Status.COMPLETED;
}

/** How many photos the reply has (on the phone, else as the server said). */
export function nodePhotoCount(n: NcNode): number {
  if (!n.option) return (n.requirement.photos ?? []).length;
  const local = (n.option.ncPhotos ?? []).length;
  return local > 0 ? local : (n.option.ncReplyPhotos ?? 0);
}

/**
 * The assessor's remark shown once: the checkpoint's own (else its NC help's), else the requirement's; repeated lines (the
 * requirement's remark often repeats one line per checkpoint) are dropped.
 */
export function nodeRemark(n: NcNode): string {
  const own = n.option ? (n.option.ncRemarks?.trim() || n.help[0]?.remarks?.trim() || '') : '';
  return dedupeRemarks(own || n.requirement.assessorRemarks || '');
}

export function dedupeRemarks(remarks: string | null | undefined): string {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const line of (remarks ?? '').split(/\r?\n/)) {
    const t = line.trim();
    const k = t.replace(/\s+/g, ' ').toLowerCase();
    if (!t || seen.has(k)) continue;
    seen.add(k);
    out.push(t);
  }
  return out.join('\n');
}

/** "yyyy-MM-dd" as dd-mm-yyyy, and the days left from `today` (0 = the last day, negative = passed); null when not a date. */
export function dueOf(date: string | null | undefined, today: Date = new Date()): { text: string; days: number } | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec((date ?? '').trim());
  if (!m) return null;
  const due = Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]));
  const now = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
  return { text: `${m[3]}-${m[2]}-${m[1]}`, days: Math.round((due - now) / 86400000) };
}
