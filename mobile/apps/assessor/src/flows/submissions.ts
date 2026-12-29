import {
  ApiError,
  basicInfoForSubmit,
  errorResponse,
  isNetworkError,
  photosInAnswers,
  isSuccess,
  removePhoto,
  zedDevice,
  type BaseServiceResponse,
  type PhotoData,
} from '@zed/shared';
import type { SaApp } from '../app/SaApp';
import { timeOf } from '../attendance';
import { textsOf } from '../content/texts';
import { PREFS } from '../db/stores';
import {
  EVIDENCE_ADDED,
  isSaBasicInfoSubmitted,
  Status,
  type AllottedParameters,
  type Attendance,
  type BaseServiceRequest,
  type BasicInformation,
  type ParametersDetails,
  type Participant,
  type PhotoInformation,
  type ServiceResponse,
  type SubmitAssessmentRequest,
  type SubmitSelfieImageRequest,
} from '../models';
import { decodeTourComment, sectionsOf, tourList, withSection } from '../siteTour';

export function baseRequest(app: SaApp): BaseServiceRequest {
  return { saId: app.saId, zedId: app.zedId, certificationType: app.certificationType };
}

export function newAssessmentRequest(app: SaApp): SubmitAssessmentRequest {
  return { ...baseRequest(app), userType: 0 };
}

/** Keys of the sync queue jobs (one per kind and assessment). */
export const jobKey = (app: SaApp, kind: string, id = '') => `${app.userId}:${kind}${id ? ':' + id : ''}`;

// ------------------------------------------------------------------ Opening meeting draft (between its two screens)

export function setMeetingDraft(app: SaApp, request: SubmitAssessmentRequest) {
  app.prefs.set(PREFS.meetingDraft, PREFS.meetingDraftKey, JSON.stringify(request, (_k, v) => (v === null ? undefined : v)));
}

export function meetingDraft(app: SaApp): SubmitAssessmentRequest | null {
  const s = app.prefs.get(PREFS.meetingDraft, PREFS.meetingDraftKey);
  if (!s) return null;
  try {
    return JSON.parse(s) as SubmitAssessmentRequest;
  } catch {
    return null;
  }
}

/**
 * 2026-12-02 (07: Site Photos is its own step): the two site exterior photos kept in the opening meeting's draft for this case
 * (they go up with the opening meeting's request, as before), else none.
 */
export function draftSitePhotos(app: SaApp) {
  const d = meetingDraft(app);
  if (!d || d.saId !== app.saId || d.zedId !== app.zedId) return [];
  return (d.assessmentPhotos ?? []).filter(p => p && !!p.photo);
}

/** The Site Photos step is done: both photos are in the draft, or the opening meeting is submitted. */
export const sitePhotosDone = (app: SaApp) => !!app.details?.isOpenMeetingSubmitted || draftSitePhotos(app).length >= 2;

export function clearMeetingDraft(app: SaApp) {
  app.prefs.remove(PREFS.meetingDraft, PREFS.meetingDraftKey);
}

// ------------------------------------------------------------------ Allocation

export function submitAllocation(app: SaApp, allocatedParameters: ParametersDetails[]) {
  return app.api.submitAllocation({ ...baseRequest(app), allocatedParameters });
}

// ------------------------------------------------------------------ Opening meeting

/** MeetingDataCollectionActivity.handleOpenMeetingResponse: kept on success. */
export async function openMeetingSubmitted(app: SaApp, participants: Participant[]) {
  const d = app.details!;
  d.openMeetingParticipants = participants;
  d.isOpenMeetingSubmitted = true;
  await app.update();
  clearMeetingDraft(app);
}

/** submitData offline: OpenMeetingData column, marked submitted (sent later from Sync Assessment, and by the queue). */
export async function saveOpenMeetingOffline(app: SaApp, request: SubmitAssessmentRequest, participants: Participant[]): Promise<boolean> {
  const saved = await app.store.saveMeeting(app.userId, request, true);
  if (saved) {
    await openMeetingSubmitted(app, participants);
    await queueOpenMeeting(app);
  }
  return saved;
}

