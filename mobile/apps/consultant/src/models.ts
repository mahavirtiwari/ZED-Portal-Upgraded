/**
 * The handholding consultant app's models (ZEDConsultant models/*, service/*) with the field names Gson writes, so the
 * JSON the legacy app kept in its database and the server's requests and answers stay the same.
 */
import type { BaseServiceResponse, PhotoData } from '@zed/shared';

// Constants (database/Constants.java)
/**
 * 2026-12-03 (migration 0126): a parameter's number on screen: its "Shown as", else its code (e.g. 1 for the sector-specific
 * Leadership parameter coded 26). Display only: the code is what the app sends back.
 */
export const parameterNo = (p: { shownAs?: string | null; parameterCode?: string | null } | null | undefined): string =>
  p?.shownAs?.trim() || p?.parameterCode?.trim() || '';

/** "{number}. {name}" for a parameter list (2026-12-03): its number on screen, else just the name. */
export const numberedParameter = (p: { shownAs?: string | null; parameterCode?: string | null; parameterName?: string | null }): string => {
  const no = parameterNo(p);
  const name = p.parameterName ?? '';
  return no ? `${no}. ${name}` : name;
};

export const TO_START = 0;
export const IN_PROGRESS = 1;
export const COMPLETED = 2;
export const SUBMITTED = 3;
export const YES = 'Yes';
export const NO = 'No';
export const PARTIAL = 'Partial';
// The legacy messages (Unknown Error Occurred, Missing/Invalid Data, saved locally...) are Admin texts `messages.*` (content/texts.ts).
/** Section status values compared in the code; the screens show their Admin texts. */
export const NOT_COMPLETED = 'Not completed';
export const IN_PROGRESS_TEXT = 'In Progress';
export const COMPLETED_TEXT = 'Completed';
export const SUBMITTED_TEXT = 'Submitted';
export const BRONZE = 'Bronze';
export const SILVER = 'Silver';
export const GOLD = 'Gold';

/** models/Status (Kotlin enum, serialized by name). */
export enum Status {
  TO_START = 'TO_START',
  IN_PROGRESS = 'IN_PROGRESS',
  COMPLETED = 'COMPLETED',
  SUBMITTED = 'SUBMITTED',
}

/** Utils.getTextStatus */
export function textStatus(status: Status | null | undefined): string | null {
  switch (status) {
    case Status.TO_START:
      return NOT_COMPLETED;
    case Status.IN_PROGRESS:
      return IN_PROGRESS_TEXT;
    case Status.COMPLETED:
      return COMPLETED_TEXT;
    case Status.SUBMITTED:
      return SUBMITTED_TEXT;
    default:
      return null;
  }
}

/** HomeMenuStatus: the status of a dashboard item. */
export type HomeMenuStatus = { status: Status };

/** HomeMenuStatus.getStringStatus */
export function stringStatus(s: HomeMenuStatus | null | undefined): string | null {
  if (!s) return null;
  return s.status === Status.COMPLETED ? COMPLETED_TEXT : s.status === Status.SUBMITTED ? SUBMITTED_TEXT : NOT_COMPLETED;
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
};

/** PhotoInformation(): UUID + "_" + millis. */
export function newPhotoInformation(randomUuid: () => string): PhotoInformation {
  return { photoId: `${randomUuid()}_${Date.now()}`, type: 0 };
}

/** models/PhotoData of this app: the file's path on the server once SubmitPhotos took it. */
export type ConsultantPhoto = PhotoData & { filePath?: string | null; isUploadAttempted?: boolean };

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
  bdsFromDate?: string | null;
  bdsToDate?: string | null;
  hapFromDate?: string | null;
  hapToDate?: string | null;
  address?: string | null;
  districtName?: string | null;
  stateName?: string | null;
  pincode?: string | null;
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
  isOpened: boolean;
};

/** optional (2026-12-30, rule 63): never holds a Yes back; absent for a handholding begun before the rule. */
export type CheckpointEvidence = { name?: string | null; mandatory: boolean; optional?: boolean | null };

/** 2026-11-16: a checkpoint of a requirement (main's questionnaire, migration 0039), answered Yes / Partial / No by the consultant. */
export type CheckpointInfo = {
  /** MsmeOptions.Id: the answer's id. */
  id: number;
  /** The Admin's actions needed for Partial / No; the ticked ones join the Handholding Action Plan. */
  actions: string[];
  /** What to see for Yes; a mandatory one needs a photo on the requirement. */
  evidences: CheckpointEvidence[];
  baselineAnswer?: string | null;
  baselineActions?: string[] | null;
  baselineRemarks?: string | null;
  review1Answer?: string | null;
  review2Answer?: string | null;
  /** 2026-12-15 (migration 0181): the actionable items (baselineActions) marked completed at progress review 1 / 2. */
  review1Done?: string[] | null;
  review2Done?: string[] | null;
};

/**
 * One checkpoint's answer, sent with the baseline and the progress reviews. photoIds (2026-12-04, BDS redesign; kept on the
 * phone, and since rule 63 read by the server): which of the requirement's photos (capturedEvidences) were captured for this checkpoint.
 */
export type CheckpointAnswer = {
  id: number;
  answer: string | null;
  /** The baseline: the actions ticked. 2026-12-15, a progress review: the actionable items marked Completed. */
  actions: string[];
  remarks: string | null;
  photoIds?: string[] | null;
  /** 2026-12-15, a progress review (kept on the phone): the actionable items marked Pending; an item in neither list is not marked. */
  pending?: string[] | null;
};

export type Option = { id: number; code?: string | null; label?: string | null; subOptions?: Option[] | null; checkpoint?: CheckpointInfo | null };

