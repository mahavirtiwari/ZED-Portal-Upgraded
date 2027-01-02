/**
 * The site assessment app's calls (service/ServiceProxy + RestHelper, network/WebService + ServerDataRepository) with
 * the same paths and shapes, on the V4 mobile API: `mobileapi/SA/` (Main), or `surveillancemobileapi/SA/` for a
 * surveillance build. Every request also carries `version` and `deviceInfo` (the legacy app never sent them).
 */
import {
  apiBase,
  contextFields,
  fileUri,
  HttpClient,
  type AppTextsResponse,
  type BaseServiceResponse,
  type Environment,
  type FormDefinition,
  type MultipartField,
  type PhotoData,
  type RequestContext,
} from '@zed/shared';
import type { LoginResponse } from '@zed/bronze-surveillance';
import type { BronzeCasesResponse } from './bronze/cases';
import type { AssessmentsResponse, NotificationsResponse, ReportsResponse, SignInResponse } from './portfolio';
import type { VisitEntry, VisitPerson, SchemeCheckInput, SchemePhotoInput, SchemeVisitDetailResponse, SchemeVisitListResponse, SchemeVisitWriteResponse } from './schemes/visits';
import type { Attendance, AssessmentDetails, BaseServiceRequest, BasicInformation, ParametersDetails, AllottedParameters, PhotoInformation, ServiceResponse, SubmitAssessmentRequest, SubmitSelfieImageRequest, UnitDetails } from './models';

export type SaSystem = 'main' | 'surveillance';

/** 2026-11-16: an answer of the site assessor's Basic Information the agency sent back, with its remark. */
export type FormCorrection = {
  zedId: string;
  certificationType: string;
  form: string;
  key: string;
  label: string;
  type: string;
  help?: string | null;
  options?: string[] | null;
  remarks?: string | null;
  value?: string | null;
  /** 2026-12-21: a photo field (`type` "photo"): the most photos (1 to 5); left out for the other types. */
  maxItems?: number | null;
};

/** 2026-12-21: SA/SubmitFormCorrectionPhotos' answer: the stored photo ids (the corrected answer, in order). */
export type FormCorrectionPhotosResponse = BaseServiceResponse & { photoIds?: string[] | null };

export type FormCorrectionsResponse = BaseServiceResponse & { corrections?: FormCorrection[] | null };

/**
 * 2026-12-04: SA/CheckFace's answer: the punch selfie matched on the server with the registered photo. faceStatus Match, Mismatch,
 * NoFace, MultipleFaces, NoReference or Error; retake true when the app asks for another selfie (the Admin's attempts not used up).
 */
export type FaceCheckResponse = BaseServiceResponse & {
  faceStatus?: 'Match' | 'Mismatch' | 'NoFace' | 'MultipleFaces' | 'NoReference' | 'Error' | 'NotLive' | null;
  score?: number | null;
  attempt?: number | null;
  attemptsAllowed?: number | null;
  retake?: boolean | null;
};

/** 2026-12-30: the newest scheme visit this app can do (backend SchemeVisit.Version). */
const VISIT_VERSION = 2;

/** RestHelper: 300 s connect and read timeouts (whole meetings with base64 photos). */
const REST_TIMEOUT_MS = 300_000;

export type LoginRequest = { password: string; version: string; zedId: string; assessorId: string };

/** Utils.getExtensionFromPath */
const extensionOf = (path: string) => (path.lastIndexOf('.') >= 0 ? path.substring(path.lastIndexOf('.')) : '');

/** The selfie's file part (photoId + extension), as SubmitAttendance has always sent it. */
const selfieFile = (selfie: NonNullable<Attendance['selfie']>) => {
  const path = selfie.photoPath ?? '';
  return { uri: fileUri(path), name: selfie.photoId + extensionOf(path.split('/').pop() ?? ''), type: selfie.isPdf ? 'application/pdf' : 'image/*' };
};

