import { ApiError, AppTexts, basicInfoForSubmit, errorResponse, isNetworkError, isSuccess, removePhoto, zedDevice, type BaseServiceResponse, type PhotoData } from '@zed/shared';
import type { SaApp } from '../app/SaApp';
import { timeOf } from '../attendance';
import { BUILT_IN_TEXTS } from '../content/builtInTexts';
import { textsOf, type T } from '../content/texts';
import {
  COMPLETED,
  EVIDENCE_ADDED,
  IN_PROGRESS,
  isFourthMilestone,
  isLead,
  isSaBasicInfoSubmitted,
  needsSaBasicInfo,
  newPhotoInformation,
  OWNER_VIDEO_MAX_SECONDS,
  removeIfPhotoExists,
  Status,
  SUBMITTED,
  type AllottedParameters,
  type Attendance,
  type BaseServiceRequest,
  type BasicInformation,
  type BaselineDiagnosticStudyData,
  type CertificationDetails,
  type ConsultantPhoto,
  type OwnerVideo,
  type ParametersDetails,
  type ParametersModule,
  type Participant,
  type PhotoInformation,
  type ServiceResponse,
  type SubmitAssessmentRequest,
  type ZedTrainingInfo,
} from '../models';
import { PREFS } from '../db/stores';
import { afterTourSent, sectionsOf, tourList, withSection } from '../siteTour';
import { randomUuid } from '../util/uuid';

export function baseRequest(app: SaApp): BaseServiceRequest {
  return { saId: app.saId, zedId: app.zedId, certificationType: app.certificationType };
}

export function newAssessmentRequest(app: SaApp): SubmitAssessmentRequest {
  return { ...baseRequest(app), userType: 0 };
}

/** Keys of the sync queue jobs (one per kind and consultancy). */
export const jobKey = (app: SaApp, kind: string, id = '') => `${app.userId}:${kind}${id ? ':' + id : ''}`;

/** 2026-12-04 (audit H6): a queued job names its own case, so it runs whichever case is open. */
export const caseIds = (app: SaApp) => ({ saId: app.saId, zedId: app.zedId });

/**
 * 2026-12-04 (audit H1): the server's answer that this meeting is already recorded (a send repeated after its answer was
 * lost): the work is on the server, so it counts as sent. Older servers answer these texts; current ones answer success.
 * `close`: the lead's closing meeting; `final`: a co-consultant's final submit.
 */
const ALREADY_RECORDED: Record<'open' | 'close' | 'final', string[]> = {
  open: ['MSME SA Open Meeting Submitted for the ZEDID'],
  close: ['Closing Meeting Submitted for the ZEDID'],
  final: ['Final Submission done for the ZEDID', 'MSME SA Final Submit done for the ZEDID'],
};
export function alreadyRecorded(r: BaseServiceResponse | null | undefined, kind: 'open' | 'close' | 'final'): boolean {
  const message = (r?.errorMessage ?? '').trim().toLowerCase();
  return !isSuccess(r) && message !== '' && ALREADY_RECORDED[kind].some(text => message.startsWith(text.toLowerCase()));
}

/** The standard wording, for callers without the app's texts. */
const standard = textsOf(new AppTexts(null, BUILT_IN_TEXTS));

/** The message of a failed call: no answer `flow.noNetwork` (the legacy showed the exception text), else the error's own. */
export function failureMessage(e: unknown, t: T = standard): string {
  if (isNetworkError(e)) return t('flow.noNetwork');
  return (e as Error)?.message || t('messages.unknownError');
}

/** A refusal's message, or the legacy fallback ("Unknown Error Occurred"). */
export const refusalMessage = (r: BaseServiceResponse | null | undefined, fallback = standard('messages.unknownError')) => (r?.errorMessage?.trim() ? r.errorMessage : fallback);

// ------------------------------------------------------------------ Allocation

export function submitAllocation(app: SaApp, allocatedParameters: ParametersDetails[]) {
  return app.api.submitAllocation({ ...baseRequest(app), allocatedParameters });
}

// ------------------------------------------------------------------ Site photos and opening meeting (the OpenMeetingData row is the draft)

