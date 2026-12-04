import { isNetworkError, isSuccess, isTransientFailure, type HandlerResult, type SyncJob } from '@zed/shared';
import type { SaApp } from '../app/SaApp';
import { appText } from '../content/texts';
import { isTrainingValid, normalizeDetails } from '../models';
import { submitAttendance, submitTraining, syncOpenMeeting, trainingSubmitted } from '../flows/submissions';

/** The consultant signed in on the phone (the redesign's sign-in, or the case opened by the legacy login). */
export const consultantOf = (app: SaApp): string => app.assessor?.assessorId ?? app.saId;

/**
 * 2026-12-04 (audit H6): the consultant and unit a job belongs to. Jobs queued since carry them in their payload; an
 * older job's user is SA ID + ZED ID: the open case's, or the signed-in consultant's other case.
 */
export function jobCase(app: SaApp, job: SyncJob): { saId: string; zedId: string } | null {
  const saId = typeof job.payload.saId === 'string' ? job.payload.saId : null;
  const zedId = typeof job.payload.zedId === 'string' ? job.payload.zedId : null;
  if (saId && zedId) return { saId, zedId };
  if (app.saId && job.userId === app.userId) return { saId: app.saId, zedId: app.zedId };
  const consultant = consultantOf(app);
  if (consultant && job.userId.startsWith(consultant) && job.userId.length > consultant.length) return { saId: consultant, zedId: job.userId.slice(consultant.length) };
  return null;
}

/** A failure message that is not a refusal of the data: retried with back-off by the queue (audit H2). */
const transientText = (app: SaApp, error: string) =>
  isTransientFailure(error) ||
  /^HTTP (5\d\d|408|429)\b/.test(error) ||
  error === appText(app.texts, 'messages.failedToSubmit') ||
  error === appText(app.texts, 'messages.unknownError') ||
  error === 'Empty response' ||
  error === 'Invalid response from server';

/**
 * New: what the consultant saved while offline is sent when the connection returns. The legacy app kept the opening
 * meeting in its database (sent from "Sync Data", still there), kept offline attendance entries without any way to
 * send them, and kept the training details until the consultant opened the screen again online; the queue sends them
 * on its own. The milestone sections and the closing meeting stay on their screens' buttons as before: sending them on
 * their own would end steps the consultant may still be working on.
 *
 * 2026-12-04 (audit H6): each job runs on its own case, whichever case is open (or none): the case's stored row is read
 * and written through {@link SaApp.forCase}. A job that cannot run now (another consultant's, signed out) waits; it never
 * fails for that. (H2) a refusal without a message of its own, or an HTTP 5xx, is retried with back-off.
 */
export function registerHandlers(app: SaApp) {
  const failedToSubmit = () => appText(app.texts, 'messages.failedToSubmit');
  const refusal = (r: { errorMessage?: string | null } | null): HandlerResult =>
    r?.errorMessage?.trim() ? { ok: false, error: r.errorMessage, transient: transientText(app, r.errorMessage) } : { ok: false, error: failedToSubmit(), transient: true };
  const waiting = (): HandlerResult => ({ ok: false, error: '', waiting: true });

  /** The case the job runs on; `waiting` when it cannot run now; `gone` when the case is no longer on the phone. */
  const caseFor = async (job: SyncJob): Promise<SaApp | 'waiting' | 'gone'> => {
    const ids = jobCase(app, job);
    if (!ids || ids.saId !== consultantOf(app) || ids.saId + ids.zedId !== job.userId) return 'waiting';
    if (app.details && app.userId === job.userId) return app;
    const stored = await app.store.load(job.userId);
    return stored ? app.forCase(ids.saId, ids.zedId, normalizeDetails(stored)) : 'gone';
  };

  app.queue.register('openMeeting', async job => {
    const c = await caseFor(job);
    if (c === 'waiting') return waiting();
    if (c === 'gone') return { ok: true };
    const r = await syncOpenMeeting(c);
    return isSuccess(r) ? { ok: true } : refusal(r);
  });

  app.queue.register('attendance', async job => {
    const c = await caseFor(job);
    if (c === 'waiting') return waiting();
    if (c === 'gone') return { ok: true };
    const entry = c.details!.attendanceData?.attendanceList.find(a => a.time === job.payload.time && a.attendanceType === job.payload.type);
    if (!entry || entry.isSubmitted) return { ok: true };
    const r = await submitAttendance(c, entry);
    await c.update();
    return isSuccess(r) ? { ok: true } : refusal(r);
  });

  app.queue.register('training', async job => {
    const c = await caseFor(job);
    if (c === 'waiting') return waiting();
    if (c === 'gone') return { ok: true };
    const handholding = job.payload.handholding === true;
    const d = c.details!;
    const info = handholding ? d.handholdingTraining : d.zedTrainingInfo;
    if (!info || info.status === 'SUBMITTED' || !isTrainingValid(info)) return { ok: true };
    const { response, error } = await submitTraining(c, info, handholding);
    // No answer (failureMessage's `flow.noNetwork`): retried later as a network failure.
    if (error && error === appText(app.texts, 'flow.noNetwork')) throw Object.assign(new Error(error), { name: 'NetworkError' });
    if (!response) return { ok: false, error: error ?? failedToSubmit(), transient: transientText(app, error ?? '') };
    if (!isSuccess(response)) return refusal(response);
    await trainingSubmitted(c, info);
    return { ok: true };
  });
}

/**
 * Sends what is pending for the signed-in consultant: every case's jobs, not only the open case's (on reconnect,
 * foreground, timer). `retryFailed`: the failed ones are tried again too (Sync Now).
 */
export async function syncNow(app: SaApp, options: { retryFailed?: boolean; force?: boolean } = {}) {
  const consultant = consultantOf(app);
  if (!consultant || (!app.assessor && !app.details)) return null;
  try {
    return await app.queue.run({ filter: job => jobCase(app, job)?.saId === consultant, retryFailed: options.retryFailed, force: options.force });
  } catch (e) {
    if (isNetworkError(e)) return null;
    throw e;
  }
}