/** A captured photo's file part (photoId + extension), as the Basic Information photos are named. */
const photoFile = (p: PhotoData) => {
  const path = p.photoPath ?? '';
  const ext = extensionOf(path.split('/').pop() ?? '') || '.jpg';
  return { uri: fileUri(path), name: p.photoId + ext, type: ext.toLowerCase() === '.png' ? 'image/png' : 'image/jpeg' };
};

export class SaApi {
  readonly rest: HttpClient;
  readonly retrofit: HttpClient;
  private readonly base: string;
  private readonly host: string;

  constructor(
    env: Environment,
    private readonly ctx: () => RequestContext,
    http?: { rest?: HttpClient; retrofit?: HttpClient },
    system: SaSystem = 'main',
  ) {
    this.rest = http?.rest ?? new HttpClient({ timeoutMs: REST_TIMEOUT_MS });
    this.retrofit = http?.retrofit ?? new HttpClient();
    this.host = apiBase(env, system === 'main' ? 'mobileapi/' : 'surveillancemobileapi/');
    this.base = this.host + 'SA/';
  }

  /** The request with the context fields (deviceInfo is left out when unknown). */
  private body<T extends object>(fields: T): T & { version: string } {
    const c = this.ctx();
    const req: Record<string, unknown> = { ...fields, version: c.version };
    if (c.deviceInfo) req.deviceInfo = c.deviceInfo;
    return req as T & { version: string };
  }

  login(request: Omit<LoginRequest, 'version'>) {
    return this.rest.postJson<AssessmentDetails>(this.base + 'Login', this.body(request));
  }

  /** New (redesign): assessor ID + password only; the profile and the assessor's assessments. */
  signIn(request: { assessorId: string; password: string }) {
    return this.rest.postJson<SignInResponse>(this.base + 'SignIn', this.body(request));
  }

  /** New (redesign): the units the assessor is lead or co-assessor of. */
  assessments(saId: string) {
    return this.retrofit.postJson<AssessmentsResponse>(this.base + 'Assessments', this.body({ saId }));
  }

  /** 2026-11-21 (surveillance host): the assessor's Bronze surveillance cases (desktop assessor). */
  bronzeSurveillance(saId: string) {
    return this.retrofit.postJson<BronzeCasesResponse>(this.base + 'BronzeSurveillance', this.body({ saId }));
  }

  /**
   * 2026-11-21 (surveillance host): one Bronze surveillance case opened with this sign-in instead of the password: the answer
   * of Surveillance/Login for that unit, with its "SURV" app token (the Bronze steps' calls carry that one).
   */
  bronzeSurveillanceSession(request: { saId: string; zedId: string }) {
    return this.retrofit.postJson<LoginResponse>(this.base + 'BronzeSurveillanceSession', this.body(request));
  }

  /** 2027-01-02 (rule 73): the basic information the unit filled in its app, for the lead assessor to read. */
  unitDetails(request: { saId: string; zedId: string; certificationType: string }) {
    return this.retrofit.postJson<UnitDetails & BaseServiceResponse>(this.base + 'UnitDetails', this.body(request));
  }

  /** One of its photos (downloaded with the sign-in token). */
  unitPhotoUrl(request: { saId: string; zedId: string; certificationType: string; name: string }): string {
    return `${this.base}UnitPhoto?${Object.entries(request).map(([k, v]) => `${k}=${encodeURIComponent(v)}`).join('&')}`;
  }

  /** New (redesign): the Login answer for one unit, without the password. */
  assessment(request: { saId: string; zedId: string; certificationType?: string | null }) {
    return this.rest.postJson<AssessmentDetails>(this.base + 'Assessment', this.body(request));
  }

  /** 2026-11-16: the Basic Information answers the agency found Not valid (no zedId: every unit under its review). */
  formCorrections(request: { saId: string; zedId?: string; certificationType?: string }) {
    return this.retrofit.postJson<FormCorrectionsResponse>(this.base + 'FormCorrections', this.body(request));
  }