/** The saved opening meeting row, or a new request (SiteImagesCapturingActivity / MeetingDataCollectionActivity). */
export async function openMeetingRequest(app: SaApp): Promise<SubmitAssessmentRequest> {
  return (await app.store.meeting(app.userId, true)) ?? newAssessmentRequest(app);
}

/**
 * 2026-12-04 (audit H4): the closing meeting's request, built afresh with the closing meeting's data only (never from the
 * opening meeting's row, whose site photos and coordinates would be sent again with it).
 */
export const closeMeetingRequest = (app: SaApp): SubmitAssessmentRequest => newAssessmentRequest(app);

/**
 * 2026-12-04 (audit M1): what the meeting screen holds before it is submitted (participants, the meeting photo with its
 * geo-tag, the remarks), kept on every change so Back or a killed app loses nothing. One draft at a time, for one case
 * and meeting (the legacy app's meeting draft preference, which Clear data already removes with the opening meeting).
 */
export type MeetingDraft = {
  saId: string;
  zedId: string;
  draftOf: 'open' | 'close';
  participants?: Participant[] | null;
  photo?: PhotoInformation | null;
  latitude?: string | null;
  longitude?: string | null;
  inputComment?: string | null;
  /** The site exterior / interior photos taken before their Proceed (opening meeting only). */
  sitePhotos?: PhotoInformation[] | null;
  /** 2026-12-04: when the meeting screen was first opened (its time, as in ZED SA). */
  startedAt?: string | null;
};

export function readMeetingDraft(app: SaApp, kind: 'open' | 'close'): MeetingDraft | null {
  try {
    const s = app.prefs.get(PREFS.meetingDraft, PREFS.meetingDraftKey);
    const draft = s ? (JSON.parse(s) as MeetingDraft) : null;
    return draft && draft.saId === app.saId && draft.zedId === app.zedId && draft.draftOf === kind ? draft : null;
  } catch {
    return null;
  }
}

/** Keeps the given parts of the case's meeting draft (the others kept as they were). */
export function saveMeetingDraft(app: SaApp, draft: Omit<MeetingDraft, 'saId' | 'zedId'>) {
  const kept = readMeetingDraft(app, draft.draftOf) ?? {};
  app.prefs.set(PREFS.meetingDraft, PREFS.meetingDraftKey, JSON.stringify({ ...kept, ...draft, saId: app.saId, zedId: app.zedId }));
}

/** The meeting is saved or submitted: its draft goes. */
export function clearMeetingDraft(app: SaApp, kind: 'open' | 'close') {
  if (readMeetingDraft(app, kind)) app.prefs.remove(PREFS.meetingDraft, PREFS.meetingDraftKey);
}

/** SiteImagesCapturingActivity.proceed: both photos replace earlier ones in the saved row. */
export async function saveSitePhotos(app: SaApp, request: SubmitAssessmentRequest, exterior: PhotoInformation, interior: PhotoInformation): Promise<boolean> {
  request.assessmentPhotos ??= [];
  removeIfPhotoExists(request, exterior.name ?? '');
  request.assessmentPhotos.push(exterior);
  removeIfPhotoExists(request, interior.name ?? '');
  request.assessmentPhotos.push(interior);
  const saved = await app.store.saveMeeting(app.userId, request, true);
  // Kept in the row now: no longer a draft.
  if (saved && readMeetingDraft(app, 'open')?.sitePhotos) saveMeetingDraft(app, { draftOf: 'open', sitePhotos: null });
  return saved;
}

/** The opening meeting; technology upgradation (fourth milestone) uses the consultancy web site's address. */
export function submitOpenMeeting(app: SaApp, request: SubmitAssessmentRequest) {
  return app.api.submitStartAssessment(request, isFourthMilestone(app.details!));
}

/** openMeetingHandler on success: the row is cleared, the participants kept. */
export async function openMeetingSubmitted(app: SaApp, participants: Participant[]) {
  clearMeetingDraft(app, 'open');
  await app.store.clearMeeting(app.userId, true);
  await app.queue.remove(jobKey(app, 'openMeeting'));
  const d = app.details!;
  d.openMeetingParticipants = participants;
  d.isOpenMeetingSubmitted = true;
  await app.update();
}

