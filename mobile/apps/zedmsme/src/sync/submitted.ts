/**
 * 2026-12-30 (the user, rule 45: "nothing should be on mobile after submission"): once the application is submitted, its basic
 * information, documents and photos are on the web portal, so the phone's copies and anything of them still waiting to be sent are
 * removed; the same for the replies to an NC once it is closed. What is filled in without a network before the Final Submit stays
 * until it is sent, and the replies to an open NC stay until the NC is closed.
 */
import { removePhoto, type PhotoData } from '@zed/shared';
import type { MsmeApp } from '../app/MsmeApp';
import { allLevelCodes, certificationDetailsOf, evidencesOf, Status, type CertificationDetails, type CertificationType } from '../models';

/** The start of the server's refusal of what arrives after the Final Submit (MsmeController.AlreadySubmitted). */
export const ALREADY_SUBMITTED = 'Your application is already submitted.';

export const isAlreadySubmitted = (message: string | null | undefined): boolean => !!message?.includes(ALREADY_SUBMITTED);

const DOCUMENT_JOBS = ['basicInfo', 'evidence'];
const ROUNDS = [
  ['nc1Status', 'ncOneDetails'],
  ['nc2Status', 'ncTwoDetails'],
  ['nc3Status', 'ncThreeDetails'],
  ['nc4Status', 'ncFourDetails'],
  ['nc5Status', 'ncFiveDetails'],
] as const;

/** Every photo kept anywhere in the value, by its id. */
function photosIn(value: unknown, out = new Map<string, PhotoData>()): Map<string, PhotoData> {
  if (!value || typeof value !== 'object') return out;
  const p = value as Partial<PhotoData>;
  if (typeof p.photoId === 'string' && p.photoId) out.set(p.photoId, p as PhotoData);
  for (const v of Object.values(value)) photosIn(v, out);
  return out;
}

/** The level's submitted work leaves the stored data; the parameters stay, as the level's page needs them. */
function clearDocuments(c: CertificationDetails, removed: unknown[]): boolean {
  const kept = evidencesOf(c).filter(e => (e.photos?.length ?? 0) > 0 || e.status === Status.COMPLETED);
  if (c.basicInformation == null && c.facilitatorAssistanceData == null && kept.length === 0) return false;
  removed.push(c.basicInformation, c.facilitatorAssistanceData, kept.map(e => e.photos));
  c.basicInformation = null;
  c.facilitatorAssistanceData = null;
  for (const e of kept) {
    e.photos = [];
    if (e.status !== Status.SUBMITTED) e.status = Status.TO_START;
  }
  return true;
}

/** The replies of every NC round that is not open any more. */
function clearClosedNcs(c: CertificationDetails, removed: unknown[]): boolean {
  const open = ROUNDS.find(([status]) => c[status] === 1);
  let changed = false;
  for (const [status, details] of ROUNDS)
    if (c[status] !== 1 && c[details]) {
      removed.push(c[details]);
      c[details] = null;
      changed = true;
    }
  // The active replies are of the round last opened (setNcDetails keeps both): with a round open they go only when that was a
  // round closed just now and the open one was not opened yet.
  if (c.activeNcDetails && (!open || (changed && !c[open[1]]))) {
    removed.push(c.activeNcDetails);
    c.activeNcDetails = null;
    changed = true;
  }
  return changed;
}

/** The NC was closed from this phone: its round counts as answered at once, so its replies are removed with the next clean-up. */
export function markNcAnswered(c: CertificationDetails): void {
  for (const [status] of ROUNDS) if (c[status] === 1) c[status] = 2;
}

/** Removes what is on the web portal already, for every level of the signed-in unit. Safe to call at any time. */
export async function clearSubmitted(app: MsmeApp): Promise<void> {
  const user = app.loginId;
  const details = app.user?.MsmeDetails;
  if (!user || !details) return;
  const removed: unknown[] = [];
  let changed = false;
  const documentsOf = new Set<CertificationType>();
  const ncOf = new Set<string>();
  for (const surveillance of [false, true]) {
    const status = surveillance ? details.msmeSurveillanceStatus : details.msmeStatus;
    if (!status) continue;
    for (const type of allLevelCodes(status)) {
      const c = certificationDetailsOf(status, type);
      if (!c) continue;
      if (!surveillance && (c.finalSubmitDone || c.status >= 2)) {
        documentsOf.add(type);
        changed = clearDocuments(c, removed) || changed;
      }
      changed = clearClosedNcs(c, removed) || changed;
      if (!c.activeNcDetails) ncOf.add(`${type}:${surveillance}`);
    }
  }
  for (const job of await app.queue.list(user)) {
    const p = job.payload as { cert: CertificationType; surveillance?: boolean };
    if (DOCUMENT_JOBS.includes(job.kind) ? documentsOf.has(p.cert) : job.kind.startsWith('nc') && ncOf.has(`${p.cert}:${!!p.surveillance}`)) await app.queue.remove(job.key);
  }
  if (!changed) return;
  // The data first: a photo is deleted only when nothing kept on the phone uses it.
  await app.persist();
  const used = photosIn(app.user);
  for (const [id, photo] of photosIn(removed))
    if (!used.has(id)) {
      const stored = await app.photos.get(id).catch(() => null);
      await removePhoto(app.photos, { ...photo, photoPath: stored?.photoPath ?? photo.photoPath }).catch(() => undefined);
    }
}

/** The server says the level is submitted (from another phone): it counts as submitted here too, and its copies are removed. */
export async function submittedElsewhere(app: MsmeApp, type: CertificationType): Promise<void> {
  const c = certificationDetailsOf(app.user?.MsmeDetails?.msmeStatus, type);
  if (c) c.finalSubmitDone = true;
  await app.persist();
  await clearSubmitted(app);
}
