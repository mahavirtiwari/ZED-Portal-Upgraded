import { checkpointOptions, conformanceOf, hasCheckpoints, initialAnswers, standardText } from './checkpoints';
import type { T } from './content/texts';
import { EVIDENCE_ADDED, type CheckpointAnswer, type ListedEvidence, type Option, type PhotoInformation, type RequirementDetails } from './models';

/**
 * V4 (redesign; server SiteEvidenceChecks): the evidences the Admin lists for a requirement are each answered at the site,
 * Yes (available, with 1 to 3 photos, taken or picked from the site tour) or No. A No keeps the requirement from
 * conforming: the checkpoint the evidence belongs to cannot be Yes, and an evidence of no checkpoint (or of a requirement
 * without checkpoints) makes its conformance No. A requirement without listed evidences keeps the free evidence photos
 * ("Add evidence").
 */
export type EvidenceCheck = { id: number; available: 'Yes' | 'No' | null; photoIds: string[] };

export const MAX_EVIDENCE_PHOTOS = 3;

export const listedOf = (q: RequirementDetails): ListedEvidence[] => (q.listedEvidences ?? []).filter(Boolean);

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
): string | null {
  const photoIds = new Set(photos.map(p => p.photoId));
  const yes = yesCheckpoints(q.options ?? [], answers);
  for (const e of listedOf(q)) {
    const c = checks.find(x => x.id === e.id);
    if (!c?.available) return t('listedEvidence.problem.answer', { Evidence: e.name });
    if (c.available === 'Yes') {
      if (c.photoIds.length === 0 || c.photoIds.some(id => !photoIds.has(id))) return t('listedEvidence.problem.photo', { Evidence: e.name });
      if (c.photoIds.length > MAX_EVIDENCE_PHOTOS) return t('listedEvidence.problem.tooMany', { Evidence: e.name, Max: MAX_EVIDENCE_PHOTOS });
      continue;
    }
    if (e.checkpoint && yes.includes(e.checkpoint.trim())) return t('listedEvidence.problem.checkpoint', { Checkpoint: e.checkpoint, Evidence: e.name });
    if (conformance === 'Yes') return t('listedEvidence.problem.conformance', { Evidence: e.name });
  }
  return null;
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