/** submitData offline: the row is kept, the meeting marked submitted (sent later from Sync Data, and by the queue). */
export async function saveOpenMeetingOffline(app: SaApp, request: SubmitAssessmentRequest, participants: Participant[]): Promise<boolean> {
  const saved = await app.store.saveMeeting(app.userId, request, true);
  if (saved) {
    clearMeetingDraft(app, 'open');
    const d = app.details!;
    d.openMeetingParticipants = participants;
    d.isOpenMeetingSubmitted = true;
    await app.update();
    await queueOpenMeeting(app);
  }
  return saved;
}

export function queueOpenMeeting(app: SaApp) {
  return app.queue.enqueue({ kind: 'openMeeting', key: jobKey(app, 'openMeeting'), group: `sa:${app.userId}`, userId: app.userId, label: 'Opening Meeting', payload: caseIds(app) });
}

/**
 * Sync Data "Opening Meeting": sends the saved row; on success it is cleared. (The legacy then also marked the site
 * tour as submitted, which hid the site tour for good; not done here.)
 */
export async function syncOpenMeeting(app: SaApp): Promise<ServiceResponse | null> {
  const request = await app.store.meeting(app.userId, true);
  if (!request) return { status: '1' };
  const answer = await submitOpenMeeting(app, request);
  const r: ServiceResponse | null = alreadyRecorded(answer, 'open') ? { ...answer, status: '1', errorMessage: null } : answer;
  if (isSuccess(r)) {
    await app.store.clearMeeting(app.userId, true);
    await app.queue.remove(jobKey(app, 'openMeeting'));
    await app.update();
  }
  return r;
}

// ------------------------------------------------------------------ Selfie (the legacy selfie screen; its saved data can still be on a phone)

export async function selfieSyncAllowed(app: SaApp): Promise<boolean> {
  const d = app.details!;
  return !isLead(d) || ((await app.store.meeting(app.userId, true)) == null && d.isOpenMeetingSubmitted);
}

export async function syncSelfie(app: SaApp): Promise<ServiceResponse | null> {
  const request = await app.store.selfie(app.userId);
  if (!request) return { status: '1' };
  const r = await app.api.submitSelfie(request);
  if (isSuccess(r)) await app.store.clearSelfie(app.userId);
  return r;
}

// ------------------------------------------------------------------ Site tour

/**
 * SubmitParametersActivity.submitSitetourData: chunks of 3, stopping at the first refusal. 2026-11-28: every chunk carries
 * the whole tour (`siteTour`: each photo's id and section), so the server can refuse a tour short of a section at once.
 * 2026-12-04 (audit M8): the photos of each chunk the server took are kept (`siteTourSent`), so a retry after a refusal or
 * a lost connection sends only the others (the server also skips a photo it already has).
 */
export async function submitSiteTour(app: SaApp, photos: PhotoInformation[]): Promise<ServiceResponse | null> {
  // V4: each photo's section goes as `section`, its remark alone as `comment`.
  const d = app.details;
  const sections = sectionsOf(d);
  const siteTour = tourList(photos, sections);
  // 2026-12-01: a site tour taken again after Clear data replaces the consultant's earlier photos on the server.
  const replaceOwn = d?.siteTourRedo ? { replaceOwn: true } : null;
  const sent = new Set(d?.siteTourSent ?? []);
  const rest = photos.filter(p => !p.photoId || !sent.has(p.photoId));
  let response: ServiceResponse | null = rest.length === 0 && photos.length > 0 ? { status: '1' } : null;
  for (let i = 0; i < rest.length; i += 3) {
    const chunk = rest.slice(i, i + 3);
    response = await app.api.submitSiteTour({ ...baseRequest(app), siteTourPhotos: chunk.map(p => withSection(p, sections)), siteTour, ...replaceOwn });
    if (!isSuccess(response)) break;
    if (d) {
      for (const p of chunk) if (p.photoId) sent.add(p.photoId);
      d.siteTourSent = [...sent];
      await app.update();
    }
  }
  return response;
}

/** The site tour sent: done (a tour taken again: the sections' counts as the server now has them). */
export async function siteTourSubmitted(app: SaApp, photos: readonly PhotoInformation[] = []) {
  const d = app.details!;
  afterTourSent(d, photos);
  d.isSiteTourSubmitted = true;
  delete d.siteTourRedo;
  delete d.siteTourSent;
  await app.update();
}

