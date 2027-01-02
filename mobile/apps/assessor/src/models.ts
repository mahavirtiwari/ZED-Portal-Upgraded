/**
 * The site assessor app's models (ZED_SA_Studio models/*, service/*) with the field names Gson writes, so the JSON the
 * legacy app kept in its database and the server's requests and answers stay the same.
 */
import type { BaseServiceResponse, PhotoData, ProductAnswers } from '@zed/shared';

// Constants (database/Constants.java)
export const TO_START = 0;
export const IN_PROGRESS = 1;
export const COMPLETED = 2;
export const SUBMITTED = 3;
export const YES = 'Yes';
export const NO = 'No';
export const MANDATORY = 'Mandatory';
export const OPTIONAL = 'Optional';
// 2026-12-02: shown as Admin texts (messages.unknownError, messages.failedToSubmit, messages.savedLocally, messages.dataError);
// these stay for the screens still reading them.
export const DATA_ERROR = 'Missing/Invalid Data';
export const UNKNOWN_ERROR = 'Unknown Error Occurred';
export const FAILED_TO_SUBMIT = 'Failed to submit data, Please try again';
export const SAVED_LOCALLY = 'Network is not available. Data saved locally, you can submit later while syncing parameters';

/** models/Status (Kotlin enum, serialized by name). */
export enum Status {
  TO_START = 'TO_START',
  IN_PROGRESS = 'IN_PROGRESS',
  COMPLETED = 'COMPLETED',
  SUBMITTED = 'SUBMITTED',
}

/** EvidenceDataAccessObject.ADDED / SITE_TOUR */
export const EVIDENCE_ADDED = 1;
export const EVIDENCE_SITE_TOUR = 2;

/** models/PhotoInformation: the photos of the older screens, base64 kept in the JSON. */
export type PhotoInformation = {
  photoId: string;
  evidenceId?: string | null;
  photo?: string | null;
  timeStamp?: string | null;
  /** Evidence name */
  name?: string | null;
  latitude?: string | null;
  longitude?: string | null;
  /** 1 added evidence, 2 site tour */
  type: number;
  comment?: string | null;
  /** 2026-12-30 (a site exterior photo): kept after three tries without being confirmed as real; the agency sees it marked. */
  notConfirmedReal?: true | null;
  /** V4 (redesign, SA/SubmitSiteTour only): the site tour section's title; never kept on the phone. */
  section?: string | null;
};

/** PhotoInformation(): UUID + "_" + millis. */
export function newPhotoInformation(randomUuid: () => string): PhotoInformation {
  return { photoId: `${randomUuid()}_${Date.now()}`, type: 0 };
}

export type Participant = { name?: string | null; designation?: string | null };

export type AssessorDetails = { assessorId?: string | null; assessorName?: string | null; userType?: string | null };

export type MSMEProfile = {
  saDate?: string | null;
  zedId?: string | null;
  msmeName?: string | null;
  sectorId?: string | null;
  sectorName?: string | null;
  unitAddress?: string | null;
  email?: string | null;
  phone?: string | null;
  osaScore?: string | null;
  daScore?: string | null;
};

export type ParametersDetails = {
  parameterId?: string | null;
  parameterCode?: string | null;
  /** 2026-12-03 (migration 0126): the number the parameter is shown as (Admin: Masters → Parameters); absent = its code. */
  shownAs?: string | null;
  parameterName?: string | null;
  assigneeName?: string | null;
  assigneeId?: string | null;
  isExcemptedFromSa: boolean;
};

export type Evidences = {
  evidenceId?: string | null;
  evidenceName?: string | null;
  evidenceType?: string | null;
  evidenceUrl?: string | null;
  evidenceReviewReason?: string | null;
  evidenceLocalUri?: string | null;
  isOpened: boolean;
};

export type Option = {
  id: number;
  code?: string | null;
  label?: string | null;
  origionalEvidences?: Evidences[] | null;
  /** V4: the option is a checkpoint of the requirement, answered Yes / Partial / No (checkpoints.ts). */
  checkpoint?: CheckpointInfo | null;
};

