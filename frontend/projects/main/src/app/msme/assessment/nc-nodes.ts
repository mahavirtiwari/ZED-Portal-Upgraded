import { NcCheckpointReply, NcHelpCheckpoint, NcHelpReport, NcHelpRequirement, NcHelpTemplate, NcHelpVideo, NcRaisedCheckpoint, NonConformanceReport, Row } from './assessment.api';
import { NcRoundView, NcRequirementView, OptionView } from './assessment-view';
import { playableVideo } from './nc-help';

/**
 * 2026-12-22 (the user's approved design msme-web-nc-design.html: the applicant's web NC section "is not aligned with the mobile app
 * changes in NC section"): the web page shows an NC round as the ZED MSME app's NC screen does (components/NcReplies.ts there):
 * each requirement with only the checkpoints the round raised hanging under it, each checkpoint with its own conformance, the
 * assessor's remark once, how to close it, its own templates, and the unit's reply to it (camera photos and a comment).
 *
 * The raised checkpoints: those the server lists for the round (the app's `ncRaised`, the same rule); else, on the open round,
 * those the NC help lists; else one node on the whole requirement, answered as before. Never every checkpoint.
 */
export interface NcReplyPhoto {
  url: string;
  takenAt: string | null;
}

export interface NcReplyFile {
  name: string;
  url: string;
}

export interface NcNodeReply {
  comment: string;
  /** An ISO date (a checkpoint reply) or the procedure's text (a reply to the whole requirement). */
  date: string | null;
  iso: boolean;
  photos: NcReplyPhoto[];
  files: NcReplyFile[];
}

export interface NcNode {
  key: string;
  /** "Checkpoint N": the checkpoint's place in its requirement; null for the whole requirement. */
  no: number | null;
  text: string;
  subOptions: string[];
  answer: 'No' | 'Partial' | null;
  /** The assessor's remark, each line once. */
  remark: string;
  whatToDo: string[];
  /** Only this checkpoint's templates (the whole requirement: all of its raised checkpoints'). */
  templates: NcHelpTemplate[];
  reply: NcNodeReply | null;
  /** Replied as a whole requirement by an older app (the reply is shown once under the tree). */
  coveredByRequirement: boolean;
}

export interface NcTreeRequirement {
  key: string;
  /** "1.1" */
  code: string;
  name: string;
  purpose: string | null;
  video: NcHelpVideo | null;
  nodes: NcNode[];
  /** The reply to the whole requirement (older app) when its checkpoints have none of their own. */
  wholeReply: NcNodeReply | null;
}

export interface NcTreeSection {
  section: Row;
  requirements: NcTreeRequirement[];
}

const text = (v: unknown) => (v === null || v === undefined ? '' : String(v));
const code = (c: unknown) => {
  const s = text(c).trim();
  return /^\d+$/.test(s) ? String(Number(s)) : s.toLowerCase();
};
const words = (s: unknown) => text(s).replace(/\s+/g, ' ').trim().toLowerCase();
const same = (a: unknown, b: unknown) => text(a).trim() === text(b).trim();

export const nodeReplied = (n: NcNode) => !!n.reply || n.coveredByRequirement;

/** The remark with each line once (the requirement's remark often repeats one line per checkpoint), as the app's dedupeRemarks. */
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

/** The help entry of one checkpoint: by its code, else by its text (the app's helpCheckpointOf). */
export function helpCheckpointOf(help: NcHelpRequirement | null | undefined, option: Row): NcHelpCheckpoint | null {
  const list = help?.checkpoints ?? [];
  return list.find((c) => code(c.optionCode) === code(option['OptionCode']))
    ?? list.find((c) => !!words(c.text) && words(c.text) === words(option['OptionName']))
    ?? null;
}

/** "yyyy-MM-dd" and the days left from `today` (0 = the last day, negative = passed); null when not a date. */
export function dueOf(date: string | null | undefined, today: Date = new Date()): { date: Date; days: number } | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec((date ?? '').trim());
  if (!m) return null;
  const due = Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]));
  const now = Date.UTC(today.getFullYear(), today.getMonth(), today.getDate());
  return { date: new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3])), days: Math.round((due - now) / 86400000) };
}

function answerOf(...values: unknown[]): 'No' | 'Partial' | null {
  for (const v of values) {
    const a = text(v).trim().toLowerCase();
    if (a === 'no') return 'No';
    if (a === 'partial') return 'Partial';
  }
  return null;
}

function uniqueTemplates(list: NcHelpTemplate[]): NcHelpTemplate[] {
  const seen = new Set<number>();
  return list.filter((t) => !seen.has(t.id) && !!seen.add(t.id));
}

function checkpointReply(r: NcCheckpointReply): NcNodeReply {
  return { comment: text(r.comment).trim(), date: r.repliedOn ?? null, iso: true, photos: (r.photos ?? []).filter((p) => !!p.url), files: [] };
}