// ------------------------------------------------------------------ Owner Video Byte (milestone 3, 2026-12-01)

/** The recording's length in whole seconds, as the server takes it (1 to 60). */
export const ownerVideoSeconds = (v: OwnerVideo) => Math.min(OWNER_VIDEO_MAX_SECONDS, Math.max(1, Math.round((v.durationMs ?? 0) / 1000)));

/** Sync Data: the attached Owner Video Byte goes to the server (SA/SubmitOwnerVideo); on success it is marked sent. */
export async function submitOwnerVideo(app: SaApp): Promise<ServiceResponse | null> {
  const d = app.details!;
  const v = d.ownerVideo;
  if (!v?.videoPath || !v.photo?.photoPath) return errorResponse(textsOf(app.texts)('flow.ownerVideoIncomplete')) as ServiceResponse;
  const r = await app.api.submitOwnerVideo(baseRequest(app), v, ownerVideoSeconds(v));
  if (isSuccess(r)) {
    v.status = Status.SUBMITTED;
    d.isOwnerVideoSubmitted = true;
    await app.update();
  }
  return r;
}

// ------------------------------------------------------------------ Closing meeting / final comments

/**
 * handleEvidencesSubmission (FinalComments and Sync Data): all added evidences, three per SubmitEvidences request;
 * each sent evidence is deleted from the phone. Returns null when all were sent, else the refusal.
 */
export async function submitAddedEvidences(app: SaApp, userType: number, onDeleteFailed?: () => void): Promise<ServiceResponse | null> {
  const evidences = await app.store.evidencesOfType(app.userId, EVIDENCE_ADDED);
  for (let i = 0; i < evidences.length; i += 3) {
    const photos = evidences.slice(i, i + 3);
    const r = await app.api.submitEvidences({ ...newAssessmentRequest(app), userType, addedEvidences: photos });
    if (!isSuccess(r)) return r ?? errorResponse(null);
    for (const p of photos) if (!(await app.store.deleteEvidence(app.userId, p.evidenceId))) onDeleteFailed?.();
  }
  return null;
}

/** FinalCommentsActivity.saveCloseMeetingData */
export async function saveCloseMeeting(app: SaApp, request: SubmitAssessmentRequest): Promise<boolean> {
  request.addedEvidences = null;
  const saved = await app.store.saveMeeting(app.userId, request, false);
  if (saved) {
    clearMeetingDraft(app, 'close');
    app.details!.isCloseMeetingSubmitted = true;
    await app.update();
  }
  return saved;
}

/**
 * 2026-12-26: the Handholding Action Plan and the Suggestion for Technology Intervention are optional on the phone, so the closing
 * does not wait for them, and what was not yet submitted left the phone unsent with the case. It goes before the closing: the
 * finished parameters, and an action plan only begun (it is completed on the web). Answers why one was not taken.
 */
export async function submitOptionalParameters(app: SaApp): Promise<string | null> {
  const d = app.details;
  if (d?.milestone !== 1) return null;
  const begun = (p: AllottedParameters) => p.status === IN_PROGRESS && !!p.requirements?.some(r => r.plannedActivities?.length || r.estimatedTimeInDays?.trim());
  const waiting = [
    ...(d.handholdingActionPlanData?.parameters ?? []).filter(p => p?.status === COMPLETED || (p && begun(p))).map(p => ['handholdingActionPlan', p] as const),
    ...(d.suggestionForTechnologyIntervention?.parameters ?? []).filter(p => p?.status === COMPLETED).map(p => ['technologyIntervention', p] as const),
  ];
  for (const [module, p] of waiting) {
    const failed = await submitModuleParameter(app, module, p);
    if (failed) return failed;
  }
  return null;
}