/** V4 (server CheckpointAnswers): the Admin's actions needed, the checkpoint's evidences, the earlier answers. */
export type CheckpointInfo = {
  actions: string[];
  evidences: CheckpointEvidence[];
  desktopAnswer?: string | null;
  siteAnswer?: string | null;
  siteActions?: string[] | null;
  siteRemarks?: string | null;
};

export type CheckpointEvidence = { id?: number | null; name?: string | null; mandatory: boolean; uploaded: boolean; verified?: string | null };

/** The site assessor's answer to one checkpoint (Option.id), sent with the parameter. */
/** photoIds (2026-12-04, kept on the phone): the checkpoint's own photos when the Admin listed no evidence for it (up to 5). */
export type CheckpointAnswer = { id: number; answer: string | null; actions: string[]; remarks?: string | null; photoIds?: string[] | null };

export type RequirementDetails = {
  id: string;
  /** The requirement's own code (MsmeRequirements.RequirementCode), its number within the parameter. */
  code?: string | null;
  questionDescription?: string | null;
  moreInfo?: string | null;
  previousSelectedOption?: string | null;
  providedEvidences?: Evidences[] | null;
  msmeOptionId?: string | null;
  msmeComment?: string | null;
  daComment?: string | null;
  msmeOption?: string | null;
  daOption?: string | null;
  daOptionId?: string | null;
  daStatus?: string | null;
  changedOptionId?: string | null;
  addedEvidences?: PhotoInformation[] | null;
  conformance?: string | null;
  changedOption?: string | null;
  options?: Option[] | null;
  comments?: string | null;
  reviewNeeded: boolean;
  /** V4: Yes / Partial / No per checkpoint; the requirement's conformance follows from them. */
  checkpointAnswers?: CheckpointAnswer[] | null;
  /** V4 (redesign): the evidences the Admin lists for the requirement, each answered and photographed at the site (listedEvidence.ts). */
  listedEvidences?: ListedEvidence[] | null;
  /** V4: the site's answer for each listed evidence, sent with the parameter. */
  evidenceChecks?: Array<{ id: number; available: string | null; photoIds: string[] }> | null;
  /** 2026-12-30 (rule 59): a Yes of this requirement (one without checkpoints) needs a remark; absent for an earlier application. */
  remarkForYes?: boolean | null;
  /** 2026-11-08: the Admin's video for the requirement (SA/Login); absent when none. */
  videoUrl?: string | null;
};

/** An evidence the Admin lists for a requirement (SA/Login); `checkpoint` is the option code of the checkpoint it belongs to. */
export type ListedEvidence = {
  id: number;
  name: string;
  mandatory: boolean;
  /** 2026-12-30 (rule 63): it never holds a Yes back; absent for a mandatory one and for an application paid before the rule. */
  optional?: boolean | null;
  checkpoint?: string | null;
  uploaded: boolean;
  verified?: string | null;
  available?: string | null;
  photoIds?: string[] | null;
};

export type AllottedParameters = {
  parameterId?: string | null;
  parameterCode?: string | null;
  /** 2026-12-03 (migration 0126): the number the parameter is shown as (Admin: Masters → Parameters); absent = its code. */
  shownAs?: string | null;
  parameterName?: string | null;
  parameterType?: string | null;
  requirements?: RequirementDetails[] | null;
  /** 0 To Start, 1 In Progress, 2 Completed, 3 Submitted */
  status: number;
  isSelectedToSubmit: boolean;
};

/**
 * 2026-12-03 (migration 0126): a parameter's number on screen: its "Shown as", else its code (e.g. 1 for the sector-specific
 * Leadership parameter coded 26). Display only: the code is what the app sends back.
 */
export const parameterNo = (p: { shownAs?: string | null; parameterCode?: string | null } | null | undefined): string =>
  p?.shownAs?.trim() || p?.parameterCode?.trim() || '';

