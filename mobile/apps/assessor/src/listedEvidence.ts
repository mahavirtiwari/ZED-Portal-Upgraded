import { checkpointOptions, conformanceOf, hasCheckpoints, initialAnswers, standardText } from './checkpoints';
import type { T } from './content/texts';
import { EVIDENCE_ADDED, type AssessmentDetails, type CheckpointAnswer, type ListedEvidence, type Option, type PhotoInformation, type RequirementDetails } from './models';

/**
 * V4 (redesign; server SiteEvidenceChecks): the evidences the Admin lists for a requirement are each answered at the site,
 * Yes (available, with its photos, taken or picked from the site tour) or No. A No keeps the requirement from
 * conforming: the checkpoint the evidence belongs to cannot be Yes, and an evidence of no checkpoint (or of a requirement
 * without checkpoints) makes its conformance No. A requirement without listed evidences keeps the free evidence photos
 * ("Add evidence").
 */
export type EvidenceCheck = { id: number; available: 'Yes' | 'No' | null; photoIds: string[] };

/** The photos one listed evidence takes, and a checkpoint with no evidence listed, when the server names no others. */
export const MAX_EVIDENCE_PHOTOS = 3;
export const FREE_PHOTOS_MAX = 5;

/** 2027-01-02 (rule 77): both as the Admin had set them when the case was paid. */
export function photoLimits(d: Pick<AssessmentDetails, 'evidencePhotoLimits'> | null | undefined): { listed: number; free: number } {
  const of = (v: number | null | undefined, standard: number) => (Number.isInteger(v) && v! >= 1 ? v! : standard);
  return { listed: of(d?.evidencePhotoLimits?.listed, MAX_EVIDENCE_PHOTOS), free: of(d?.evidencePhotoLimits?.free, FREE_PHOTOS_MAX) };
}

export const listedOf = (q: RequirementDetails): ListedEvidence[] => (q.listedEvidences ?? []).filter(Boolean);

/** Rule 63: evidences are listed and none of them is needed for a Yes. */
export const optionalOnly = (listed: readonly ListedEvidence[]) => listed.length > 0 && listed.every(e => e.optional === true);

/** The site's earlier answers (a photo is kept only when it is still among the requirement's photos). */
export function initialChecks(q: RequirementDetails, photos: readonly PhotoInformation[]): EvidenceCheck[] {
  const kept = new Set(photos.map(p => p.photoId));
  return listedOf(q).map(e => {
    const earlier = q.evidenceChecks?.find(c => c.id === e.id);
    const available = (earlier?.available ?? e.available ?? null) as EvidenceCheck['available'];
    const ids = earlier?.photoIds ?? e.photoIds ?? [];
    return { id: e.id, available: available === 'Yes' || available === 'No' ? available : null, photoIds: ids.filter(id => kept.has(id)) };
  });
}

/** The option codes of the checkpoints answered Yes. */
function yesCheckpoints(options: readonly (Option | null)[], answers: readonly CheckpointAnswer[]): string[] {
  return answers
    .filter(a => a.answer === 'Yes')
    .map(a => options.find(o => o?.id === a.id)?.code?.trim() ?? '')
    .filter(c => c !== '');
}

/** The first problem, as the server words it (Admin → Texts), or null. */
export function listedProblem(
  q: RequirementDetails,
  checks: readonly EvidenceCheck[],
  photos: readonly PhotoInformation[],
  answers: readonly CheckpointAnswer[],
  conformance: string | null,
  t: T = standardText,
  max = MAX_EVIDENCE_PHOTOS,
): string | null {
  const photoIds = new Set(photos.map(p => p.photoId));
  const yes = yesCheckpoints(q.options ?? [], answers);
  for (const e of listedOf(q)) {
    const c = checks.find(x => x.id === e.id);
    // 2026-12-30 (rule 63): an optional evidence need not be answered and never holds a Yes back.
    if (e.optional && c?.available !== 'Yes') continue;
    if (!c?.available) return t('listedEvidence.problem.answer', { Evidence: e.name });
    if (c.available === 'Yes') {
      if (c.photoIds.length === 0 || c.photoIds.some(id => !photoIds.has(id))) return t('listedEvidence.problem.photo', { Evidence: e.name });
      if (c.photoIds.length > max) return t('listedEvidence.problem.tooMany', { Evidence: e.name, Max: max });
      continue;
    }
    if (e.checkpoint && yes.includes(e.checkpoint.trim())) return t('listedEvidence.problem.checkpoint', { Checkpoint: e.checkpoint, Evidence: e.name });
    if (conformance === 'Yes') return t('listedEvidence.problem.conformance', { Evidence: e.name });
  }
  return null;
}

// ------------------------------------------------------------------ 2026-12-14: each evidence on its own checkpoint

/** Words that say nothing about which checkpoint an evidence belongs to (as the server's EvidenceCheckpointMatch). */
const IGNORED = new Set(
  ('the and for with are was were has have had from that this these those its their all any each per into onto upon not but also being been which ' +
    'who whom where when there here unit msme photo photos copy copies document documents evidence evidences record records available maintained ' +
    'proof details list shall should must will may can').split(' '),
);