export function queueOpenMeeting(app: SaApp) {
  return app.queue.enqueue({ kind: 'openMeeting', key: jobKey(app, 'openMeeting'), group: `sa:${app.userId}`, userId: app.userId, label: 'Opening Meeting' });
}

/** Sync Assessment "Opening Meeting": sends the saved request; on success the column is cleared. */
export async function syncOpenMeeting(app: SaApp): Promise<ServiceResponse | null> {
  // 2026-12-25: the unit's own host, also when the unit is closed meanwhile (closeAssessment goes back to the main host).
  const api = app.api;
  const request = await app.store.meeting(app.userId, true);
  if (!request) return { status: '1' };
  const r = await api.submitStartAssessment(request);
  if (isSuccess(r)) {
    await app.store.clearMeeting(app.userId, true);
    await app.queue.remove(jobKey(app, 'openMeeting'));
  }
  return r;
}

// ------------------------------------------------------------------ Selfie

export async function selfieSubmitted(app: SaApp) {
  app.details!.isSelfieSubmitted = true;
  await app.update();
}

export async function saveSelfieOffline(app: SaApp, request: SubmitSelfieImageRequest): Promise<boolean> {
  const saved = await app.store.saveSelfie(app.userId, request);
  if (saved) {
    await selfieSubmitted(app);
    await app.queue.enqueue({ kind: 'selfie', key: jobKey(app, 'selfie'), group: `sa:${app.userId}`, userId: app.userId, label: 'Selfie on Site' });
  }
  return saved;
}

/** Sync Assessment "Selfie on Site": allowed for an assessor, or once the opening meeting is sent and submitted. */
export async function selfieSyncAllowed(app: SaApp): Promise<boolean> {
  const d = app.details!;
  return d.userType === 2 || ((await app.store.meeting(app.userId, true)) == null && d.isOpenMeetingSubmitted);
}

export async function syncSelfie(app: SaApp): Promise<ServiceResponse | null> {
  const api = app.api;
  const request = await app.store.selfie(app.userId);
  if (!request) return { status: '1' };
  const r = await api.submitSelfie(request);
  if (isSuccess(r)) {
    await app.store.clearSelfie(app.userId);
    await app.queue.remove(jobKey(app, 'selfie'));
  }
  return r;
}

// ------------------------------------------------------------------ Site tour

/**
 * SubmitParametersActivity.submitSitetourData: chunks of 3, stopping at the first refusal. 2026-11-28: every chunk carries
 * the whole tour (`siteTour`: each photo's id and section), so the server can refuse a tour short of a section at once.
 */
export async function submitSiteTour(app: SaApp, photos: PhotoInformation[]): Promise<ServiceResponse | null> {
  let response: ServiceResponse | null = null;
  const sections = sectionsOf(app.details);
  const siteTour = tourList(photos, sections);
  for (let i = 0; i < photos.length; i += 3) {
    response = await app.api.submitSiteTour({ ...baseRequest(app), siteTourPhotos: photos.slice(i, i + 3).map(p => withSection(p, sections)), siteTour });
    if (!isSuccess(response)) break;
  }
  if (isSuccess(response)) addUploaded(app, photos);
  return response;
}

/**
 * 2026-11-15: the sent photos join their sections' uploaded counts, so the closing meeting's check (tourCounts) sees them
 * without re-opening the unit (the counts were those of opening the assessment). Only once every photo is sent: after a
 * refusal the photos stay on the phone and are counted there.
 */
function addUploaded(app: SaApp, photos: PhotoInformation[]) {
  const d = app.details;
  if (!d || !photos.length) return;
  // The server's sections only (2026-12-18: the app keeps none of its own).
  const list = d.siteTourSections;
  if (!list?.length) return;
  const sections = sectionsOf(d);
  for (const p of photos) {
    const { section } = decodeTourComment(sections, p.comment);
    const info = section ? list.find(s => (s.id ?? s.title ?? '') === section) : undefined;
    if (info) info.uploaded = Number(info.uploaded ?? 0) + 1;
  }
}