export type RequirementDetails = {
  id: string;
  code?: string | null;
  questionDescription?: string | null;
  options?: Option[] | null;
  conformance?: string | null;
  comments?: string | null;
  reviewNeeded: boolean;
  addedEvidences?: PhotoInformation[] | null;
  capturedEvidences?: ConsultantPhoto[] | null;
  /** Baseline diagnostic study */
  gapsIdentified?: string[] | null;
  /** Handholding action plan */
  plannedActivities?: string[] | null;
  /**
   * V4: the plan as the app last had it from the server (downloaded, or last sent). Sent with the plan so the server keeps
   * what the web added or removed since (SubmitHandholdingActionPlan merges); not shown.
   */
  plannedActivitiesBase?: string[] | null;
  estimatedTimeInDays?: string | null;
  /** Suggestion for technology intervention */
  suggestedTechnologyIntervention?: string[] | null;
  technologyInterventionRationale?: string | null;
  /** Progress review */
  isProposedActivityCompleted?: string | null;
  /** 2026-12-14: at milestone 3, progress review 1's answer (SA/Login); Yes = not asked at review 2. Absent elsewhere. */
  review1ProposedActivity?: string | null;
  /** 2026-11-08: the Admin's video for the requirement (SA/Login); absent when none. */
  videoUrl?: string | null;
  /** 2026-11-16: the plan row (milestone 1's requirement) the checkpoints hang off. */
  planRequirementId?: number | null;
  /** 2026-11-16: the checkpoint answers of the baseline (2026-12-14: the progress reviews no longer answer checkpoints). */
  checkpointAnswers?: CheckpointAnswer[] | null;
  /**
   * 2026-12-30 (rules 59 and 63), in a handholding begun since; absent in an earlier one. True: without checkpoints, and every listed
   * evidence is optional, so Yes needs no photo. False: Yes needs its evidence. Partial and No never need a photo.
   */
  evidenceOptional?: boolean | null;
};

const blank = (s: string | null | undefined) => s == null || s.trim() === '';
const empty = (l: unknown[] | null | undefined) => l == null || l.length === 0;

/** Rule 63: evidences are listed and none of them is needed for a Yes. */
export const optionalOnly = (evidences: readonly CheckpointEvidence[]) => evidences.length > 0 && evidences.every(e => e.optional === true);

/** Rule 63: the requirement may be Yes without a photo: only optional evidences are listed for each checkpoint it answered. */
function yesWithoutPhoto(r: RequirementDetails): boolean {
  const answered = r.checkpointAnswers ?? [];
  if (answered.length === 0) return r.evidenceOptional === true;
  return answered.every(a => optionalOnly(r.options?.find(o => o.checkpoint?.id === a.id)?.checkpoint?.evidences ?? []));
}

/** RequirementDetails validation methods */
export function isBaselineDiagnosticInfoValid(r: RequirementDetails): boolean {
  if (blank(r.conformance)) return false;
  // Rule 63: a photo is asked for Yes only; a handholding begun before the rule asks one for Partial too, as it did.
  const asksPhoto = r.conformance === YES || (r.conformance === PARTIAL && r.evidenceOptional == null);
  if (asksPhoto && empty(r.capturedEvidences) && !yesWithoutPhoto(r)) return false;
  return r.conformance === YES || !empty(r.gapsIdentified);
}

export const isSuggestionForTechnologyInterventionValid = (r: RequirementDetails) =>
  !empty(r.suggestedTechnologyIntervention) && !blank(r.technologyInterventionRationale);

/** 2026-12-17 (the user): the plan is for a requirement answered Partial or No; a Yes needs none (2026-12-26: here too, as on the web). */
export const isHandholdingActionPlanValid = (r: RequirementDetails) =>
  r.conformance === YES || (!empty(r.plannedActivities) && !blank(r.estimatedTimeInDays));

/**
 * 2026-12-26: the action plan's copy of the requirements takes the baseline's answers (the phone's, else what the server sent), and
 * its parameters' statuses follow: one whose requirements are all Yes has nothing to plan. A parameter already sent stays sent.
 */
export function takeBaselineAnswers(d: AssessmentDetails, plan: BaseParametersData): void {
  const answers = new Map<string, string>();
  for (const list of [d.allottedParameters, d.baselineDiagnosticStudyData?.parameters])
    for (const p of list ?? []) for (const r of p?.requirements ?? []) if (r && !blank(r.conformance)) answers.set(String(r.id), r.conformance!);
  for (const p of plan.parameters) {
    if (!p || p.status === SUBMITTED) continue;
    for (const r of p.requirements ?? []) if (r) r.conformance = answers.get(String(r.id)) ?? r.conformance;
    const reqs = p.requirements ?? [];
    if (p.status !== TO_START || (reqs.length > 0 && reqs.every(isHandholdingActionPlanValid))) onRequirementUpdated(p, 'handholdingActionPlan');
  }
}

/** 2026-12-15 (the user: "In case of yes, consultant have to capture the same. In case of no or partial, it will be optional."). */
export const isProgressReviewValid = (r: RequirementDetails) =>
  !blank(r.isProposedActivityCompleted) && (r.isProposedActivityCompleted !== YES || !empty(r.capturedEvidences) || yesWithoutPhoto(r));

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

/** The four milestone screens that work on copies of the allotted parameters. */
export type ParametersModule = 'baselineDiagnostic' | 'handholdingActionPlan' | 'technologyIntervention' | 'progressReview';