export const isCompletedOrSubmitted = (p: AllottedParameters) => p.status === COMPLETED || p.status === SUBMITTED;

// Basic information (models/Models.kt)
export type ProductDetails = {
  id: string;
  productName?: string | null;
  exported?: string | null;
  productPhoto?: PhotoData | null;
  productDescriptionPhoto?: PhotoData | null;
} & ProductAnswers;

export type RawMaterialDetails = {
  id: string;
  rawMaterialName?: string | null;
  rawMaterialPercentage?: string | null;
  countryName?: string | null;
};

export type BasicInformation = {
  auditsConducted?: string | null;
  productDetailsList: ProductDetails[];
  domesticCustomers?: string | null;
  internationalCustomers?: string | null;
  rawMaterialImported?: string | null;
  rawMaterialsList: RawMaterialDetails[];
  monthlyManufacturingCapacityUnits?: string | null;
  monthlyManufacturingCapacityValue?: string | null;
  monthlyUtilizationUnits?: string | null;
  monthlyUtilizationValue?: string | null;
  outsourcedProcesses?: string | null;
  energySources: string[];
  sitePhotosSubmitted: boolean;
  status: Status;
  // New (Admin forms, docs/mobile/APP-FORMS.md), kept with the draft on the phone and never sent inside it.
  customAnswers?: Record<string, unknown> | null;
  customFields?: Record<string, unknown> | null;
  formVersion?: string | null;
  omittedFields?: string[] | null;
  optionalFields?: string[] | null;
  /** 2026-12-29: the form filled in asked the details of each product (true) or once for the unit (false). */
  productWise?: boolean | null;
};

export function newBasicInformation(): BasicInformation {
  return { productDetailsList: [], rawMaterialsList: [], energySources: [], sitePhotosSubmitted: false, status: Status.IN_PROGRESS };
}

/** Lists Gson always wrote; guards against older or partial JSON. */
export function normalizeBasicInformation(b: BasicInformation): BasicInformation {
  b.productDetailsList ??= [];
  b.rawMaterialsList ??= [];
  b.energySources ??= [];
  b.sitePhotosSubmitted ??= false;
  b.status ??= Status.IN_PROGRESS;
  return b;
}

// Attendance (models/AttendanceData.kt)
export type AttendanceType = 'LOGIN' | 'LOGOUT';

export type Attendance = {
  selfie?: PhotoData | null;
  comments?: string | null;
  /** Gson Date in the local database: "yyyy-MM-dd'T'HH:mm:ssXXX". */
  time: string;
  attendanceType: AttendanceType;
  isSubmitted: boolean;
  /**
   * 2026-12-04: the selfie this punch took after the server's face check asked for retakes (1 = the first selfie); left out when the
   * app could not check it (offline): the server checks the selfie on arrival either way and stores the result on the punch.
   */
  faceAttempts?: number;
  /**
   * 2026-12-14 (the user: a photo of a screen was accepted): the second selfie of the punch, taken with the head turned slightly.
   * Sent with the punch for the server's liveness check (part `turned`); not shown, and removed from the phone once sent.
   */
  turned?: PhotoData | null;
  /** 2026-12-25: refused by the server, and the assessor chose to close the assessment without it: not tried again at the closing. */
  leftOut?: boolean;
};

export type AttendanceData = { attendanceList: Attendance[] };

/** AssessmentDetails (extends LoginServiceResponse): the sign-in answer, kept and changed on the phone. */
/** 2027-01-02 (rule 73): an answer of the unit's basic information, under its form's own label. */
export type UnitAnswer = { label?: string | null; value?: string | null; items?: string[] | null; photos?: string[] | null };

export type UnitProduct = { name?: string | null; exported?: string | null; photo?: string | null; descriptionPhoto?: string | null; answers?: UnitAnswer[] | null };