export async function siteTourSubmitted(app: SaApp) {
  const d = app.details!;
  d.isSiteTourSubmitted = true;
  const zedId = d.companyProfile?.zedId ?? '';
  // SiteTourStatusHelper: only set when it was already set (as the legacy code did).
  if (app.prefs.get(PREFS.siteTourStatus, zedId) === 'true') app.prefs.setBoolean(PREFS.siteTourStatus, zedId, true);
  await app.update();
}

// ------------------------------------------------------------------ Parameters

/** checkQuestionsData: every requirement has a conformance. */
export function checkQuestionsData(p: AllottedParameters | null | undefined): boolean {
  if (!p?.requirements?.length) return false;
  return p.requirements.every(q => (q.conformance ?? '').trim() !== '');
}

/** ModelUtils.getAddedEvidences: the parameter's added evidences that are still on the phone. */
export async function addedEvidencesOf(app: SaApp, p: AllottedParameters): Promise<PhotoInformation[]> {
  const out: PhotoInformation[] = [];
  for (const r of p.requirements ?? []) {
    for (const e of r.addedEvidences ?? []) {
      if (e?.type === EVIDENCE_ADDED) {
        const stored = await app.store.evidence(app.userId, e.evidenceId);
        if (stored) out.push(stored);
      }
    }
  }
  return out;
}

/**
 * handleEvidencesSubmission: ALL added evidences of the assessment, two per SubmitEvidences request; each sent
 * evidence is deleted from the phone. Returns null when all were sent, else the refusal.
 */
export async function submitAddedEvidences(app: SaApp, onDeleteFailed?: () => void): Promise<ServiceResponse | null> {
  const evidences = await app.store.evidencesOfType(app.userId, EVIDENCE_ADDED);
  for (let i = 0; i < evidences.length; i += 2) {
    const photos = evidences.slice(i, i + 2);
    const r = await app.api.submitEvidences({ ...newAssessmentRequest(app), userType: app.details!.userType, addedEvidences: photos });
    if (!isSuccess(r)) return r ?? errorResponse(null);
    for (const p of photos) if (!(await app.store.deleteEvidence(app.userId, p.evidenceId))) onDeleteFailed?.();
  }
  return null;
}

/** submitParameter's background part: the evidences first (when the parameter has any), then SubmitParameter. */
export async function submitParameter(app: SaApp, p: AllottedParameters, onDeleteFailed?: () => void): Promise<ServiceResponse | null> {
  const added = await addedEvidencesOf(app, p);
  if (added.length > 0) {
    const refused = await submitAddedEvidences(app, onDeleteFailed);
    if (refused) return refused;
  }
  return app.api.submitParameter({ ...baseRequest(app), allottedParameterObj: p });
}

// ------------------------------------------------------------------ Closing meeting / final comments

/** FinalCommentsActivity.saveCloseMeetingData */
export async function saveCloseMeeting(app: SaApp, request: SubmitAssessmentRequest): Promise<boolean> {
  request.addedEvidences = null;
  const saved = await app.store.saveMeeting(app.userId, request, false);
  if (saved) {
    app.details!.isCloseMeetingSubmitted = true;
    await app.update();
  }
  return saved;
}

export function submitEndAssessment(app: SaApp, request: SubmitAssessmentRequest) {
  return app.api.submitEndAssessment(request);
}

// ------------------------------------------------------------------ Basic information

/**
 * 2026-12-15 (the user: the product description PDF "I am not able to open"): a picked PDF keeps no base64 in the photo table, so
 * SubmitBasicInfoPhotos got it empty and stored nothing. Its file is read here and sent as the photos are; the message when the file
 * cannot be read.
 */