/** AllottedParameters.onRequirementUpdated */
export function onRequirementUpdated(p: AllottedParameters, module: ParametersModule) {
  const reqs = p.requirements ?? [];
  if (module === 'handholdingActionPlan') {
    p.status = reqs.every(isHandholdingActionPlanValid) ? COMPLETED : IN_PROGRESS;
    return;
  }
  if (module === 'technologyIntervention') {
    p.status = reqs.every(isSuggestionForTechnologyInterventionValid) ? COMPLETED : IN_PROGRESS;
    return;
  }
  if (module === 'progressReview') {
    p.status = reqs.every(isProgressReviewValid) ? COMPLETED : IN_PROGRESS;
    return;
  }
  if (reqs.every(r => r.conformance == null)) {
    p.status = TO_START;
    return;
  }
  if (reqs.every(r => r.conformance != null && !r.reviewNeeded)) {
    p.status = COMPLETED;
    return;
  }
  p.status = IN_PROGRESS;
}

/** BaseParametersData (HomeMenuStatus with the screen's copy of the parameters). */
export type BaseParametersData = HomeMenuStatus & {
  parameters: AllottedParameters[];
  /**
   * 2026-12-04 (audit M1): what a requirement page holds before its Save (by parameter and requirement), kept on every
   * change so Back or a killed app loses nothing; it comes back when the page opens again and goes once it is saved.
   * Kept beside the parameters, never sent.
   */
  drafts?: Record<string, RequirementDraft> | null;
};

/** A requirement page's entries before its Save (audit M1). */
export type RequirementDraft = {
  conformance?: string | null;
  proposed?: string | null;
  gaps?: string[];
  planned?: string[];
  estimated?: string;
  suggested?: string[];
  rationale?: string;
  remarks?: string;
  answers?: CheckpointAnswer[];
};
/** BaselineDiagnosticStudyData: also the consultant's selfie (progress review). */
export type BaselineDiagnosticStudyData = BaseParametersData & { selfie?: ConsultantPhoto | null };

/** The training screen's entries before its Submit (audit M1). */
export type TrainingDraft = {
  trainingTopic?: string | null;
  trainingDate?: string | null;
  trainingTime?: string | null;
  remarks?: string | null;
  trainingPhoto?: ConsultantPhoto[] | null;
  attendanceSheet?: ConsultantPhoto[] | null;
};

/** ZedTrainingInfo (Training on ZED and Training on Handholding Implementation Plan). */
export type ZedTrainingInfo = HomeMenuStatus & {
  trainingTopic?: string | null;
  trainingDate?: string | null;
  trainingTime?: string | null;
  remarks?: string | null;
  trainingPhoto?: ConsultantPhoto[] | null;
  /**
   * 2026-12-04 (audit M1): what the training screen holds before its Submit, kept on every change so Back or a killed app
   * loses nothing; it comes back when the screen opens again and goes once the training is saved. Never sent.
   */
  draft?: TrainingDraft | null;
  attendanceSheet?: ConsultantPhoto[] | null;
};

export const isTrainingValid = (t: ZedTrainingInfo) =>
  !(blank(t.trainingTopic) || blank(t.trainingDate) || blank(t.trainingTime) || blank(t.remarks) || empty(t.trainingPhoto) || empty(t.attendanceSheet));

// ----- Basic information (models/Models.kt): nine groups, each a BasicInfoParameter with its own status -----

export type BasicInfoParameter = { label: string; status: HomeMenuStatus } & Record<string, unknown>;

/** The groups in their legacy order with their labels (BasicInformation.loadParameters). */
export const BASIC_INFO_GROUPS = [
  ['occupationalSafety', 'Occupational (Workplace) Safety'],
  ['measurementOfTimelyDelivery', 'Measurement of Timely Delivery'],
  ['plannedMaintenanceCalibration', 'Planned Maintenance & Calibration'],
  ['energyManagement', 'Energy Management'],
  ['environmentManagement', 'Environment Management'],
  ['humanResourceManagement', 'Human Resource Management'],
  ['measurementAnalysis', 'Measurement & Analysis'],
  ['naturalResourcesManagement', 'Natural Resources Management'],
  ['financialPerformance', 'Financial Performance (Previous Financial Year)'],
] as const;

export type BasicInfoGroup = (typeof BASIC_INFO_GROUPS)[number][0];

/** EnergyManagement's Parameter (unit and % of total consumption) for each source. */
export const ENERGY_SOURCES = ['electrical', 'solar', 'wind', 'fossilFuel', 'gas', 'others'] as const;

export type BasicInformation = HomeMenuStatus &
  Record<BasicInfoGroup, BasicInfoParameter> & {
    // New (Admin forms, docs/mobile/APP-FORMS.md), kept with the draft on the phone and never sent inside it.
    customAnswers?: Record<string, unknown> | null;
    customFields?: Record<string, unknown> | null;
    formVersion?: string | null;
    omittedFields?: string[] | null;
    optionalFields?: string[] | null;
    /** 2026-12-23: the sections the Admin added have no group: their status, by section key. */
    sectionStatus?: Record<string, { status: HomeMenuStatus }> | null;
    /** The sections of the case's form (one switched off is not waited for). */
    shownSections?: string[] | null;
  };

export function newBasicInformation(): BasicInformation {
  return normalizeBasicInformation({ status: Status.TO_START } as unknown as BasicInformation);
}

/** Groups Gson always wrote (each with its label and status); guards against older or partial JSON. */
export function normalizeBasicInformation(b: BasicInformation): BasicInformation {
  const rec = b as unknown as Record<string, unknown>;
  for (const [key, label] of BASIC_INFO_GROUPS) {
    const g = (rec[key] ??= {}) as BasicInfoParameter;
    g.label ??= label;
    g.status ??= { status: Status.TO_START };
    g.status.status ??= Status.TO_START;
    if (key === 'energyManagement') for (const s of ENERGY_SOURCES) g[s] ??= {};
  }
  b.status ??= Status.TO_START;
  return b;
}