  /** 2026-11-16: the corrected answer; the agency checks it again. */
  submitFormCorrection(request: { saId: string; zedId: string; certificationType: string; form: string; key: string; value: unknown }) {
    return this.retrofit.postJson<BaseServiceResponse>(this.base + 'SubmitFormCorrection', this.body(request));
  }

  /**
   * 2026-12-21 (the user: own photo fields can be "Validation required"): new camera photos for a photo field the agency sent
   * back: multipart saId, zedId, certificationType, form, key and the photos as `files` (1 to the field's maxItems, photoId +
   * extension). The server stores them under its own ids, which become the corrected answer; the agency checks it again.
   */
  submitFormCorrectionPhotos(request: { saId: string; zedId: string; certificationType: string; form: string; key: string }, photos: PhotoData[]) {
    const fields: MultipartField[] = [
      { name: 'saId', value: request.saId },
      { name: 'zedId', value: request.zedId },
      { name: 'certificationType', value: request.certificationType },
      { name: 'form', value: request.form },
      { name: 'key', value: request.key },
      ...contextFields(this.ctx()),
      ...photos.map(p => ({ name: 'files', file: photoFile(p) })),
    ];
    return this.retrofit.postMultipart<FormCorrectionPhotosResponse>(this.base + 'SubmitFormCorrectionPhotos', fields);
  }

  notifications(saId: string) {
    return this.retrofit.postJson<NotificationsResponse>(this.base + 'Notifications', this.body({ saId }));
  }

  /** 2026-12-03: with `paging` (reports.ts reportsRequest) one page of the filtered list and its counts; without, the whole list. */
  reports(saId: string, paging?: { page: number; pageSize: number; search?: string; level?: string; period?: string }) {
    return this.retrofit.postJson<ReportsResponse>(this.base + 'Reports', this.body({ ...paging, saId }));
  }

  submitAllocation(req: BaseServiceRequest & { allocatedParameters: ParametersDetails[] }) {
    return this.rest.postJson<ServiceResponse>(this.base + 'SubmitAllocation', this.body(req));
  }

  submitStartAssessment(req: SubmitAssessmentRequest) {
    return this.rest.postJson<ServiceResponse>(this.base + 'SubmitStartAssessment', this.body(req));
  }

  submitParameter(req: BaseServiceRequest & { allottedParameterObj: AllottedParameters }) {
    return this.rest.postJson<ServiceResponse>(this.base + 'SubmitParameter', this.body(req));
  }

  submitEndAssessment(req: SubmitAssessmentRequest) {
    return this.rest.postJson<ServiceResponse>(this.base + 'SubmitEndAssessment', this.body(req));
  }

  /** 2026-12-29: whether the co-assessor has submitted, asked before the lead's closing meeting (`ready` missing: an older server). */
  closeReadiness(req: BaseServiceRequest) {
    return this.rest.postJson<ServiceResponse & { ready?: boolean | null; reason?: string | null }>(this.base + 'CloseReadiness', this.body(req));
  }

  submitSelfie(req: SubmitSelfieImageRequest) {
    return this.rest.postJson<ServiceResponse>(this.base + 'SubmitSelfie', this.body(req));
  }

  submitSiteTour(req: BaseServiceRequest & { siteTourPhotos: PhotoInformation[]; siteTour?: { photoId: string; section: string | null }[] }) {
    return this.rest.postJson<ServiceResponse>(this.base + 'SubmitSiteTour', this.body(req));
  }

  /** submitAddedEvidences */
  submitEvidences(req: SubmitAssessmentRequest) {
    return this.rest.postJson<ServiceResponse>(this.base + 'SubmitEvidences', this.body(req));
  }

  /** New: `customFields` and `formVersion` next to `basicInformation` (docs/mobile/APP-FORMS.md). */
  submitBasicInfo(req: BaseServiceRequest & { basicInformation: BasicInformation }, form?: { customFields: Record<string, unknown>; formVersion: string; productWise?: boolean }) {
    return this.retrofit.postJson<BaseServiceResponse>(this.base + 'SubmitBasicInformation', this.body({ ...req, ...(form ?? {}) }));
  }