/** SA/UnitDetails: the basic information the unit filled, to read only; photos are names (SaApi.unitPhotoUrl). */
export type UnitDetails = {
  filledOn?: string | null;
  sitePhotos?: string[] | null;
  products?: UnitProduct[] | null;
  rawMaterial?: UnitAnswer | null;
  rawMaterials?: { name?: string | null; percentage?: string | null; country?: string | null }[] | null;
  answers?: UnitAnswer[] | null;
};

export type AssessmentDetails = BaseServiceResponse & {
  /** 2027-01-02 (rule 73): the last SA/UnitDetails answer, to read without network; it goes with the case. */
  unitDetails?: UnitDetails | null;
  /** New in V4 (audit C1): the app sign-in token of a successful login; taken out before the answer is stored. */
  appToken?: string | null;
  names?: string[] | null;
  roleId?: number;
  /** 1 Lead Assessor, 2 Assessor */
  userType: number;
  companyProfile?: MSMEProfile | null;
  assessors?: AssessorDetails[] | null;
  inputParameters?: ParametersDetails[] | null;
  allottedParameters?: AllottedParameters[] | null;
  totalEvidences?: Evidences[] | null;
  isOpenMeetingSubmitted: boolean;
  isSelfieSubmitted: boolean;
  isCloseMeetingSubmitted: boolean;
  isSiteTourSubmitted: boolean;
  isBasicInfoSubmitted: boolean;
  allowFinalSubmit: boolean;
  certificationType?: string | null;
  openMeetingParticipants?: Participant[] | null;
  /** captured on the app */
  saBasicInformation?: BasicInformation | null;
  /** sent from the API */
  basicInformation?: BasicInformation | null;
  attendanceData?: AttendanceData | null;
  /** V4 surveillance deployment only (SA login answers it for Silver/Gold surveillance). */
  isSurveillance?: boolean;
  minimumParameters?: number;
  /** 2026-12-29: how often the Master Admin has reset the assessment; absent when never (or from an older server). */
  resetCount?: number | null;
  /** 2026-12-02: the case's parameters (not exempted) and their requirements, for the progress before allocation. */
  caseParameters?: number | null;
  caseRequirements?: number | null;
  /**
   * 2026-12-02 (phone only): parameters the lead re-allocated to another assessor before the opening meeting while this phone
   * held answers for them; the case screen says so.
   */
  reallocatedAway?: string[] | null;
  /** 2026-12-25 (phone only): the host the assessment was opened on; missing on rows stored before (isSurveillance then tells). */
  system?: 'main' | 'surveillance';
  /** 2026-12-25 (phone only): another assessment of the unit waits for this row's unsent work to be synced or cleared. */
  otherCaseWaiting?: boolean;
  /** V4 (redesign): the unit's site tour sections, their photo limits and the team's photos uploaded (siteTour.ts). */
  siteTourSections?: SiteTourSectionInfo[] | null;
  /** 2027-01-02 (rule 77): the photos an evidence takes in this case (listedEvidence.ts photoLimits); none from an older server. */
  evidencePhotoLimits?: { listed?: number | null; free?: number | null } | null;
  /**
   * V4 (2026-11-17, approved): the Admin's assessor final submit checklist (Onsite), ticked before the closing meeting (lead) or
   * the final submission (co-assessor). Missing on assessments downloaded before it existed: nothing is asked then.
   */
  submitChecklist?: SubmitChecklistItem[] | null;
};

export type SubmitChecklistItem = { id: string; text: string };

export type SiteTourSectionInfo = { id?: string | null; no?: number; title?: string | null; hint?: string | null; min?: number; max?: number; uploaded?: number };

/** Requests (service/*). Every request also carries `version` and `deviceInfo` (new). */
export type BaseServiceRequest = { saId: string; zedId: string; certificationType: string };

export type SubmitAssessmentRequest = BaseServiceRequest & {
  latitude?: string | null;
  longitude?: string | null;
  assessmentPhotos?: PhotoInformation[] | null;
  startParticipants?: Participant[] | null;
  endParticipants?: Participant[] | null;
  inputComment?: string | null;
  endComment?: string | null;
  addedEvidences?: PhotoInformation[] | null;
  /** V4 (2026-11-17): the ids of the ticked checklist items (SubmitEndAssessment); left out when no checklist was given. */
  submitChecklist?: string[];
  userType: number;
};