/** A section's status: a standard group keeps its own, a section the Admin added has it in `sectionStatus`. */
export function basicInfoSection(b: BasicInformation, key: string): { status: HomeMenuStatus } {
  if (BASIC_INFO_GROUPS.some(([k]) => k === key)) return b[key as BasicInfoGroup];
  return ((b.sectionStatus ??= {})[key] ??= { status: { status: Status.TO_START } });
}

export const basicInfoGroups = (b: BasicInformation): { status: HomeMenuStatus }[] =>
  b.shownSections?.length ? b.shownSections.map(k => basicInfoSection(b, k)) : BASIC_INFO_GROUPS.map(([key]) => b[key]);

/**
 * BasicInformation.getUpdatedStatus. 2026-12-04 (audit L7): basic information already submitted stays submitted (its
 * groups stay "completed", which turned it back into "completed" each time the list closed).
 */
export function updatedBasicInfoStatus(b: BasicInformation): Status {
  if (b.status === Status.SUBMITTED) return b.status;
  const groups = basicInfoGroups(b);
  b.status = groups.every(g => g.status.status === Status.COMPLETED)
    ? Status.COMPLETED
    : groups.every(g => g.status.status === Status.SUBMITTED)
      ? Status.SUBMITTED
      : Status.IN_PROGRESS;
  return b.status;
}

/** HomeMenuStatus.getStringStatus of the basic information (which first refreshes its status). */
export function basicInfoStringStatus(b: BasicInformation | null | undefined): string | null {
  if (!b) return null;
  updatedBasicInfoStatus(b);
  return stringStatus(b);
}

// Attendance (models/AttendanceData.kt)
export type AttendanceType = 'LOGIN' | 'LOGOUT';

export type Attendance = {
  selfie?: ConsultantPhoto | null;
  comments?: string | null;
  /** Gson Date in the local database (DateFormat.FULL: "Saturday, October 24, 2026 at 7:17:00 PM"). */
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
  turned?: ConsultantPhoto | null;
  /** 2026-12-26: refused by the server, and the consultant chose to close the milestone without it: not tried again at the closing. */
  leftOut?: boolean;
};

export type AttendanceData = { attendanceList: Attendance[] };

/** AssessmentDetails (extends LoginServiceResponse): the sign-in answer, kept and changed on the phone. */
export type AssessmentDetails = BaseServiceResponse & {
  /** New in V4 (audit C1): the app sign-in token of a successful login; taken out before the answer is stored. */
  appToken?: string | null;
  /** 1 Lead Consultant, 2 Consultant */
  userType: number;
  companyProfile?: MSMEProfile | null;
  assessors?: AssessorDetails[] | null;
  inputParameters?: ParametersDetails[] | null;
  allottedParameters?: AllottedParameters[] | null;
  totalEvidences?: Evidences[] | null;
  isOpenMeetingSubmitted: boolean;
  isSelfieSubmitted: boolean;
  isCloseMeetingSubmitted: boolean;
  /**
   * Phone only (2026-12-07, the product owner: "If closing meeting done, you automatically take this as a punch out and open the
   * pop-up for selfie"): the closing meeting (a co-consultant: the final submission) reached the server while today's punch pair
   * was open; the case stays on the phone for that punch out, which then removes it (as milestone 4's punch out).
   */
  milestoneEnded?: boolean;
  /** 2026-12-26 (phone only): another milestone or application of the unit waits for this row's unsent work to be sent or cleared. */
  otherCaseWaiting?: boolean;
  isSiteTourSubmitted: boolean;
  isBasicInfoSubmitted: boolean;
  certificationType?: string | null;
  openMeetingParticipants?: Participant[] | null;
  /** captured on the app */
  saBasicInformation?: BasicInformation | null;
  zedTrainingInfo?: ZedTrainingInfo | null;
  handholdingTraining?: ZedTrainingInfo | null;
  baselineDiagnosticStudyData?: BaselineDiagnosticStudyData | null;
  handholdingActionPlanData?: BaseParametersData | null;
  suggestionForTechnologyIntervention?: BaseParametersData | null;
  progressReview?: BaselineDiagnosticStudyData | null;
  attendanceData?: AttendanceData | null;
  /** 1 to 3: handholding milestones; 4: technology upgradation verification (DFO). */
  milestone: number;
  technologyUpgradationStatus: Status;
  /** V4: the unit's site tour sections (Admin → Site Tour Sections) and the photos the team has uploaded under each. */
  siteTourSections?: { id?: string | null; no?: number; title?: string | null; hint?: string | null; min?: number; max?: number; uploaded?: number; mine?: number | null }[] | null;
  /** 2027-01-02 (rule 77): the photos an evidence takes in this handholding (BaselineScreens photoLimits); none from an older server. */
  evidencePhotoLimits?: { listed?: number | null; free?: number | null } | null;
  /**
   * 2026-12-01 ("Clear data ... not able to take new pictures"): the site tour this consultant had sent was cleared on the
   * phone (Clear data) and is being taken again; when it is synced, it replaces the consultant's earlier photos on the server.
   */
  siteTourRedo?: boolean;
  /**
   * 2026-12-04 (audit M8): the site tour photos the server has already taken, chunk by chunk, while the site tour is being
   * sent; a retry sends only the others. Cleared once the whole tour is sent.
   */
  siteTourSent?: string[] | null;
  /** V4 (2026-12-01): milestone 3's Owner Video Byte is on the server (SA/SubmitOwnerVideo). */
  isOwnerVideoSubmitted?: boolean;
  /** 2026-12-01: milestone 3's Owner Video Byte as captured on the phone (lead only), sent during Sync Data. */
  ownerVideo?: OwnerVideo | null;
  /**
   * 2026-12-04: milestone 1's Handholding Action Plan is finished on the server (on the consultancy web portal or sent from a
   * phone): every requirement of the consultant's allotted parameters has an action (actionPlanFinishedOnServer), read on
   * every online open.
   */
  handholdingActionPlanOnServer?: boolean;
};

