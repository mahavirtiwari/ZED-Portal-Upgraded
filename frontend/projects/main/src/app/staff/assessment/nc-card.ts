import { t } from '../../content/page-text';
import { dateText } from '../date-text';
import { flag, num, text } from './assessment-shared';
import { Checkpoint, CheckpointAnswer, CheckpointValue } from './checkpoint-dialog';
import { answerLabel } from './cp-answer';
import { CpBadge, CpEvidence, CpStatus, CpStep, photoEvidence } from './cp-card';

type Row = Record<string, unknown>;

/**
 * 2026-12-19 (the user: "Today's design change for parameter section is also implemented in NC round sections. If not, please
 * do the same in similar design."): what the desktop assessor's NC round page (da-details, "By round") and the site assessor's
 * NC round (remote-assessment) share to show an NC checkpoint as the site details page's NC rounds tab does (zed-cp-card): the
 * part that raised it on the left (NC 1: the page's own assessment; later rounds: the previous round's review), then the
 * round's "NC {round} reply and review" part with the unit's reply and the assessor's answer. Desktop and site are never mixed:
 * each page passes its own answers (memory: desktop-site-separate).
 */

const PICTURE = /\.(jpe?g|png|gif|webp|bmp)(\?|#|$)/i;

/** Where the round stands for a requirement: the unit has not replied, it replied (to review), or the assessor has decided it. */
export type NcPhase = 'waiting' | 'review' | 'done';

/** The same requirement (section and requirement codes) in another row (the first assessment, another round). */
export function sameRequirement(a: Row | undefined, b: Row): boolean {
  return !!a && text(a, 'SectionCode').trim() === text(b, 'SectionCode').trim() && text(a, 'RequirementCode').trim() === text(b, 'RequirementCode').trim();
}

/** The same checkpoint (by its code) among another row's checkpoints. */
export function sameCheckpoint(list: readonly Checkpoint[], c: Checkpoint): Checkpoint | undefined {
  return list.find((x) => x.optionCode === c.optionCode);
}

/**
 * The unit's reply files of a round as evidence rows. With <code>track</code> the row and its opened state go with it (the
 * desktop assessor's page records each file opened, as its old list did). With <code>round</code> (the round under review) each
 * file of that round carries its key for the assessor's "viewed" (withViews).
 */
export function ncReplyFiles(rows: readonly Row[], track = false, round = 0): CpEvidence[] {
  return rows
    .filter((e) => !!text(e, 'FileUrl'))
    .map((e) => {
      const url = text(e, 'FileUrl');
      const date = text(e, 'SyncedDate');
      const ev: CpEvidence = {
        name: text(e, 'EvidenceName') || t('staff.ncCard.file', 'File sent by the unit'),
        detail: date ? t('staff.ncCard.sent', 'Sent {date}', { date: dateText(date) }) : t('staff.ncCard.sentByUnit', 'Sent by the unit'),
        url, photo: PICTURE.test(url),
      };
      // 2026-12-22 (migration 0264): a reply document of round `round` carries its row id, recorded when the assessor opens it.
      if (round && num(e, 'NcCount') === round && Number(e['Id']) > 0) ev.view = { kind: 'evidence', id: Number(e['Id']) };
      return track ? { ...ev, row: e, opened: flag(e, 'Opened') } : ev;
    });
}

/** A live camera photo of the unit's NC reply to one checkpoint (ZED MSME app, 2026-12-21). */
export interface NcCheckpointReplyPhoto {
  /** 2026-12-22 (migration 0264): the photo's row id, recorded when the assessor opens it. */
  id?: number;
  url: string;
  takenAt: string | null;
  latitude: number | null;
  longitude: number | null;
}

/**
 * 2026-12-21: the unit's NC reply to one checkpoint (the ZED MSME app replies per checkpoint: live camera photos and a comment).
 * Older app versions reply per requirement (the round's evidence rows and the requirement's comment); those have none.
 */
export interface NcCheckpointReply {
  /** The NC round (1..5) the reply answers. */
  ncCount: number;
  /** The parameter's code (= the requirement row's SectionCode). */
  sectionCode: string;
  /** = the requirement row's RequirementCode. */
  requirementCode: string;
  /** The checkpoint's OptionCode in that round. */
  optionCode: string;
  comment: string | null;
  repliedOn: string | null;
  photos: NcCheckpointReplyPhoto[];
}

/** A code compared loosely: trimmed, case ignored, and "01" the same as "1". */
function codeKey(v: unknown): string {
  const s = String(v ?? '').trim().toLowerCase();
  return /^\d+$/.test(s) ? String(Number(s)) : s;
}

/** The checkpoint's own reply in round <code>nc</code> (matched by round, the requirement row's codes and the checkpoint's code). */
export function checkpointReply(list: readonly NcCheckpointReply[] | null | undefined, r: Row | undefined, c: Checkpoint, nc: number): NcCheckpointReply | undefined {
  if (!r || !list?.length) return undefined;
  const section = codeKey(text(r, 'SectionCode'));
  const requirement = codeKey(text(r, 'RequirementCode'));
  const option = codeKey(c.optionCode);
  return list.find((x) => Number(x.ncCount) === nc && codeKey(x.sectionCode) === section && codeKey(x.requirementCode) === requirement
    && codeKey(x.optionCode) === option);
}

/** The checkpoint reply's photos as picture evidence ("Photo 1", where and when it was taken, how far from the unit). */
export function ncReplyPhotos(reply: NcCheckpointReply, unit: { lat: number; lng: number } | null): CpEvidence[] {
  return (reply.photos ?? []).filter((p) => !!p?.url).map((p, i) => ({
    ...photoEvidence({ name: t('staff.ncCard.photoNo', 'Photo {number}', { number: i + 1 }), url: p.url, createdDate: p.takenAt, latitude: p.latitude, longitude: p.longitude }, unit),
    ...(p.id ? { view: { kind: 'photo' as const, id: Number(p.id) } } : {}),
  }));
}

/**
 * 2026-12-22 (migration 0264, approved NC review design "nc-review-view-first-design.html"; the user: "In a particular checkpoint,
 * till all evidences are not being opened, their respective conformance level should not be visible"): the NC reply files the
 * assessor opened, as the page data gives them (reply documents by their MsmeEvidences row id, checkpoint photos by theirs).
 */
export interface NcViewed {
  evidences?: number[];
  photos?: number[];
}

/** A reply file's key ("photo:12"), as the opened set keeps it. */
export function ncViewKey(v: NonNullable<CpEvidence['view']>): string {
  return v.kind + ':' + v.id;
}

/** The server's opened files as keys. */
export function ncViewedKeys(v: NcViewed | null | undefined): Set<string> {
  return new Set([...(v?.evidences ?? []).map((id) => 'evidence:' + id), ...(v?.photos ?? []).map((id) => 'photo:' + id)]);
}

/**
 * The round's reply files with what the assessor has opened: each file with a key (a reply document of the round, a checkpoint's
 * photo) is marked viewed from <code>opened</code>; a file without one (another round's row) has nothing to record and holds nothing.
 */
export function withViews(list: readonly CpEvidence[], opened: ReadonlySet<string>): CpEvidence[] {
  return list.map((e) => (e.view ? { ...e, viewed: opened.has(ncViewKey(e.view)) } : e));
}

/**
 * The round's reply on a checkpoint's card. With the checkpoint's own reply: its photos, then the requirement's reply files of
 * the round (the file that puts every checkpoint's photos together, tagged as such; still opened before answering), and its
 * own comment. Without one (older data, an older app): the requirement's files and comment as before.
 */
export function ncCardReply(own: NcCheckpointReply | undefined, files: CpEvidence[], comment: string, unit: { lat: number; lng: number } | null): { evidence: CpEvidence[]; comment: string } {
  if (!own) return { evidence: files, comment };
  const all = t('staff.ncCard.allCheckpoints', 'All checkpoints of the requirement');
  return {
    evidence: [...ncReplyPhotos(own, unit), ...files.map((f) => ({ ...f, tags: [...(f.tags ?? []), all] }))],
    comment: (own.comment ?? '').trim(),
  };
}

/** Evidence shown for reading only (an earlier part): no row to record as opened, no "Opened" or "Viewed" state. */
export function readOnlyEvidence(list: readonly CpEvidence[]): CpEvidence[] {
  return list.map((e) => ({ ...e, row: undefined, opened: undefined, view: undefined, viewed: undefined }));
}

/** The round part's bar title. */
export function ncPartTitle(round: number): string {
  return t('staff.ncCard.review', 'NC {round} reply and review', { round });
}
/** An earlier round's part, on the left from NC 2 on. */
export function ncPreviousTitle(round: number): string {
  return t('staff.ncCard.previous', 'NC {round} review', { round });
}
/** The round part's evidence row name. */
export function ncReplyLabel(): string {
  return t('staff.ncCard.reply', "Unit's reply");
}
/** The round part's evidence row while the unit has not replied. */
export function ncNotSubmitted(): string {
  return t('staff.ncCard.notSubmitted', 'Not submitted yet. The unit replies in the ZED MSME app.');
}
/** Under the locked answer while the unit has not replied. */
export function ncLockedNote(): string {
  return t('staff.ncCard.locked', 'Opens when the unit submits');
}

/** The round part's state on its bar. */
export function ncBadge(phase: NcPhase): CpBadge {
  if (phase === 'waiting') return { text: t('staff.ncCard.badge.waiting', 'Waiting for the unit'), v: 'wait' };
  if (phase === 'review') return { text: t('staff.ncCard.badge.review', 'Replied · to review'), v: 'review' };
  return { text: t('staff.ncCard.badge.done', 'Reviewed'), v: 'done' };
}

/** The checkpoint's state after its text: Closed (Yes in the round), Open (Partial / No), else Waiting or To review. */
export function ncStatus(value: CheckpointValue | null | undefined, phase: NcPhase): CpStatus {
  if (value === 'Yes') return { text: t('staff.ncCard.state.closed', 'Closed'), v: 'Yes' };
  if (value) return { text: t('staff.ncCard.state.open', 'Open'), v: 'No' };
  if (phase === 'waiting') return { text: t('staff.ncCard.state.waiting', 'Waiting'), v: '' };
  if (phase === 'review') return { text: t('staff.ncCard.state.toReview', 'To review'), v: 'Partial' };
  return { text: t('staff.ncCard.state.open', 'Open'), v: 'No' };
}

/**
 * The checkpoint's way through the rounds under its text: the assessment that raised it ("Desktop assessment" or "Site
 * assessment"), then each round's answer up to the one shown, the round shown marked "now". 2026-12-22 (approved NC review
 * design): one row per round in the "Conformance by round" box; a round not answered yet reads "To review" (or "Waiting" while
 * the unit has not replied).
 */
export function ncHistory(site: boolean, first: CheckpointValue | null | undefined, rounds: readonly { round: number; value: CheckpointValue | null | undefined; phase: NcPhase; current: boolean }[]): CpStep[] {
  const out = [ncStep(site ? t('staff.ncCard.trail.site', 'Site assessment') : t('staff.ncCard.trail.desktop', 'Desktop assessment'), first, '—')];
  for (const r of rounds) {
    const pending = !r.current || r.phase === 'done' ? '—' : r.phase === 'waiting' ? ncWaitingText() : ncToReviewText();
    out.push({ ...ncStep(t('staff.ncCard.history.round', 'NC {round}', { round: r.round }), r.value, pending), now: r.current });
  }
  return out;
}
/** One row of the "Conformance by round" box: the answer's chip, or the pending text in grey. */
export function ncStep(label: string, v: CheckpointValue | null | undefined, pending: string): CpStep {
  return v ? { label, value: answerLabel(v), v: v.toLowerCase() } : { label, value: pending, v: 'wait' };
}
/** A round's row while the unit has not replied. */
export function ncWaitingText(): string {
  return t('staff.ncCard.trail.waiting', 'Waiting');
}
/** A round's row the assessor has not answered yet. */
export function ncToReviewText(): string {
  return t('staff.ncCard.trail.toReview', 'To review');
}

/**
 * The checkpoints that raised the NC (Partial or No before the round), each with its number in the requirement; all of them
 * where no answer says which (as the site details page's NC rounds tab).
 */
export function raisedCheckpoints(cps: readonly Checkpoint[], raising: (c: Checkpoint) => CheckpointValue | null | undefined): { c: Checkpoint; no: number }[] {
  const all = cps.map((c, i) => ({ c, no: i + 1 }));
  const raised = all.filter((x) => {
    const v = raising(x.c);
    return v === 'No' || v === 'Partial';
  });
  return raised.length ? raised : all;
}

/** The checkpoint as zed-cp-card shows it in a round: the raising answer as its first part, the round's answer as its second. */
export function ncCardOf(c: Checkpoint, left: CheckpointAnswer | null | undefined, round: CheckpointAnswer | null | undefined): Checkpoint {
  return { ...c, desktop: left ?? null, site: round ?? null };
}