export type SubmitSelfieImageRequest = BaseServiceRequest & { selfieImage?: PhotoInformation | null };

export type ServiceResponse = BaseServiceResponse & { refId?: string | null };

// ----- helpers of AssessmentDetails -----

export function normalizeDetails(d: AssessmentDetails): AssessmentDetails {
  d.userType = Number(d.userType ?? 0);
  for (const k of ['isOpenMeetingSubmitted', 'isSelfieSubmitted', 'isCloseMeetingSubmitted', 'isSiteTourSubmitted', 'isBasicInfoSubmitted', 'allowFinalSubmit'] as const) {
    d[k] = d[k] === true || (d[k] as unknown) === 'true' || (d[k] as unknown) === 1;
  }
  for (const p of d.allottedParameters ?? []) {
    if (!p) continue;
    p.status = Number(p.status ?? 0);
    p.isSelectedToSubmit = !!p.isSelectedToSubmit;
    if (p.parameterId != null) p.parameterId = String(p.parameterId);
    for (const r of p.requirements ?? []) {
      r.id = String(r.id);
      r.reviewNeeded = !!r.reviewNeeded;
      for (const o of r.options ?? []) if (o) o.id = Number(o.id ?? 0);
    }
  }
  for (const p of d.inputParameters ?? []) if (p) p.isExcemptedFromSa = !!p.isExcemptedFromSa;
  if (d.saBasicInformation) normalizeBasicInformation(d.saBasicInformation);
  if (d.basicInformation) normalizeBasicInformation(d.basicInformation);
  d.attendanceData ??= { attendanceList: [] };
  d.attendanceData.attendanceList ??= [];
  return d;
}

/**
 * 2026-11-08: the Admin's requirement videos of a fresh SA/Login answer copied onto the assessment kept on the phone (which
 * is not replaced while in progress): set, changed or removed for each requirement the server sent; the answers stay.
 */
/**
 * 2026-12-02: the lead may re-allocate the parameters until the opening meeting. On an online open, before the meeting, the
 * server's allocation replaces the phone's when it differs: a parameter that stays keeps its work on the phone, a new one comes
 * from the server, a moved one is dropped (its name kept in `reallocatedAway` when the phone held answers for it). The lead's
 * list of every parameter with its assessor (`inputParameters`) is the server's. Answers whether the allocation changed.
 */
export function applyServerAllocation(d: AssessmentDetails, fresh: AssessmentDetails | null | undefined): boolean {
  if (!fresh || d === fresh) return false;
  const serverList = (fresh.allottedParameters ?? []).filter((p): p is AllottedParameters => !!p);
  const phoneList = (d.allottedParameters ?? []).filter((p): p is AllottedParameters => !!p);
  if (phoneList.length > 0 && serverList.length > 0) d.inputParameters = fresh.inputParameters ?? null;
  if (d.isOpenMeetingSubmitted || fresh.isOpenMeetingSubmitted || serverList.length === 0 || phoneList.length === 0) return false;
  const key = (p: AllottedParameters) => String(p.parameterCode ?? p.parameterId ?? '').trim();
  const phone = new Map(phoneList.map(p => [key(p), p]));
  const server = new Set(serverList.map(key));
  if (phone.size === server.size && [...server].every(k => phone.has(k))) return false;
  const worked = (p: AllottedParameters) => p.status !== TO_START || (p.requirements ?? []).some(r => r && !!r.conformance);
  const away = phoneList.filter(p => !server.has(key(p)) && worked(p)).map(p => p.parameterName ?? key(p));
  d.allottedParameters = serverList.map(p => phone.get(key(p)) ?? p);
  d.reallocatedAway = away.length ? away : null;
  return true;
}