/** The meaningful words of a text, lower case, a plural "s" taken off. */
export function words(text: string | null | undefined): Set<string> {
  const out = new Set<string>();
  for (let w of (text ?? '').toLowerCase().match(/[a-z0-9]+/g) ?? []) {
    if (w.length < 3 || IGNORED.has(w) || /^\d+$/.test(w)) continue;
    if (w.length > 3 && w.endsWith('s') && !w.endsWith('ss')) w = w.slice(0, -1);
    if (!IGNORED.has(w)) out.add(w);
  }
  return out;
}

const sameText = (a: string | null | undefined, b: string | null | undefined) => {
  const norm = (s: string | null | undefined) => (s ?? '').toLowerCase().replace(/[^a-z0-9]+/g, ' ').trim();
  return norm(a) !== '' && norm(a) === norm(b);
};

/**
 * 2026-12-14 (approved, option A; the product owner: "each evidence should be listed for respective checkpoint"): the checkpoint
 * of each listed evidence. The one its code names (the questionnaire's, or the one the server matched); else one with the same
 * wording; else the checkpoint sharing the most words with its name; else the checkpoint at its place among the untied evidences
 * (the first to checkpoint 1, ..., the rest to the last). Never all on the last checkpoint, as before.
 */
export function evidenceCheckpoints(options: readonly Option[], listed: readonly ListedEvidence[]): Map<number, Option> {
  const out = new Map<number, Option>();
  if (options.length === 0) return out;
  const optionWords = options.map(o => words(o.label));
  let untied = 0;
  for (const e of listed) {
    const code = (e.checkpoint ?? '').trim();
    const byCode = code ? options.find(o => (o.code ?? '').trim() === code) : undefined;
    if (byCode) {
      out.set(e.id, byCode);
      continue;
    }
    const byText = options.find(o => sameText(o.label, e.name));
    if (byText) {
      out.set(e.id, byText);
      continue;
    }
    const mine = words(e.name);
    let best = -1;
    let bestScore = 0;
    optionWords.forEach((w, k) => {
      const score = [...w].filter(x => mine.has(x)).length;
      if (score > bestScore) [best, bestScore] = [k, score];
    });
    out.set(e.id, options[best >= 0 ? best : Math.min(untied, options.length - 1)]!);
    untied++;
  }
  return out;
}

/** The checks as SA/SubmitParameter takes them. */
export const checksForRequest = (checks: readonly EvidenceCheck[]) =>
  checks.map(c => ({ id: c.id, available: c.available, photoIds: c.available === 'Yes' ? c.photoIds : [] }));

// ------------------------------------------------------------------ 2026-12-04: answered on the server before

/**
 * A requirement answered on the server earlier (another phone, Clear data, a reinstall) and not touched on this phone: every
 * checkpoint has the server's site answer and the phone keeps none of its own. SA/Login sends no conformance for it, so
 * without this the checklist showed it decided while its Submit stayed disabled.
 */
export function serverDecided(q: RequirementDetails): boolean {
  if (!hasCheckpoints(q) || (q.checkpointAnswers ?? []).length > 0 || q.reviewNeeded) return false;
  return checkpointOptions(q).every(o => !!o.checkpoint?.siteAnswer);
}

/** Such a requirement as Submit sends it: the server's answers and conformance, its evidence answers and their photo links. */
export function adoptServerAnswers(q: RequirementDetails): RequirementDetails {
  const answers = initialAnswers(q);
  const checks: EvidenceCheck[] = listedOf(q).map(e => {
    const ids = e.photoIds ?? [];
    const available = e.available === 'Yes' && ids.length > 0 ? 'Yes' : e.available === 'No' ? 'No' : null;
    return { id: e.id, available, photoIds: available === 'Yes' ? ids : [] };
  });
  const kept = new Set((q.addedEvidences ?? []).map(p => p?.photoId));
  // The photos are already on the server: only their ids are linked again.
  const links: PhotoInformation[] = checks
    .flatMap(c => c.photoIds)
    .filter(id => !kept.has(id))
    .map(photoId => ({ photoId, photo: null, type: EVIDENCE_ADDED }));
  return {
    ...q,
    checkpointAnswers: answers,
    conformance: conformanceOf(answers),
    evidenceChecks: checksForRequest(checks),
    addedEvidences: [...(q.addedEvidences ?? []).filter((p): p is PhotoInformation => !!p), ...links],
  };
}

// ------------------------------------------------------------------ comments as bullets

const BULLET = '• ';

/** The comment's points: one per line, without their bullet (a free-text comment of an older version is one point). */
export const bulletsOf = (comment: string | null | undefined): string[] =>
  (comment ?? '')
    .split('\n')
    .map(l => l.replace(/^\s*[•\-*]\s*/, '').trim())
    .filter(l => l !== '');

/** The comment kept and sent: "• point" lines. */
export const bulletText = (points: readonly string[]) => points.map(p => BULLET + p.trim()).join('\n');