export async function withFileContent(photos: PhotoData[], missing: string): Promise<PhotoData[]> {
  const out: PhotoData[] = [];
  for (const p of photos) {
    if (!p.isPdf || p.photo || !p.photoPath) {
      out.push(p);
      continue;
    }
    let base64: string | null = null;
    try {
      base64 = (await zedDevice().readFileBase64(p.photoPath)) || null;
    } catch {
      base64 = null;
    }
    if (!base64) throw new Error(missing);
    out.push({ ...p, photo: base64 });
  }
  return out;
}

/**
 * BasicInfoViewModel.handleDataSubmission: SubmitBasicInformation, then each product's photos, one per
 * SubmitBasicInfoPhotos request. Answers the last response, or the first refusal / missing photo.
 * New: `customFields` and `formVersion` (Admin forms) travel next to the basic information.
 */
export async function submitBasicInformation(app: SaApp, info: BasicInformation): Promise<BaseServiceResponse> {
  const t = textsOf(app.texts);
  const unknownError = t('messages.unknownError');
  const { basicInformation, form } = basicInfoForSubmit(info);
  let response: BaseServiceResponse;
  try {
    response = await app.api.submitBasicInfo({ ...baseRequest(app), basicInformation }, form && { ...form, productWise: info.productWise === true });
  } catch (e) {
    return errorResponse(isNetworkError(e) ? e.message : (e as Error).message || unknownError);
  }
  if (!isSuccess(response)) return response;
  for (const product of basicInformation.productDetailsList) {
    const productPhotos = [product.productPhoto, product.productDescriptionPhoto].filter((p): p is PhotoData => p != null);
    let filled: PhotoData[];
    const missing = t('flow.basicInfo.productPhotosMissing', { Product: String(product.productName) });
    try {
      filled = await withFileContent(await app.photos.fill(productPhotos, missing), missing);
    } catch (e) {
      return errorResponse((e as Error).message);
    }
    for (const photo of filled) {
      try {
        response = await app.api.submitBasicInfoPhotos({ ...baseRequest(app), photos: [photo] });
      } catch (e) {
        return errorResponse((e as Error).message || unknownError);
      }
      // 2026-12-25: a refused photo stops here, so the basic information is not marked sent without it.
      if (!isSuccess(response)) return response ?? errorResponse(unknownError);
    }
  }
  // 2026-11-16: the photos of the Admin's repeating entries, one per request as the product photos.
  const rowPhotos = photosInAnswers<PhotoData>(info.customAnswers);
  if (rowPhotos.length) {
    let filled: PhotoData[];
    try {
      filled = await withFileContent(await app.photos.fill(rowPhotos, t('flow.basicInfo.entryPhotosMissing')), t('flow.basicInfo.entryPhotosMissing'));
    } catch (e) {
      return errorResponse((e as Error).message);
    }
    for (const photo of filled) {
      try {
        response = await app.api.submitBasicInfoPhotos({ ...baseRequest(app), photos: [photo] });
      } catch (e) {
        return errorResponse((e as Error).message || unknownError);
      }
      // 2026-12-25: a refused photo stops here, so the basic information is not marked sent without it.
      if (!isSuccess(response)) return response ?? errorResponse(unknownError);
    }
  }
  return response;
}

/** The observers of BasicInformationActivity / SubmitParameters / FinalComments on success. */
export async function basicInfoSubmitted(app: SaApp) {
  const d = app.details!;
  if (d.saBasicInformation) d.saBasicInformation.status = Status.SUBMITTED;
  d.isBasicInfoSubmitted = true;
  app.prefs.setBoolean(PREFS.siteTourStatus, 'BasicInfo', true);
  await app.update();
}

export const needsBasicInfoFirst = (app: SaApp) => app.details!.userType === 1 && !isSaBasicInfoSubmitted(app.details!);

// ------------------------------------------------------------------ Attendance

/**
 * AttendanceViewModel.submitAttendanceData. The legacy marked the entry synced on any HTTP answer, also a refusal;
 * here only on success, so a refused entry stays pending.
 */