  submitBasicInfoPhotos(req: BaseServiceRequest & { photos: PhotoData[] }) {
    return this.retrofit.postJson<BaseServiceResponse>(this.base + 'SubmitBasicInfoPhotos', this.body(req));
  }

  /**
   * ServerDataRepository.submitAttendance: multipart saId, zedId, certificationType, attendanceType, comments,
   * selfieMetadata (the selfie's JSON) and the file as `files` (photoId + extension). The legacy metadata still held
   * the base64 (set to null only after); the file part carries the photo, so the metadata here has none.
   */
  submitAttendance(a: Attendance, saId: string, zedId: string, certificationType: string) {
    const fields: MultipartField[] = [
      { name: 'saId', value: saId },
      { name: 'zedId', value: zedId },
      { name: 'certificationType', value: certificationType },
      { name: 'attendanceType', value: a.attendanceType },
    ];
    if (a.comments != null) fields.push({ name: 'comments', value: a.comments });
    // 2026-12-04: the selfie of the punch after the face check's retakes (the server stores it with its own check).
    if (a.faceAttempts != null) fields.push({ name: 'faceAttempts', value: String(a.faceAttempts) });
    if (a.selfie) {
      const meta = { ...a.selfie, photo: undefined };
      fields.push({ name: 'selfieMetadata', value: JSON.stringify(meta, (_k, v) => (v === null ? undefined : v)) });
      fields.push({ name: 'files', file: selfieFile(a.selfie) });
    }
    // 2026-12-14: the head-turned second selfie (the server's liveness check).
    if (a.turned) fields.push({ name: 'turned', file: selfieFile(a.turned) });
    fields.push(...contextFields(this.ctx()));
    return this.retrofit.postMultipart<BaseServiceResponse>(this.base + 'SubmitAttendance', fields);
  }

  /**
   * 2026-12-04 (the user): SA/CheckFace, the punch selfie matched with the registered photo before the punch is submitted
   * (multipart saId, zedId, certificationType, attempt and the selfie as `files`). Nothing is stored by it. 2026-12-14: the
   * head-turned second selfie as `turned` (the server answers NotLive when it shows no live face).
   */
  checkFace(selfie: NonNullable<Attendance['selfie']>, turned: Attendance['turned'], saId: string, zedId: string, certificationType: string, attempt: number) {
    const fields: MultipartField[] = [
      { name: 'saId', value: saId },
      { name: 'zedId', value: zedId },
      { name: 'certificationType', value: certificationType },
      { name: 'attempt', value: String(attempt) },
      { name: 'files', file: selfieFile(selfie) },
      ...(turned ? [{ name: 'turned', file: selfieFile(turned) }] : []),
      ...contextFields(this.ctx()),
    ];
    return this.retrofit.postMultipart<FaceCheckResponse>(this.base + 'CheckFace', fields);
  }

  // ----- 2026-11-20: scheme visits (incentive schemes, onsite verification; main host only, mobile API SchemeVisits/*) -----

  private get schemes() {
    return this.host + 'SchemeVisits/';
  }

  /** 2026-12-30: every scheme visit call says which visit this app can do (2: like the site assessment). */
  private visitBody<T extends object>(req: T) {
    return this.body({ ...req, visitVersion: VISIT_VERSION });
  }

  /** The applications allotted to the assessor for onsite verification. */
  schemeVisits(saId: string) {
    return this.retrofit.postJson<SchemeVisitListResponse>(this.schemes + 'List', this.visitBody({ saId }));
  }

  /** One application: answers, onsite checks, photo items and what the visit saved. */
  schemeVisit(saId: string, applicationId: number) {
    return this.rest.postJson<SchemeVisitDetailResponse>(this.schemes + 'Detail', this.visitBody({ saId, applicationId }));
  }