/** The requirement's own reply of the round (MsmeComments and the reply's documents). */
function requirementReply(req: NcRequirementView): NcNodeReply | null {
  if (!req.responded) return null;
  const files = req.current.filter((e) => typeof e['FileUrl'] === 'string' && e['FileUrl'])
    .map((e) => ({ name: text(e['EvidenceName']), url: text(e['FileUrl']) }));
  const isPdf = (f: NcReplyFile) => /\.pdf($|\?)/i.test(f.url);
  return {
    comment: text(req.requirement['MsmeComments']).trim(),
    date: text(req.requirement['MsmeUpdatedDate']) || null,
    iso: false,
    photos: files.filter((f) => !isPdf(f)).map((f) => ({ url: f.url, takenAt: null })),
    files: files.filter(isPdf),
  };
}

function requirementTree(
  round: number, sectionNo: string, req: NcRequirementView, help: NcHelpRequirement | null,
  raised: readonly NcRaisedCheckpoint[], replies: readonly NcCheckpointReply[],
): NcTreeRequirement {
  const r = req.requirement;
  const sc = text(r['SectionCode']).trim();
  const rc = text(r['RequirementCode']).trim();
  const mine = raised.filter((x) => x.round === round && same(x.sectionCode, sc) && same(x.requirementCode, rc));
  const myReplies = replies.filter((x) => x.round === round && same(x.sectionCode, sc) && same(x.requirementCode, rc));
  const requirementRemark = text(r['PreviousAssessorRemarks']);
  const own = requirementReply(req);

  const picked = req.options
    .map((o: OptionView, i) => ({
      o, n: i + 1,
      raised: mine.find((x) => code(x.optionCode) === code(o.option['OptionCode'])) ?? null,
      help: helpCheckpointOf(help, o.option),
    }))
    .filter((x) => (mine.length > 0 ? !!x.raised : !!x.help));

  let nodes: NcNode[];
  let wholeReply: NcNodeReply | null = null;
  if (picked.length > 0) {
    const withReply = picked.map((x) => myReplies.find((y) => code(y.optionCode) === code(x.o.option['OptionCode'])) ?? null);
    // Replied as a whole by an older app: the requirement has a reply, none of its checkpoints has one.
    const whole = !!own && withReply.every((y) => !y);
    if (whole) wholeReply = own;
    nodes = picked.map((x, i) => ({
      key: `${sc}.${rc}/${text(x.o.option['OptionCode']).trim()}`,
      no: x.n,
      text: text(x.o.option['OptionName']).trim() || text(x.help?.text).trim(),
      subOptions: x.o.subOptions.map((s) => text(s['SubOptionName'])).filter((s) => !!s.trim()),
      answer: answerOf(x.raised?.answer, x.help?.answer),
      remark: dedupeRemarks(text(x.raised?.remarks).trim() || text(x.help?.remarks).trim() || requirementRemark),
      whatToDo: x.help?.whatToDo ?? [],
      templates: x.help?.templates ?? [],
      reply: withReply[i] ? checkpointReply(withReply[i]!) : null,
      coveredByRequirement: whole,
    }));
  } else {
    const all = help?.checkpoints ?? [];
    nodes = [{
      key: `${sc}.${rc}/`,
      no: null,
      text: text(r['RequirementName']).trim() || text(help?.requirementName).trim(),
      subOptions: [],
      answer: answerOf(...all.map((c) => c.answer)),
      remark: dedupeRemarks(requirementRemark || all.map((c) => text(c.remarks)).join('\n')),
      whatToDo: [...new Set(all.flatMap((c) => c.whatToDo))],
      templates: uniqueTemplates(all.flatMap((c) => c.templates)),
      reply: own,
      coveredByRequirement: false,
    }];
  }

  return {
    key: `${sc}.${rc}`,
    code: `${sectionNo}.${rc}`,
    name: text(r['RequirementName']).trim() || text(help?.requirementName).trim(),
    purpose: help?.purpose?.trim() || null,
    video: playableVideo(help?.video ?? null),
    nodes,
    wholeReply,
  };
}

/**
 * The round's parameters with their requirements' trees. The NC help belongs to the open round only (the round the unit is answering in
 * the ZED MSME app); earlier rounds show their raised checkpoints and replies, read-only.
 */
export function ncTreeSections(
  round: NcRoundView, report: NonConformanceReport, help: NcHelpReport | null, sectionNo: (section: Row) => string,
): NcTreeSection[] {
  const openHelp = help && help.ncCount === round.number ? help.requirements : [];
  const raised = report.raisedCheckpoints ?? [];
  const replies = report.checkpointReplies ?? [];
  return round.sections
    .filter((s) => s.requirements.length > 0)
    .map((s) => ({
      section: s.section,
      requirements: s.requirements.map((req) => {
        const sc = text(req.requirement['SectionCode']).trim();
        const rc = text(req.requirement['RequirementCode']).trim();
        const h = openHelp.find((x) => same(x.sectionCode, sc) && same(x.requirementCode, rc)) ?? null;
        return requirementTree(round.number, sectionNo(s.section), req, h, raised, replies);
      }),
    }));
}