/**
 * 2026-12-29 (the user: "reset the assessment in master admin", the agency plans it again): the row on the phone is of the visit
 * before the reset. An older server sends no count.
 */
export function isResetSince(d: AssessmentDetails, fresh: AssessmentDetails): boolean {
  return fresh.resetCount != null && Number(fresh.resetCount) > Number(d.resetCount ?? 0);
}

/**
 * 2026-12-25: the row on the phone is of another assessment of the unit than the server's answer (the row is kept per assessor and
 * unit): another level, the other system (certification / surveillance), or a new application for the same level (its allocation
 * still to be done, or the same parameters with none of the requirement ids). What the row does not tell counts as the same.
 */
export function isAnotherCase(d: AssessmentDetails, fresh: AssessmentDetails): boolean {
  const level = (x: AssessmentDetails) => (x.certificationType ?? '').trim().toLowerCase();
  if (level(d) && level(fresh) && level(d) !== level(fresh)) return true;
  if (d.system && fresh.system ? d.system !== fresh.system : !!d.isSurveillance !== !!fresh.isSurveillance) return true;
  if (isResetSince(d, fresh)) return true;
  if (d.allottedParameters?.length && fresh.allottedParameters == null && fresh.inputParameters?.length) return true;
  const idsByCode = (x: AssessmentDetails) => {
    const out = new Map<string, string[]>();
    for (const p of x.allottedParameters ?? []) {
      const code = String(p?.parameterCode ?? '').trim();
      const ids = (p?.requirements ?? []).filter(r => r?.id != null).map(r => String(r.id));
      if (code && ids.length) out.set(code, ids);
    }
    return out;
  };
  const server = idsByCode(fresh);
  const both = [...idsByCode(d)].filter(([code]) => server.has(code));
  return both.length > 0 && both.every(([code, ids]) => !ids.some(id => server.get(code)!.includes(id)));
}

export function mergeRequirementVideos(d: AssessmentDetails, fresh: AssessmentDetails | null | undefined) {
  if (!fresh || d === fresh) return;
  const videos = new Map<string, string | null>();
  for (const p of fresh.allottedParameters ?? []) for (const r of p?.requirements ?? []) if (r) videos.set(String(r.id), r.videoUrl ?? null);
  // 2026-12-07 (the user): the requirement's text too (shown above its checkpoints), for cases downloaded before the server sent it.
  const texts = new Map<string, string>();
  for (const p of fresh.allottedParameters ?? []) for (const r of p?.requirements ?? []) if (r?.questionDescription?.trim()) texts.set(String(r.id), r.questionDescription.trim());
  for (const p of d.allottedParameters ?? [])
    for (const r of p?.requirements ?? []) {
      const text = r ? texts.get(String(r.id)) : undefined;
      if (r && text) r.questionDescription = text;
      if (!r || !videos.has(String(r.id))) continue;
      const v = videos.get(String(r.id));
      if (v) r.videoUrl = v;
      else delete r.videoUrl;
    }
}

export const isSaBasicInfoSubmitted = (d: AssessmentDetails) => d.isBasicInfoSubmitted || d.saBasicInformation?.status === Status.SUBMITTED;
export const isSaBasicInfoCompleted = (d: AssessmentDetails) => isSaBasicInfoSubmitted(d) || d.saBasicInformation?.status === Status.COMPLETED;

export function areAllParametersCompletedOrSubmitted(d: AssessmentDetails): boolean {
  if (d.allowFinalSubmit) return true;
  return (d.allottedParameters ?? []).every(p => !p || isCompletedOrSubmitted(p));
}

export function areAllParametersSubmitted(d: AssessmentDetails): boolean {
  if (d.allowFinalSubmit) return true;
  return (d.allottedParameters ?? []).every(p => !p || p.status === SUBMITTED);
}

/** setAllParametersToCompleted (it sets SUBMITTED, as the legacy method did). */
export function setAllParametersToCompleted(d: AssessmentDetails) {
  for (const p of d.allottedParameters ?? []) if (p) p.status = SUBMITTED;
}