/** The added evidences, the optional sections' work, then SubmitEndAssessment (null when one was refused: its message was shown). */
export async function submitEndAssessment(app: SaApp, request: SubmitAssessmentRequest, onEvidenceRefused: (message: string) => void): Promise<ServiceResponse | null> {
  const refused = await submitAddedEvidences(app, request.userType);
  if (refused) {
    onEvidenceRefused(refusalMessage(refused, textsOf(app.texts)('messages.failedToSubmit')));
    return null;
  }
  const kept = await submitOptionalParameters(app);
  if (kept) {
    onEvidenceRefused(kept);
    return null;
  }
  const r = await app.api.submitEndAssessment(request);
  return alreadyRecorded(r, request.userType === 2 ? 'final' : 'close') ? { ...r, status: '1', errorMessage: null } : r;
}

// ------------------------------------------------------------------ Basic information

/**
 * BasicInfoViewModel.handleDataSubmission: SubmitBasicInformation (this app sends no photos with it).
 * New: `customFields` and `formVersion` (Admin forms) travel next to the basic information.
 */
export async function submitBasicInformation(app: SaApp, info: BasicInformation): Promise<BaseServiceResponse> {
  const { basicInformation, form } = basicInfoForSubmit(info);
  try {
    return await app.api.submitBasicInfo({ ...baseRequest(app), basicInformation }, form);
  } catch (e) {
    return errorResponse(failureMessage(e, textsOf(app.texts)));
  }
}

/** The observer of BasicInformationActivity (and FinalComments) on success. */
export async function basicInfoSubmitted(app: SaApp) {
  const d = app.details!;
  if (d.saBasicInformation) d.saBasicInformation.status = Status.SUBMITTED;
  d.isBasicInfoSubmitted = true;
  await app.update();
}

/** Not at milestone 2 (no Basic Information there since 2026-12-01). */
export const needsBasicInfoFirst = (app: SaApp) => needsSaBasicInfo(app.details!) && !isSaBasicInfoSubmitted(app.details!);

// ------------------------------------------------------------------ Files (SubmitPhotos)

/**
 * The milestone screens' uploads: every photo the server has not taken yet (no filePath) goes to SubmitPhotos under
 * the section name, one per request, and keeps the path the server answers. Null when all are on the server, else the
 * message of the first failure.
 */
export async function uploadPhotos(app: SaApp, sectionName: string, photos: ConsultantPhoto[]): Promise<string | null> {
  const t = textsOf(app.texts);
  for (const photo of photos) {
    if (photo.filePath && photo.filePath.trim() !== '') continue;
    try {
      const r = await app.api.submitPhotos(app.zedId, app.saId, app.certificationType, sectionName, photo);
      if (!r?.filePath) return refusalMessage(r, t('messages.unknownError'));
      photo.filePath = r.filePath;
      photo.isUploadAttempted = false;
    } catch (e) {
      return failureMessage(e, t);
    }
  }
  return null;
}

// ------------------------------------------------------------------ Training on ZED / on the handholding implementation plan

/**
 * TrainingViewModel.submitTrainingOnZedData: the photos and attendance sheets first (SubmitPhotos, section = the
 * screen's title), then SubmitZedTrainingInfo / SubmitHouseholdingTrainingInfo. Null with the upload's failure message.
 */
export async function submitTraining(app: SaApp, info: ZedTrainingInfo, handholding: boolean): Promise<{ response: BaseServiceResponse | null; error?: string }> {
  const section = handholding ? 'Training on Handholding Implementation Plan' : 'Training on ZED';
  const failed = await uploadPhotos(app, section, [...(info.trainingPhoto ?? []), ...(info.attendanceSheet ?? [])]);
  if (failed) {
    await app.update();
    return { response: null, error: failed };
  }
  try {
    // The screen's draft (audit M1) stays on the phone.
    return { response: await app.api.submitTraining({ ...baseRequest(app), trainingInfo: { ...info, draft: undefined } }, handholding) };
  } catch (e) {
    return { response: null, error: failureMessage(e, textsOf(app.texts)) };
  } finally {
    await app.update();
  }
}

export async function trainingSubmitted(app: SaApp, info: ZedTrainingInfo) {
  info.status = Status.SUBMITTED;
  await app.update();
}

export function queueTraining(app: SaApp, handholding: boolean) {
  const kind = handholding ? 'handholdingTraining' : 'zedTraining';
  return app.queue.enqueue({ kind: 'training', key: jobKey(app, kind), group: `sa:${app.userId}`, userId: app.userId, label: handholding ? 'Training on Handholding Implementation Plan' : 'Training on ZED', payload: { handholding, ...caseIds(app) } });
}