  /** The start of the visit: the selfie and the site photo (GPS and time). */
  schemeStart(req: { saId: string; applicationId: number; selfie: SchemePhotoInput; site: SchemePhotoInput }) {
    return this.rest.postJson<SchemeVisitWriteResponse>(this.schemes + 'Start', this.visitBody(req));
  }

  /** 2026-12-30, the new visit: the two selfies of a punch checked before it (nothing is stored). */
  schemeCheckFace(req: { saId: string; applicationId: number; selfie: SchemePhotoInput; turned: SchemePhotoInput; attempt: number }) {
    return this.retrofit.postJson<FaceCheckResponse>(this.schemes + 'CheckFace', this.visitBody(req));
  }

  /** The new visit's punch in or punch out (`turned`: the selfie with the head turned). */
  schemePunch(way: 'PunchIn' | 'PunchOut', req: { saId: string; applicationId: number; selfie: SchemePhotoInput; turned: SchemePhotoInput }) {
    return this.rest.postJson<SchemeVisitWriteResponse>(this.schemes + way, this.visitBody(req));
  }

  /** The new visit's opening meeting. */
  schemeMeeting(req: { saId: string; applicationId: number; participants: VisitPerson[]; remarks: string; photo: SchemePhotoInput }) {
    return this.rest.postJson<SchemeVisitWriteResponse>(this.schemes + 'Meeting', this.visitBody(req));
  }

  /** One geo-tagged photo of an item (the new visit: `point`, which picture of a technology). */
  schemeSavePhoto(req: { saId: string; applicationId: number; section: string; index: number; point?: string; photo: SchemePhotoInput }) {
    return this.rest.postJson<SchemeVisitWriteResponse>(this.schemes + 'SavePhoto', this.visitBody(req));
  }

  /** An item photo removed (the app's photo ID). */
  schemeDeletePhoto(req: { saId: string; applicationId: number; photoId: string }) {
    return this.retrofit.postJson<SchemeVisitWriteResponse>(this.schemes + 'DeletePhoto', this.visitBody(req));
  }

  /** The representative, the remarks and the onsite checks (what is given). */
  schemeSave(req: { saId: string; applicationId: number; representativeName?: string | null; representativeMobile?: string | null; remarks?: string | null; checks?: SchemeCheckInput[]; entries?: Array<VisitEntry & { section: string; index: number }> }) {
    return this.retrofit.postJson<SchemeVisitWriteResponse>(this.schemes + 'Save', this.visitBody(req));
  }

  /** Recommend (verified claim) or reject (reason and remarks). */
  schemeSubmit(req: { saId: string; applicationId: number; decision: 'recommend' | 'reject'; verifiedClaim?: number | null; reason?: string | null; remarks?: string | null; submitChecklist?: string[] }) {
    return this.rest.postJson<SchemeVisitWriteResponse>(this.schemes + 'Submit', this.visitBody(req));
  }

  /** A document or photo of the application (opened with the sign-in token, as the reports). */
  schemeDocumentUrl(saId: string, applicationId: number, name: string): string {
    return `${this.schemes}Document?saId=${encodeURIComponent(saId)}&applicationId=${applicationId}&name=${encodeURIComponent(name)}`;
  }

  /** New in V4 (docs/mobile/APP-TEXTS.md). */
  getTexts() {
    return this.retrofit.getJson<AppTextsResponse>(this.host + 'Content/Texts');
  }

  /** New in V4 (docs/mobile/APP-FORMS.md). */
  getFormDefinition(form: string, unit?: { zedId: string; certificationType: string }) {
    // 2026-12-29: with the unit, the form as its case was paid with it (the details of each product on a new case).
    const of = unit ? `&zedId=${encodeURIComponent(unit.zedId)}&certificationType=${encodeURIComponent(unit.certificationType)}` : '';
    return this.retrofit.getJson<FormDefinition>(this.host + 'Forms/Definition?form=' + encodeURIComponent(form) + of);
  }
}