/**
 * 2026-12-01 (the approved designs, "Owner Video Byte"): the unit owner's video (at most 1 minute, recorded or chosen from
 * the gallery, kept in filesDir/OwnerVideos), one geo-tagged photograph of the owner, the owner's name and designation, and
 * the points the owner covered. TO_START / IN_PROGRESS while being captured, COMPLETED once attached to milestone 3,
 * SUBMITTED once synced.
 */
export type OwnerVideo = {
  status: Status;
  videoId?: string | null;
  videoPath?: string | null;
  durationMs?: number | null;
  size?: number | null;
  /** Base64 JPEG of a frame (the player's poster). */
  thumbnail?: string | null;
  /** When the video was recorded or chosen (ISO). */
  recordedAt?: string | null;
  photo?: ConsultantPhoto | null;
  name?: string | null;
  designation?: string | null;
  /** The "THE OWNER SHOULD COVER" points ticked, by their index. */
  covered?: number[] | null;
};

/** The design: "Maximum duration 1 minute". */
export const OWNER_VIDEO_MAX_SECONDS = 60;
/** The milestone with the Owner Video Byte (the end of handholding). */
export const OWNER_VIDEO_MILESTONE = 3;
/** The server's limit (Mobile:MaxVideoBytes). */
export const OWNER_VIDEO_MAX_BYTES = 200 * 1024 * 1024;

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
  userType: number;
};

/** SubmitAssessmentRequest.SITE_EXTERIOR_PHOTO / SITE_INTERIOR_PHOTO */
export const SITE_EXTERIOR_PHOTO = 'Site Exterior Photo';
export const SITE_INTERIOR_PHOTO = 'Site Interior Photo';

/** SubmitAssessmentRequest.hasSitePhotos: both site photos (exactly two named so). */
export function hasSitePhotos(r: SubmitAssessmentRequest | null | undefined): boolean {
  return (r?.assessmentPhotos ?? []).filter(p => p?.name === SITE_EXTERIOR_PHOTO || p?.name === SITE_INTERIOR_PHOTO).length === 2;
}

export function requestPhoto(r: SubmitAssessmentRequest | null | undefined, name: string): PhotoInformation | null {
  return (r?.assessmentPhotos ?? []).find(p => p?.name === name) ?? null;
}

/** SubmitAssessmentRequest.removeIfPhotoExists (removes those whose name contains the type, as the legacy loop). */
export function removeIfPhotoExists(r: SubmitAssessmentRequest, photoType: string) {
  r.assessmentPhotos = (r.assessmentPhotos ?? []).filter(p => !(p?.name ?? '').includes(photoType));
}

export type SubmitSelfieImageRequest = BaseServiceRequest & { selfieImage?: PhotoInformation | null };

export type ServiceResponse = BaseServiceResponse & { refId?: string | null };

// ----- helpers of AssessmentDetails -----

export const isLead = (d: AssessmentDetails) => d.userType === 1;
export const isFirstMilestone = (d: AssessmentDetails) => d.milestone === 1;
export const isSecondMilestone = (d: AssessmentDetails) => d.milestone === 2;
export const isThirdMilestone = (d: AssessmentDetails) => d.milestone === 3;
export const isFourthMilestone = (d: AssessmentDetails) => d.milestone === 4;
/**
 * 2026-12-01 (approved): the milestones whose visit has the site tour, as the server (ConsultancySAController.SiteTourMilestones):
 * 1 and 3. Both use the same Admin sections and minimums; each milestone's photos count for it alone.
 */
export const SITE_TOUR_MILESTONES: readonly number[] = [1, 3];
export const isSiteTourMilestone = (d: Pick<AssessmentDetails, 'milestone'> | null | undefined) => !!d && SITE_TOUR_MILESTONES.includes(d.milestone);

const STATUS_VALUES = new Set<string>(Object.values(Status));
const status = (s: unknown): Status => (typeof s === 'string' && STATUS_VALUES.has(s) ? (s as Status) : Status.TO_START);