// ------------------------------------------------------------------ Baseline diagnostic study, handholding action plan, technology intervention, progress review

/** The activities' TAG: the section of their uploads. */
export const MODULE_SECTION: Record<ParametersModule, string> = {
  baselineDiagnostic: 'BaselineDiagnosticStudy',
  handholdingActionPlan: 'HandholdingActionPlan',
  technologyIntervention: 'SuggestionForTechnologyIntervention',
  progressReview: 'ProgressReview',
};

/** processRequirementsSubmission: the parameter's evidences (uploads), then its submit call; SUBMITTED on success. */
export async function submitModuleParameter(app: SaApp, module: ParametersModule, parameter: AllottedParameters): Promise<string | null> {
  const t = textsOf(app.texts);
  const photos = (parameter.requirements ?? []).flatMap(r => r.capturedEvidences ?? []);
  const failed = await uploadPhotos(app, MODULE_SECTION[module], photos);
  if (failed) {
    await app.update();
    return failed;
  }
  try {
    const r = await app.api.submitModuleParameter(module, { ...baseRequest(app), allottedParameterObj: parameter });
    if (!isSuccess(r)) return refusalMessage(r, t('messages.unknownError'));
    parameter.status = SUBMITTED;
    // The plan just sent is what the server now has from this app: the base of the next merge.
    if (module === 'handholdingActionPlan')
      for (const req of parameter.requirements ?? []) if (req) req.plannedActivitiesBase = [...(req.plannedActivities ?? [])];
    return null;
  } catch (e) {
    return failureMessage(e, t);
  } finally {
    await app.update();
  }
}

/** ProgressReviewViewModel.submitSelfie: the file (section "Progress Review"), then SubmitSelfie with it. */
export async function submitProgressReviewSelfie(app: SaApp, data: BaselineDiagnosticStudyData): Promise<string | null> {
  const selfie = data.selfie;
  if (!selfie) return null;
  const failed = await uploadPhotos(app, 'Progress Review', [selfie]);
  if (failed) return failed;
  const t = textsOf(app.texts);
  try {
    const r = await app.api.submitSelfieData({ ...baseRequest(app), selfie });
    return isSuccess(r) ? null : refusalMessage(r, t('messages.unknownError'));
  } catch (e) {
    return failureMessage(e, t);
  } finally {
    await app.update();
  }
}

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
    // 2026-12-04 (audit H2): each punch its own group, so one refused punch never holds back the later ones.
    group: `att:${app.userId}:${a.time}`,
    userId: app.userId,
    label: `Attendance ${a.attendanceType === 'LOGIN' ? 'Punch In' : 'Punch Out'}`,
    payload: { time: a.time, type: a.attendanceType, ...caseIds(app) },
  });
}

/** Why one punch is not taken: the server refused it, or its selfie is no longer on the phone. */
export type RefusedPunch = { punch: Attendance; reason: string };

/** {@link sendPendingPunches}: `blocked` = the closing waits (the text for the consultant); `refused` = the consultant decides. */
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
 * 2026-12-26 (as ZED SA): the punches still on the phone are sent before the milestone is closed (the closing removes the case from
 * the phone). No answer, or status "2" (update the app): the closing waits and that punch stays queued. A punch the server
 * refused, or without its selfie file, is listed and the others still go: the consultant may close without it
 * ({@link leaveOutPunches}), so a milestone can always be closed.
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

// ------------------------------------------------------------------ Technology upgradation

/** TechnologyUpgradationActivity.finalSubmit (after the pending opening meeting check). */
export async function technologyUpgradationSubmitted(app: SaApp) {
  app.details!.technologyUpgradationStatus = Status.SUBMITTED;
  await app.update();
}

export function finalSubmitTechnologyUpgradation(app: SaApp, details: CertificationDetails) {
  return app.api.financialAssistanceFinalSubmit(details);
}

/** PhotoInformation for the old pipeline's photos (site photos, meeting photos, site tour). */
export const newPhoto = () => newPhotoInformation(randomUuid);