export async function submitAttendance(app: SaApp, a: Attendance): Promise<BaseServiceResponse> {
  const r = await app.api.submitAttendance(a, app.saId, app.zedId, app.certificationType);
  if (isSuccess(r)) {
    a.isSubmitted = true;
    // 2026-12-14: the head-turned second selfie was only for the server's liveness check.
    if (a.turned) {
      await removePhoto(app.photos, a.turned).catch(() => undefined);
      a.turned = null;
    }
    await app.queue.remove(jobKey(app, 'attendance', a.time));
  }
  return r;
}

export function queueAttendance(app: SaApp, a: Attendance) {
  return app.queue.enqueue({
    kind: 'attendance',
    key: jobKey(app, 'attendance', a.time),
    group: `att:${app.userId}`,
    userId: app.userId,
    label: `Attendance ${a.attendanceType === 'LOGIN' ? 'Punch In' : 'Punch Out'}`,
    payload: { time: a.time, type: a.attendanceType },
  });
}

/** Why one punch is not taken: the server refused it, or its selfie is no longer on the phone. */
export type RefusedPunch = { punch: Attendance; reason: string };

/** {@link sendPendingPunches}: `blocked` = the closing waits (the text for the assessor); `refused` = the assessor decides. */
export type PunchesSent = { blocked: string | null; refused: RefusedPunch[] };

/** The server's own answer against the request itself: not a gateway, a time-out or a lapsed sign-in (those are tried again). */
const refusedByHttp = (e: unknown): boolean => {
  const status = e instanceof ApiError ? e.status : null; // none on a NetworkError
  return status != null && status >= 400 && status <= 500 && ![401, 408, 429].includes(status);
};

const fileGone = (p: PhotoData | null | undefined): boolean => {
  if (!p) return false;
  if (!p.photoPath) return true;
  try {
    return !zedDevice().fileExists(p.photoPath);
  } catch {
    return false;
  }
};

/**
 * 2026-12-25: the punches still on the phone are sent before the assessment is closed (the closing removes the assessment from
 * the phone). No answer, or status "2" (update the app): the closing waits and that punch stays queued. A punch the server
 * refused, or without its selfie file, is listed and the others still go: the assessor may close without it
 * ({@link leaveOutPunches}), so an assessment can always be closed.
 */
export async function sendPendingPunches(app: SaApp): Promise<PunchesSent> {
  const t = textsOf(app.texts);
  const refused: RefusedPunch[] = [];
  const waiting = (app.details?.attendanceData?.attendanceList ?? []).filter(a => a && !a.isSubmitted && !a.leftOut).sort((a, b) => timeOf(a) - timeOf(b));
  for (const a of waiting) {
    // Checked first: the phone reports a missing file as a failed connection.
    if (fileGone(a.selfie) || fileGone(a.turned)) {
      refused.push({ punch: a, reason: t('finalComments.punchRefused.noSelfie') });
      continue;
    }
    let r: BaseServiceResponse | null = null;
    let httpError: string | null = null;
    try {
      r = await submitAttendance(app, a);
    } catch (e) {
      if (refusedByHttp(e)) httpError = (e as ApiError).message;
    }
    await app.update().catch(() => undefined);
    if (a.isSubmitted) continue;
    if (httpError || (r && String(r.status ?? '0') !== '2')) {
      refused.push({ punch: a, reason: r?.errorMessage?.trim() || httpError || t('finalComments.punchRefused.noReason') });
      continue;
    }
    await queueAttendance(app, a).catch(() => undefined);
    const text = t('finalComments.punchNotSent');
    return { blocked: r?.errorMessage?.trim() ? `${r.errorMessage}\n\n${text}` : text, refused };
  }
  return { blocked: null, refused };
}

/** "Close without this punch": those punches are not tried or queued again (they leave the phone with the closing). */
export async function leaveOutPunches(app: SaApp, refused: RefusedPunch[]) {
  for (const { punch } of refused) {
    if (punch.isSubmitted) continue;
    punch.leftOut = true;
    await app.queue.remove(jobKey(app, 'attendance', punch.time));
  }
  await app.update();
}