function normalizeParameters(list: AllottedParameters[] | null | undefined) {
  for (const p of list ?? []) {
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
}

function normalizeMenuStatus<T extends HomeMenuStatus>(s: T | null | undefined): T | null | undefined {
  if (s) s.status = status(s.status);
  return s;
}

/**
 * The downloaded action plan becomes each requirement's base (what the server had), for the merge on the next submit. The
 * plan arrives in the allotted parameters; the action plan screen copies them the first time it opens (moduleData), base
 * included.
 */
export function rememberPlanBase(d: AssessmentDetails): void {
  for (const p of [...(d.allottedParameters ?? []), ...(d.handholdingActionPlanData?.parameters ?? [])]) {
    for (const r of p?.requirements ?? []) if (r) r.plannedActivitiesBase = [...(r.plannedActivities ?? [])];
  }
}

/**
 * 2026-12-04 (the user, as in ZED SA): the lead may allocate again until the opening meeting. On an online open, before the
 * meeting, the server's allocation replaces the phone's when it differs: a parameter that stays keeps its work on the phone,
 * a new one comes from the server, a moved one goes. The lead's list of every parameter with its consultant
 * (`inputParameters`) is the server's. Answers whether the allocation changed.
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
  d.allottedParameters = serverList.map(p => phone.get(key(p)) ?? p);
  return true;
}

/**
 * 2026-11-08: the Admin's requirement videos of a fresh SA/Login answer copied onto the consultancy kept on the phone (not
 * replaced while in progress), in the allotted parameters and the screens' copies of them: set, changed or removed for each
 * requirement the server sent; the answers stay.
 */
export function mergeRequirementVideos(d: AssessmentDetails, fresh: AssessmentDetails | null | undefined): void {
  if (!fresh || d === fresh) return;
  const videos = new Map<string, string | null>();
  for (const p of fresh.allottedParameters ?? []) for (const r of p?.requirements ?? []) if (r) videos.set(String(r.id), r.videoUrl ?? null);
  // 2026-12-07 (the user): the requirement's text too (shown above its checkpoints), for cases downloaded before the server sent it.
  const texts = new Map<string, string>();
  for (const p of fresh.allottedParameters ?? []) for (const r of p?.requirements ?? []) if (r?.questionDescription?.trim()) texts.set(String(r.id), r.questionDescription.trim());
  const lists = [
    d.allottedParameters,
    d.baselineDiagnosticStudyData?.parameters,
    d.handholdingActionPlanData?.parameters,
    d.suggestionForTechnologyIntervention?.parameters,
    d.progressReview?.parameters,
  ];
  for (const list of lists)
    for (const p of list ?? [])
      for (const r of p?.requirements ?? []) {
        const text = r ? texts.get(String(r.id)) : undefined;
        if (r && text) r.questionDescription = text;
        if (!r || !videos.has(String(r.id))) continue;
        const v = videos.get(String(r.id));
        if (v) r.videoUrl = v;
        else delete r.videoUrl;
      }
}

/**
 * 2026-12-26 (as ZED SA): the row on the phone is of another case of the unit than the server's answer (the row is kept per
 * consultant and unit): another milestone, another level, or a new application for the same ones (its allocation still to be done,
 * or the same parameters with none of the requirement ids). What the row does not tell counts as the same.
 */
export function isAnotherCase(d: AssessmentDetails, fresh: AssessmentDetails): boolean {
  if (d.milestone && fresh.milestone && d.milestone !== fresh.milestone) return true;
  const level = (x: AssessmentDetails) => (x.certificationType ?? '').trim().toLowerCase();
  if (level(d) && level(fresh) && level(d) !== level(fresh)) return true;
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

export function normalizeDetails(d: AssessmentDetails): AssessmentDetails {
  d.userType = Number(d.userType ?? 0);
  d.milestone = Number(d.milestone ?? 0);
  for (const k of ['isOpenMeetingSubmitted', 'isSelfieSubmitted', 'isCloseMeetingSubmitted', 'isSiteTourSubmitted', 'isBasicInfoSubmitted'] as const) {
    d[k] = d[k] === true || (d[k] as unknown) === 'true' || (d[k] as unknown) === 1;
  }
  normalizeParameters(d.allottedParameters);
  for (const p of d.inputParameters ?? []) if (p) p.isExcemptedFromSa = !!p.isExcemptedFromSa;
  for (const k of ['baselineDiagnosticStudyData', 'handholdingActionPlanData', 'suggestionForTechnologyIntervention', 'progressReview'] as const) {
    const data = normalizeMenuStatus(d[k]);
    if (data) normalizeParameters((data.parameters ??= []));
  }
  normalizeMenuStatus(d.zedTrainingInfo);
  normalizeMenuStatus(d.handholdingTraining);
  if (d.saBasicInformation) normalizeBasicInformation(normalizeMenuStatus(d.saBasicInformation)!);
  d.technologyUpgradationStatus = status(d.technologyUpgradationStatus);
  d.attendanceData ??= { attendanceList: [] };
  d.attendanceData.attendanceList ??= [];
  return d;
}

const submitted = (s: HomeMenuStatus | null | undefined) => s?.status === Status.SUBMITTED;
const completed = (s: HomeMenuStatus | null | undefined) => s?.status === Status.COMPLETED;

export const isSaBasicInfoSubmitted = (d: AssessmentDetails) => d.isBasicInfoSubmitted || submitted(d.saBasicInformation);
export const isSaBasicInfoCompleted = (d: AssessmentDetails) => isSaBasicInfoSubmitted(d) || completed(d.saBasicInformation);
/**
 * Whether the lead's Basic Information holds the closing meeting back. 2026-12-01 (the user's milestone 2 list): milestone 2
 * has no Basic Information section, so not there (the server never asked for it); the other milestones as before.
 */
export const needsSaBasicInfo = (d: AssessmentDetails) => isLead(d) && !isSecondMilestone(d);
export const isZedTrainingInfoSubmitted = (d: AssessmentDetails) => submitted(d.zedTrainingInfo);
export const isZedTrainingInfoCompleted = (d: AssessmentDetails) => isZedTrainingInfoSubmitted(d) || completed(d.zedTrainingInfo);
export const isBaselineDiagnosticStudySubmitted = (d: AssessmentDetails) => submitted(d.baselineDiagnosticStudyData);
export const isBaselineDiagnosticStudyCompleted = (d: AssessmentDetails) => isBaselineDiagnosticStudySubmitted(d) || completed(d.baselineDiagnosticStudyData);
/**
 * 2026-12-04: the plan of a fresh SA/Login answer is finished (its section shows Completed) when every requirement of the
 * allotted parameters has at least one action (MsmeRequirementBullets 'HandholdingActionPlan', the web's action list);
 * 2026-12-17: one answered Yes needs none.
 */
export function actionPlanFinishedOnServer(fresh: AssessmentDetails | null | undefined): boolean {
  if (!fresh) return false;
  const reqs = (fresh.allottedParameters ?? []).flatMap(p => p?.requirements ?? []).filter((r): r is RequirementDetails => !!r);
  return reqs.length > 0 && reqs.every(r => r.conformance === YES || !empty(r.plannedActivities));
}
export const isHandholdingTrainingSubmitted = (d: AssessmentDetails) => submitted(d.handholdingTraining);
export const isHandholdingTrainingCompleted = (d: AssessmentDetails) => isHandholdingTrainingSubmitted(d) || completed(d.handholdingTraining);
export const isProgressReviewSubmitted = (d: AssessmentDetails) => submitted(d.progressReview);
export const isProgressReviewCompleted = (d: AssessmentDetails) => isProgressReviewSubmitted(d) || completed(d.progressReview);

/** Milestone 3's Owner Video Byte is the lead's (2026-12-01). */
export const needsOwnerVideo = (d: AssessmentDetails) => isLead(d) && d.milestone === OWNER_VIDEO_MILESTONE;
export const isOwnerVideoSubmitted = (d: AssessmentDetails) => !!d.isOwnerVideoSubmitted || d.ownerVideo?.status === Status.SUBMITTED;
export const isOwnerVideoCompleted = (d: AssessmentDetails) => isOwnerVideoSubmitted(d) || d.ownerVideo?.status === Status.COMPLETED;
/** 2026-12-01 (the user's milestone 3 list): no Training on Handholding Implementation Plan at milestone 3; 2026-12-17: the lead's only. */
export const needsHandholdingTraining = (d: AssessmentDetails) => isLead(d) && d.milestone !== 3;

/**
 * AssessmentDetails.allowCloseMeetingSubmission. 2026-12-26 (the user: "optional in mobile app ... mandatory in web login and it has
 * to be completed"): the Handholding Action Plan of milestone 1 no longer holds the closing meeting or the final submission back
 * (it did since 2026-12-04), as the Suggestion for Technology Intervention; the web's final submit asks for it. What the phone
 * holds of them goes before the closing (submissions.submitOptionalParameters).
 */
export function allowCloseMeetingSubmission(d: AssessmentDetails): boolean {
  if (isFirstMilestone(d)) {
    const ok = isBaselineDiagnosticStudySubmitted(d);
    if (!isLead(d)) return ok;
    return ok && d.isOpenMeetingSubmitted && isZedTrainingInfoSubmitted(d) && isSaBasicInfoSubmitted(d) && isHandholdingTrainingSubmitted(d);
  }
  const ok = isProgressReviewSubmitted(d);
  if (!isLead(d)) return ok;
  return (
    ok &&
    d.isOpenMeetingSubmitted &&
    (!needsSaBasicInfo(d) || isSaBasicInfoSubmitted(d)) &&
    (!needsHandholdingTraining(d) || isHandholdingTrainingSubmitted(d)) &&
    (!needsOwnerVideo(d) || isOwnerVideoSubmitted(d))
  );
}

/** AssessmentDetails.allowCloseMeetingCapturing */
export function allowCloseMeetingCapturing(d: AssessmentDetails): boolean {
  if (isFirstMilestone(d)) {
    // ZED Training Info and Basic Info are not required for a co-consultant.
    const ok = isBaselineDiagnosticStudyCompleted(d);
    if (!isLead(d)) return ok;
    return ok && isZedTrainingInfoCompleted(d) && isSaBasicInfoCompleted(d) && isHandholdingTrainingCompleted(d);
  }
  const ok = isProgressReviewCompleted(d);
  if (!isLead(d)) return ok;
  return ok && (!needsHandholdingTraining(d) || isHandholdingTrainingCompleted(d)) && (!needsOwnerVideo(d) || isOwnerVideoCompleted(d));
}

// ----- Technology upgradation (FinancialAssistance, consultancy web site) -----

export type CertificationDetails = {
  Id?: number | null;
  ZedId?: string | null;
  CategoryOfCertificate?: string | null;
  NameOfCertficate?: string | null;
  CertificationAgency?: string | null;
  CertficateNumber?: string | null;
  DateOfIssue?: string | null;
  ValidityOfCertificate?: string | null;
  ExpenditureCertficate?: string | null;
  AgencyOrSupplier?: string | null;
  InvoiceNo?: string | null;
  InvoiceBillDate?: string | null;
  AmountPaid?: string | null;
  AccountNo?: string | null;
  IfscCode?: string | null;
  BranchAddress?: string | null;
  CreatedDate?: string | null;
  SubmittedFrom?: string | null;
  ModeOfPayment?: string | null;
  BankName?: string | null;
  EligibleAmount?: string | null;
  certificationType?: string | null;
  VerificationStatus?: number | null;
  CertificationBodyUserId?: string | null;
  FinancialAssessorId?: string | null;
  ReasonForRejection?: string | null;
  /** 0 pending, 1 accepted, 2 rejected */
  IsApproved?: number | null;
  FinancialAssistanceId?: number | null;
  ReasonForRejectionAgency?: string | null;
  ApproverDateOfReceiptOfPayment?: string | null;
  Comments?: string | null;
  AnyOtherInformation?: string | null;
  EligibleSubsidyPer?: number | null;
  MaxEligibleSubsidy?: number | null;
};

export type FinancialAssistanceDocument = {
  Id?: number | null;
  ZedId?: string | null;
  PhotoId?: string | null;
  Name?: string | null;
  TimeStamp?: string | null;
  PhotoType?: string | null;
  CreatedDate?: string | null;
  CertificationType?: string | null;
  DocumentOpenedTime?: string | null;
  FinancialAssistanceId?: number | null;
  IsVerified?: string | null;
  AssessorRemarks?: string | null;
  SourceOfValidation?: string | null;
  TechnologyCode?: string | null;
  /** On the phone only */
  uploadedAttachments?: ConsultantPhoto[] | null;
  isValidateClicked?: boolean;
};

export type TechnologyDetails = {
  Id?: string | null;
  ZedId?: string | null;
  CertId?: string | null;
  NameOfTheManufaturer?: string | null;
  MakeOrModelName?: string | null;
  DateOfPurchase?: string | null;
  AgencyOrSupplier?: string | null;
  CreatedDate?: string | null;
  SubmittedFrom?: string | null;
  CertificationType?: string | null;
  FinancialAssistanceId?: number | null;
  InvoiceNo?: string | null;
  InvoiceBillDate?: string | null;
  AmountPaid?: string | null;
  EligibleAmount?: string | null;
  ModeOfPayment?: string | null;
  TechDetailsId?: string | null;
  TechnologyCode?: string | null;
  TechnologyName?: string | null;
  MsmeAmountPaid?: number | null;
  /** On the phone only */
  isCompleted?: boolean;
};

/** FinancialAssistanceDetailsResponse: the procedure's tables (Table, Table1, ...). */
export type FinancialAssistanceDetailsResponse = Record<string, unknown[] | undefined> & {
  Table?: CertificationDetails[];
  Table1?: CertificationDetails[];
  Table2?: CertificationDetails[];
  Table3?: FinancialAssistanceDocument[];
  Table4?: FinancialAssistanceDocument[];
  Table5?: FinancialAssistanceDocument[];
  Table10?: TechnologyDetails[];
  Table11?: TechnologyDetails[];
};

export const COPY_OF_CERTIFICATE = 'Copy of Certificate';
export const CA_CERTIFICATE = 'CA certificate of expenditure';
export const COPY_OF_INVOICE = 'Copy of Invoice';
export const COPY_OF_CANCELLED_CHEQUE = 'Copy of Cancelled Cheque';
export const PURCHASED_TECHNOLOGY = 'Purchased Technology';

const sameName = (a: string | null | undefined, b: string) => (a ?? '').toLowerCase() === b.toLowerCase();

export const tu = {
  certificationDetails(r: FinancialAssistanceDetailsResponse, cert: string): CertificationDetails | null {
    const t = cert === BRONZE ? r.Table : cert === SILVER ? r.Table1 : cert === GOLD ? r.Table2 : undefined;
    return t?.[0] ?? null;
  },
  documents(r: FinancialAssistanceDetailsResponse, cert: string): FinancialAssistanceDocument[] | null {
    return (cert === BRONZE ? r.Table3 : cert === SILVER ? r.Table4 : cert === GOLD ? r.Table5 : undefined) ?? null;
  },
  technologies(r: FinancialAssistanceDetailsResponse, cert: string): TechnologyDetails[] | null {
    return (cert === SILVER ? r.Table10 : cert === GOLD ? r.Table11 : undefined) ?? null;
  },
  copyOfCertificate: (r: FinancialAssistanceDetailsResponse, cert: string) => tu.documents(r, cert)?.find(d => sameName(d.Name, COPY_OF_CERTIFICATE)) ?? null,
  copyOfInvoice: (r: FinancialAssistanceDetailsResponse, cert: string, code: string) =>
    tu.documents(r, cert)?.find(d => sameName(d.Name, COPY_OF_INVOICE) && d.TechnologyCode === code) ?? null,
  copyOfCancelledCheque: (r: FinancialAssistanceDetailsResponse, cert: string) => tu.documents(r, cert)?.find(d => sameName(d.Name, COPY_OF_CANCELLED_CHEQUE)) ?? null,
  purchasedTechnology: (r: FinancialAssistanceDetailsResponse, cert: string, code: string) =>
    tu.documents(r, cert)?.find(d => sameName(d.Name, PURCHASED_TECHNOLOGY) && d.TechnologyCode === code) ?? null,
  /** isAnyDocumentRejectedForTechnology */
  isAnyDocumentRejected(r: FinancialAssistanceDetailsResponse, cert: string, code: string): boolean {
    return tu.purchasedTechnology(r, cert, code)?.IsVerified !== YES || tu.copyOfInvoice(r, cert, code)?.IsVerified !== YES;
  },
};

export const shouldAskForAttachments = (d: FinancialAssistanceDocument, code: string) =>
  sameName(d.Name, COPY_OF_CERTIFICATE) ||
  sameName(d.Name, COPY_OF_CANCELLED_CHEQUE) ||
  (sameName(d.Name, COPY_OF_INVOICE) && d.TechnologyCode === code) ||
  (sameName(d.Name, PURCHASED_TECHNOLOGY) && d.TechnologyCode === code);

/** FinancialAssistanceDocument.hasVerificationData */
export function hasVerificationData(d: FinancialAssistanceDocument): boolean {
  if (d.IsVerified !== YES) return !blank(d.IsVerified) && !blank(d.AssessorRemarks);
  return !blank(d.IsVerified);
}

/** FinancialAssistanceDocument.validateVerificationData */
export function validateVerificationData(d: FinancialAssistanceDocument, code: string): boolean {
  if (!hasVerificationData(d)) return false;
  if (d.IsVerified === YES) return !(shouldAskForAttachments(d, code) && empty(d.uploadedAttachments));
  d.uploadedAttachments = [];
  return true;
}

/** CertificationDetails.isAccepted: null while pending. */
export const isAccepted = (c: CertificationDetails) => (c.IsApproved === 0 || c.IsApproved == null ? null : c.IsApproved === 1);

/** Utils.formatToHaveTwoDecimalPlaces */
export function twoDecimals(amount: string | number | null | undefined): string | null {
  if (amount == null || (typeof amount === 'string' && amount.trim() === '')) return null;
  const n = typeof amount === 'number' ? amount : Number(amount);
  return Number.isFinite(n) ? n.toFixed(2) : null;
}
