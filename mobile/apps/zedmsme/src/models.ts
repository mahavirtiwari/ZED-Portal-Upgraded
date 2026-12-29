/**
 * The MSME code base's models (models/Models.kt, models/ServiceModels.kt, models/elements/Element.kt) with the field
 * names Gson writes. The whole LoginResponse, offline work included, is kept as this JSON in QCI_MSME_DB.LoginData,
 * so the names must stay as they are for data saved by the legacy app to be read after the update.
 */
import { parseLegacyDate, type BaseServiceResponse, type PhotoData, type ProductAnswers } from '@zed/shared';
import { BUILT_IN_BASIC_INFO, validateBasicInformation } from './forms';

/** ZEDX is ZED-X (Administration → Certification Levels): shown once the Admin enables it, with Gold's four steps. */
export type BuiltInLevel = 'Bronze' | 'Silver' | 'Gold' | 'ZEDX';

/**
 * A level code: one of the built-in four, or (2026-11-08, generic levels) a level the Admin added in Administration →
 * Certification Levels (e.g. PLATINUM), which works as ZED-X does. `string & {}` keeps the built-in codes as hints.
 */
export type CertificationType = BuiltInLevel | (string & {});

export const ZEDX: CertificationType = 'ZEDX';

/** Bronze, Silver or Gold: the levels of the legacy app, with their own fields in the status (any case). */
export const isLegacyLevel = (type: string | null | undefined): boolean => ['bronze', 'silver', 'gold'].includes(String(type ?? '').toLowerCase());

/** ZED-X or a level the Admin added (a V4 level): every level other than Bronze, Silver and Gold. */
export const isV4Level = (type: string | null | undefined): boolean => !!type && !isLegacyLevel(type);

/** The same level code, whatever its case. */
export const sameLevel = (a: string | null | undefined, b: string | null | undefined): boolean => !!a && !!b && a.toLowerCase() === b.toLowerCase();

/**
 * The level's name on screen: "ZED-X" for ZEDX and the code of a level the Admin added (the Admin's name when the server
 * gives one); Bronze, Silver and Gold as they are.
 */
export const levelName = (type: CertificationType, adminName?: string | null): string =>
  isLegacyLevel(type) ? type : adminName?.trim() || (sameLevel(type, 'ZEDX') ? 'ZED-X' : type);

export enum Status {
  TO_START = 'TO_START',
  IN_PROGRESS = 'IN_PROGRESS',
  COMPLETED = 'COMPLETED',
  SUBMITTED = 'SUBMITTED',
}

export const YES = 'Yes';
export const NO = 'No';

// ---------- Unit ----------

export type BasicDetails = {
  ApplicationId?: string | null;
  UdyogAadharNo?: string | null;
  OwnerName?: string | null;
  EnterpriseName?: string | null;
  OrganisationType?: string | null;
  OrganisationTypeName?: string | null;
  SocialCategory?: string | null;
  SocialCategoryName?: string | null;
  Gender?: string | null;
  PH?: string | null;
  PanNo?: string | null;
  Address?: string | null;
  State_Id?: string | null;
  state_name?: string | null;
  District_Id?: string | null;
  DISTRICT_NAME?: string | null;
  LG_DT_Code?: string | null;
  PINCode?: string | null;
  MobileNo?: string | null;
  EmailId?: string | null;
  MajorActivity?: string | null;
  MajorActivityName?: string | null;
  EnterpriseType?: string | null;
  EnterpriseTypee?: string | null;
  WhetherProdCommenced?: string | null;
  CommmenceDate?: string | null;
  PreviousEMType?: string | null;
  PreviousEMNumber?: string | null;
  TotalEmp?: string | null;
  InvestmentCost?: string | null;
  Dic_Name?: string | null;
  AppliedDate?: string | null;
  IncorporationDate?: string | null;
};

export type ActivityDetails = {
  ApplicationId?: string | null;
  Activity?: string | null;
  Two_DigitActivity?: string | null;
  Four_DigitActivity?: string | null;
  Five_DigitActivity?: string | null;
  ActivityDetail_Id?: string | null;
};

export type PlantDetails = {
  ApplicationId?: string | null;
  PFlat?: string | null;
  PBuilding?: string | null;
  PRoad?: string | null;
  PArea?: string | null;
  PCity?: string | null;
  PPin?: string | null;
  state_id?: string | null;
  state_name?: string | null;
  DISTRICT_NAME?: string | null;
  LG_DT_Code?: string | null;
  PlantIdNo?: string | null;
  UnitIdNo?: string | null;
  UnitName?: string | null;
  PAddress?: string | null;
};

/** getFormattedDistrictStatePin + getFullAddress ("null" when the address is missing, as Kotlin's string template). */
function fullAddress(address: string | null | undefined, district?: string | null, state?: string | null, pin?: string | null) {
  const blank = (s?: string | null) => s == null || s.trim() === '';
  return (
    String(address ?? 'null') +
    '\n' +
    (blank(district) ? '' : `${district}, `) +
    (blank(state) ? '' : `${state}, `) +
    (blank(pin) ? '' : `${pin}`)
  );
}

export const basicDetailsAddress = (b: BasicDetails) => fullAddress(b.Address, b.DISTRICT_NAME, b.state_name, b.PINCode);
export const plantAddress = (p: PlantDetails) => fullAddress(p.PAddress, p.DISTRICT_NAME, p.state_name, p.PPin);

// ---------- Parameters (elements) ----------

export type Option = {
  code: string;
  id: string;
  label?: string | null;
  subOptions?: Option[] | null;
  image?: string | null;
  /** 2026-12-20 (GetNcDetailsByType): a checkpoint the NC round raised; absent on the others and where not known (all shown). */
  ncRaised?: boolean | null;
  /** 2026-12-21 (with ncRaised): "No" or "Partial", the answer that raised the checkpoint. */
  ncAnswer?: string | null;
  /** 2026-12-21 (with ncRaised): the assessor's own remark on the checkpoint. */
  ncRemarks?: string | null;
  /** 2026-12-21 (migration 0263): the unit's reply the server has for this round (another phone too): comment and number of photos. */
  ncReply?: string | null;
  ncReplyPhotos?: number | null;
  /** 2026-12-21: the reply on this phone (NcReplyScreen): comment, live camera photos and its state (COMPLETED saved, SUBMITTED sent). */
  ncComment?: string | null;
  ncPhotos?: PhotoData[] | null;
  ncStatus?: Status | null;
};

export type Evidence = {
  code: string;
  id: string;
  label?: string | null;
  infoText?: string | null;
  iButton?: string | null;
  status?: Status | null;
  photos?: PhotoData[] | null;
  validationRequired?: boolean;
  available?: boolean | null;
};

export type Requirement = {
  code: string;
  id: string;
  /** 2026-12-20: the requirement's name (GetParametersByType / GetNcDetailsByType); absent from an older server. */
  label?: string | null;
  answerCode?: string | null;
  remarks?: string | null;
  type?: string | null;
  status?: Status | null;
  options?: Option[] | null;
  evidences?: Evidence[] | null;
  photos?: PhotoData[] | null;
  assessorRemarks?: string | null;
  msmeRemarks?: string | null;
  /** 2026-11-08: the Admin's video for the requirement (GetParametersByType / GetNcDetailsByType); absent when none. */
  videoUrl?: string | null;
};

export type Element = {
  code: string;
  id: string;
  /** 2026-12-03 (migration 0126): the number the parameter is shown as (Admin: Masters → Parameters); absent = its code. */
  shownAs?: string | null;
  label?: string | null;
  infoText?: string | null;
  iButton?: string | null;
  subElements?: Element[] | null;
  requirements?: Requirement[] | null;
  status?: Status | null;
};

/**
 * 2026-12-03 (migration 0126): a parameter's number on screen: its "Shown as", else its code (e.g. 1 for the sector-specific
 * Leadership parameter coded 26). Display only: the code and id are what the app sends back.
 */
export const elementNo = (e: { shownAs?: string | null; code?: string | null } | null | undefined): string =>
  e?.shownAs?.trim() || e?.code?.trim() || '';

/** Question.getStatus */
export const requirementStatus = (r: Requirement): Status => r.status ?? Status.TO_START;

// ---------- Basic information ----------

export type ProductDetails = {
  id: string;
  productName?: string | null;
  exported?: string | null;
  productPhoto?: PhotoData | null;
  productDescriptionPhoto?: PhotoData | null;
} & ProductAnswers;

export type ProductDetailsNc = ProductDetails & {
  productId?: string | null;
  productPhotoPath?: string | null;
  productDescriptionPhotoPath?: string | null;
  assessorRemarks?: string | null;
  msmeRemarks?: string | null;
  status?: Status;
};

export type RawMaterialDetails = {
  id: string;
  rawMaterialName?: string | null;
  rawMaterialPercentage?: string | null;
  countryName?: string | null;
};

export type BasicInformation = {
  assessorSelfie?: PhotoData | null;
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
  siteExteriorPhotos: PhotoData[];
  sitePhotosSubmitted: boolean;
  status: Status;
  // New (Admin forms, docs/mobile/APP-FORMS.md), kept with the draft on the phone and never sent inside it:
  /** Answers to the Admin's custom fields by key, as entered. */
  customAnswers?: Record<string, unknown> | null;
  /** On Proceed: the `customFields` and `formVersion` of the submit, the standard keys left out / optional. */
  customFields?: Record<string, unknown> | null;
  formVersion?: string | null;
  omittedFields?: string[] | null;
  optionalFields?: string[] | null;
  /** 2026-12-29: the form filled in asked the details of each product (true) or once for the unit (false). */
  productWise?: boolean | null;
};

export function newBasicInformation(): BasicInformation {
  return {
    productDetailsList: [],
    rawMaterialsList: [],
    energySources: [],
    siteExteriorPhotos: [],
    sitePhotosSubmitted: false,
    status: Status.IN_PROGRESS,
  };
}

/** Lists that a JSON written by Gson always has; guards against older or partial data. */
export function normalizeBasicInformation(b: BasicInformation): BasicInformation {
  b.productDetailsList ??= [];
  b.rawMaterialsList ??= [];
  b.energySources ??= [];
  b.siteExteriorPhotos ??= [];
  b.sitePhotosSubmitted ??= false;
  b.status ??= Status.IN_PROGRESS;
  return b;
}

/** BasicInformation.isValid of the legacy app: the rules of the app's own form. */
export function basicInformationIsValid(b: BasicInformation): boolean {
  return validateBasicInformation(BUILT_IN_BASIC_INFO, b).size === 0;
}

// ---------- Non-conformances ----------

export type NcDetails = BaseServiceResponse & {
  siteExteriorPhotos?: string[] | null;
  assessorRemarksSite?: string | null;
  msmeRemarksSitePhoto?: string | null;
  siteExteriorPhotoData?: PhotoData[] | null;
  sitePhotosSubmitted?: boolean;
  products?: ProductDetailsNc[] | null;
  parameters?: Element[] | null;
  /** NCs on the Admin's "Validation required" Basic Information fields (V4, migration 0080). */
  formFields?: NcFormField[] | null;
  /** 2026-12-21: the last day for the replies (yyyy-MM-dd); absent when not set. */
  ncDueDate?: string | null;
};

/** An NC on a Basic Information field: the unit enters the field again (MsmeController.SubmitNcFormField). */
export type NcFormField = {
  form: string;
  key: string;
  label: string;
  type: string;
  help?: string | null;
  options?: string[] | null;
  assessorRemarks?: string | null;
  /** The answer the assessor found not valid. */
  previousValue?: string | null;
  /** The new answer as the server stored it (several choices: a JSON array; a photo field: a JSON array of photo ids), once answered. */
  value?: string | null;
  answered: boolean;
  /** 2026-12-21: a photo field (`type` "photo"): the most photos (1 to 5); left out for the other types. */
  maxItems?: number | null;
  /**
   * 2026-12-21 (phone only, not from the server): a photo field's new camera photos, kept on the phone until they are sent with
   * Msme/SubmitNcFormFieldPhotos (and after, as what was sent).
   */
  photos?: PhotoData[] | null;
};

/** 2026-12-21: whether an NC field is an Admin's own photo field (answered with new camera photos). */
export const isNcPhotoField = (f: Pick<NcFormField, 'type'>) => f.type === 'photo';

/** 2026-12-21: the most photos of an NC photo field: the server's number, 1 to 5 (1 when absent). */
export function ncFieldMaxPhotos(f: Pick<NcFormField, 'maxItems'>): number {
  const n = Math.trunc(Number(f.maxItems ?? 1));
  return Number.isFinite(n) ? Math.min(5, Math.max(1, n)) : 1;
}

// ---------- Surveillance, remote assessment, final submit ----------

export type SurveillanceData = {
  selfie?: PhotoData | null;
  interiorPhotos: PhotoData[];
  exteriorPhotos: PhotoData[];
  siteTourPhotos: PhotoData[];
};

export const SURVEILLANCE_SELFIE = 'selfie';
export const SURVEILLANCE_INTERIOR = 'interior';
export const SURVEILLANCE_EXTERIOR = 'exterior';
export const SURVEILLANCE_SITE_TOUR = 'sitetour';

export const hasSiteTourPhotos = (s: SurveillanceData) => s.siteTourPhotos.length > 0 && s.siteTourPhotos.every(p => p.photoPath != null);

export type RemoteAssessmentData = {
  representativeName?: string | null;
  representativeDesignation?: string | null;
  selfie?: PhotoData | null;
  siteExteriorPhoto?: PhotoData | null;
  isSelfieSubmitted: boolean;
  /** 2026-11-28 (Admin → App Forms, msme.remoteAssessment): answers to the Admin's own fields, by key. */
  customAnswers?: Record<string, unknown> | null;
  /** 2026-12-29: the level the form is filled in for (left out in data kept by an earlier build). */
  certificationType?: CertificationType | null;
};

/** 2026-12-30 (rule 59): the site tour of a remote assessment as the server last gave it, and the pictures not sent yet. */
export type RemoteTourData = {
  /** The server takes pictures now. */
  open: boolean;
  sections: RemoteTourSection[];
  /** "Other pictures": how many the server has and can take. */
  otherCount: number;
  otherMax: number;
  /** Taken on this phone, to send; `section` is empty for "Other pictures". */
  pictures: Array<{ section: string; photo: PhotoData }>;
};

export type RemoteTourSection = { id: string; title: string; hint?: string | null; min: number; max: number; count: number };

/**
 * 2026-12-29 (the user, rule 33): the Remote Assessment form for this level's case. The app keeps one form, and one that was sent
 * stayed locked, so the next level's (or a renewal's) could not be filled in. The kept form stays while it is this level's;
 * another level's, or one that was sent and that the server does not have for this case, gives way to an empty one.
 */
export function remoteAssessmentFor(kept: RemoteAssessmentData, type: CertificationType, received?: boolean | null): RemoteAssessmentData {
  const otherLevel = kept.certificationType != null && kept.certificationType !== type;
  const otherCase = kept.isSelfieSubmitted && received === false;
  return otherLevel || otherCase ? { isSelfieSubmitted: false, certificationType: type } : { ...kept, certificationType: type };
}

export type FacilitatorAssistanceData = {
  mobileNumber?: string | null;
  email?: string | null;
  selfie?: PhotoData | null;
  isSubmitted: boolean;
};

export type EvidenceFinalSubmitData = {
  financialAssistanceAvailed?: string | null;
  anyDocuments?: string | null;
  documentTypes?: string[] | null;
  isSubmitted: boolean;
};

/** EvidenceFinalSubmitData.isValid */
export function preFinalSubmitIsValid(d: EvidenceFinalSubmitData): boolean {
  if (d.financialAssistanceAvailed === YES) return true;
  if (d.financialAssistanceAvailed === NO) {
    if (d.anyDocuments === NO) return true;
    if (d.anyDocuments === YES && d.documentTypes != null && d.documentTypes.length > 0) return true;
  }
  return false;
}

// ---------- Status ----------

export type CertificationDetails = {
  /** 0 disabled, 1 enabled, 2 view only, 3/4 completed, 5 completed and disabled. */
  status: number;
  nc1Status: number;
  nc1StatusText?: string | null;
  nc2Status: number;
  nc2StatusText?: string | null;
  nc3Status: number;
  nc3StatusText?: string | null;
  nc4Status: number;
  nc4StatusText?: string | null;
  nc5Status: number;
  nc5StatusText?: string | null;
  certificate?: string | null;
  report?: string | null;
  incentives?: string | null;
  basicInformation?: BasicInformation | null;
  parameters?: Element[] | null;
  facilitatorAssistanceData?: FacilitatorAssistanceData | null;
  evidencePreFinalSubmitData?: EvidenceFinalSubmitData | null;
  finalSubmitDone: boolean;
  ncOneDetails?: NcDetails | null;
  ncTwoDetails?: NcDetails | null;
  ncThreeDetails?: NcDetails | null;
  ncFourDetails?: NcDetails | null;
  ncFiveDetails?: NcDetails | null;
  activeNcDetails?: NcDetails | null;
  remoteStatus?: string | null;
  surveillanceStatus?: string | null;
  surveillanceDate?: string | null;
  surveillanceData?: SurveillanceData | null;
  /**
   * "Desktop" or "Site": the level's mode for a V4 level; 2026-11-15 for Bronze, its record's path (a Bronze whose flow has
   * a visit is "Site": Silver's statuses, 4 certified). Not sent by older servers (Bronze then stays Desktop).
   */
  assessmentMode?: string | null;
  /**
   * 2026-12-18 (the user: "whatever admin login said"): the case's own flow (Desktop, Remote, Onsite, DesktopRemote,
   * DesktopOnsite), taken from Admin when it was submitted. Not sent before the case has one, or by older servers.
   */
  assessmentFlow?: string | null;
  /**
   * 2026-12-29: the status of the level's certificate (ACTIVE, UPGRADED, EXPIRED, SUSPENDED, WITHDRAWN), as the portal shows it.
   * Not sent while the level is not certified, or by older servers (the card then says Completed).
   */
  certificateStatus?: string | null;
};

export type MsmeStatus = BaseServiceResponse & {
  bronze?: CertificationDetails | null;
  silver?: CertificationDetails | null;
  gold?: CertificationDetails | null;
  /** New in V4: ZED-X; left out by servers that cannot read it (GetMsmeStatus, Login). */
  zedx?: CertificationDetails | null;
  /**
   * 2026-11-08 (generic levels): every V4 level (ZED-X and the levels the Admin added), with its code, name and mode; left
   * out when there is none. ZED-X's own work stays in `zedx`; the added levels keep theirs here, by code.
   */
  levels?: AppLevelStatus[] | null;
  financialAssistanceStatus: number;
  latestCertification?: string | null;
  dateOfAvail?: string | null;
  joiningRewardAmount?: string | null;
  isCouponUsed?: boolean | null;
  /**
   * 2026-12-29: the joining reward card of My Incentives: false when it is off, or 1 year from the unit's registration is over
   * and it was not used. Left out by older servers (shown as before).
   */
  joiningRewardOn?: boolean | null;
};

/** A V4 level in the status (MsmeStatus.levels): its details with the level's code, name and assessment mode. */
export type AppLevelStatus = CertificationDetails & {
  code: string;
  name?: string | null;
};

export type MsmeDetails = {
  MsmeId?: string | null;
  ZedId?: string | null;
  CertificateNo?: string | null;
  DateOfPledge?: string | null;
  PledgeEmailId?: string | null;
  BasicDetails?: BasicDetails | null;
  ActivityDetails?: ActivityDetails | null;
  PlantDetails?: PlantDetails | null;
  msmeStatus?: MsmeStatus | null;
  msmeSurveillanceStatus?: MsmeStatus | null;
};

export type LoginResponse = BaseServiceResponse & {
  MsmeDetails?: MsmeDetails | null;
  parameters?: Element[] | null;
  remoteAssessmentData: RemoteAssessmentData;
  /** 2026-12-30 (rule 59): the site tours of remote assessments, by certification/surveillance and level. */
  remoteTours?: Record<string, RemoteTourData> | null;
  /** New in V4 (audit C1): the app sign-in token of a successful login; taken out before the answer is stored. */
  appToken?: string | null;
};

/** LoginResponse.getAssociatedId: msmeId + zedId (Kotlin string concatenation, "null" for a missing part). */
export function associatedIdOf(user: LoginResponse | null): string | null {
  if (!user) return null;
  return String(user.MsmeDetails?.MsmeId ?? 'null') + String(user.MsmeDetails?.ZedId ?? 'null');
}

/** 2026-12-18: the steps a level's card and status list show: its case's flow, else the level's (Admin) flow. */
export const caseFlowOf = (status: MsmeStatus | null | undefined, type: CertificationType, levelFlow?: string | null): string | null =>
  certificationDetailsOf(status, type)?.assessmentFlow ?? levelFlow ?? null;

export function certificationDetailsOf(status: MsmeStatus | null | undefined, type: CertificationType): CertificationDetails | null {
  if (!status) return null;
  if (type === 'Bronze') return status.bronze ?? null;
  if (type === 'Silver') return status.silver ?? null;
  if (type === 'Gold') return status.gold ?? null;
  if (type === 'ZEDX') return status.zedx ?? null;
  // 2026-11-08: a level the Admin added, by its code (ZED-X keeps its own `zedx`).
  return (status.levels ?? []).find(l => !sameLevel(l.code, 'ZEDX') && sameLevel(l.code, type)) ?? null;
}

/** The V4 level codes of the status other than ZED-X (the levels the Admin added), in the server's order. */
export const addedLevelCodes = (status: MsmeStatus | null | undefined): string[] =>
  (status?.levels ?? []).map(l => l?.code).filter((c): c is string => isV4Level(c) && !sameLevel(c, 'ZEDX'));

/** Every level the app keeps work for: Bronze, Silver, Gold, ZED-X and the levels the Admin added. */
export const allLevelCodes = (status: MsmeStatus | null | undefined): CertificationType[] => ['Bronze', 'Silver', 'Gold', 'ZEDX', ...addedLevelCodes(status)];

/**
 * The level is assessed at the desktop only: Bronze, and a level the Admin added with the Desktop mode (its statuses are
 * Bronze's: 3 certified). Silver, Gold and ZED-X have the site assessment (4 certified).
 * 2026-11-15: a Bronze whose record has a visit (the server's assessmentMode "Site") has Silver's steps and statuses; a
 * Bronze certified at the desktop stays Desktop whatever the flow is now.
 */
export function isDesktopLevel(type: CertificationType, status: MsmeStatus | null | undefined, modeHint?: string | null): boolean {
  if (sameLevel(type, 'Bronze')) return String(status?.bronze?.assessmentMode ?? '').toLowerCase() !== 'site';
  // 2026-12-18 (Admin review, F3): ZED-X by its case's own flow (the server's zedx.assessmentMode), like Bronze.
  if (sameLevel(type, 'ZEDX')) return String(status?.zedx?.assessmentMode ?? '').toLowerCase() === 'desktop';
  if (isLegacyLevel(type)) return false;
  const mode = (status?.levels ?? []).find(l => sameLevel(l.code, type))?.assessmentMode ?? modeHint;
  return String(mode ?? '').toLowerCase() === 'desktop';
}

/** CertificationDetails.updateStatus: only the server's fields are taken; local work stays. */
function updateStatus(local: CertificationDetails, server: CertificationDetails) {
  // 2026-12-30: submitted before and open for filling in again = a new application (renewal, or again after a rejection): it starts
  // empty and with its own documents. Until now the phone kept it closed as "submitted".
  if (server.status <= 1 && (local.status >= 2 || local.finalSubmitDone)) {
    local.finalSubmitDone = false;
    local.basicInformation = null;
    local.facilitatorAssistanceData = null;
    local.parameters = null;
  }
  local.status = server.status;
  local.nc1Status = server.nc1Status;
  local.nc1StatusText = server.nc1StatusText;
  local.nc2Status = server.nc2Status;
  local.nc2StatusText = server.nc2StatusText;
  local.nc3Status = server.nc3Status;
  local.nc3StatusText = server.nc3StatusText;
  local.nc4Status = server.nc4Status;
  local.nc4StatusText = server.nc4StatusText;
  local.nc5Status = server.nc5Status;
  local.nc5StatusText = server.nc5StatusText;
  local.certificate = server.certificate;
  local.report = server.report;
  local.incentives = server.incentives;
  local.remoteStatus = server.remoteStatus;
  local.surveillanceStatus = server.surveillanceStatus;
  local.surveillanceDate = server.surveillanceDate;
  local.assessmentMode = server.assessmentMode ?? local.assessmentMode;
}

/** MsmeStatus.updateCertificationDetails */
export function updateCertificationDetails(local: MsmeStatus, server: MsmeStatus) {
  if (server.bronze && local.bronze) updateStatus(local.bronze, server.bronze);
  if (server.silver && local.silver) updateStatus(local.silver, server.silver);
  if (server.gold && local.gold) updateStatus(local.gold, server.gold);
  // ZED-X is not in the login answers stored by earlier versions: taken over whole the first time.
  if (server.zedx) {
    if (local.zedx) updateStatus(local.zedx, server.zedx);
    else {
      normalizeCertification(server.zedx);
      local.zedx = server.zedx;
    }
  }
  // 2026-11-08: the V4 levels by code; a level new to this phone is taken over whole, a known one only its statuses.
  for (const level of server.levels ?? []) {
    if (!level?.code) continue;
    local.levels ??= [];
    const known = local.levels.find(l => sameLevel(l.code, level.code));
    if (known) {
      updateStatus(known, level);
      known.name = level.name ?? known.name;
    } else {
      normalizeCertification(level);
      local.levels.push(level);
    }
  }
  local.financialAssistanceStatus = server.financialAssistanceStatus ?? 0;
  local.latestCertification = server.latestCertification;
  local.dateOfAvail = server.dateOfAvail;
  local.joiningRewardAmount = server.joiningRewardAmount;
  local.isCouponUsed = server.isCouponUsed;
  local.joiningRewardOn = server.joiningRewardOn;
}

/**
 * MsmeDetails.updateMsmeSurveillanceStatus: the surveillance round's statuses (GetMsmeStatus of the surveillance host),
 * kept apart from msmeStatus with their own NC replies; later answers only update the statuses.
 */
export function updateMsmeSurveillanceStatus(details: MsmeDetails, status: MsmeStatus) {
  if (details.msmeSurveillanceStatus == null) {
    normalizeStatus(status);
    details.msmeSurveillanceStatus = status;
  } else {
    updateCertificationDetails(details.msmeSurveillanceStatus, status);
  }
}

/** The level's certified status: 3 for a desktop level (Bronze at the desktop), 4 for a site level (2026-11-15: Bronze with a visit too). */
export const certifiedStatus = (type: CertificationType, s: MsmeStatus | null | undefined): number => (isDesktopLevel(type, s) ? 3 : 4);

export const isAnyCertificationCompleted = (s: MsmeStatus) =>
  s.bronze?.status === certifiedStatus('Bronze', s) ||
  s.silver?.status === 4 ||
  s.gold?.status === 4 ||
  s.zedx?.status === certifiedStatus('ZEDX', s) ||
  addedLevelCodes(s).some(code => certificationDetailsOf(s, code)?.status === certifiedStatus(code, s));

export const anyActiveNc = (c: CertificationDetails) =>
  c.nc1Status !== 0 || c.nc2Status !== 0 || c.nc3Status !== 0 || c.nc4Status !== 0 || c.nc5Status !== 0;

export const isCompletedAndDisabled = (c: CertificationDetails) => c.status === 5;
/**
 * Status "1": a surveillance is scheduled. Its data entry is the desktop assessor's (ZED Surveillance app), so the
 * applicant app offers nothing for it.
 */
export const isSurveillanceActive = (c: CertificationDetails) => c.surveillanceStatus === '1';
/** Status "3": an NC of the surveillance round is open; the unit answers it against the surveillance host. */
export const isSurveillanceNcActive = (c: CertificationDetails) => c.surveillanceStatus === '3';
export const parsedSurveillanceDate = (c: CertificationDetails) => parseLegacyDate(c.surveillanceDate);

/** getSurveillanceInfo: created on first use. */
export function surveillanceInfo(c: CertificationDetails): SurveillanceData {
  if (!c.surveillanceData) c.surveillanceData = { selfie: null, interiorPhotos: [], exteriorPhotos: [], siteTourPhotos: [] };
  c.surveillanceData.interiorPhotos ??= [];
  c.surveillanceData.exteriorPhotos ??= [];
  c.surveillanceData.siteTourPhotos ??= [];
  return c.surveillanceData;
}

/** CertificationDetails.setNcDetails */
export function setNcDetails(c: CertificationDetails, nc: NcDetails) {
  if (c.nc1Status === 1) c.ncOneDetails = nc;
  else if (c.nc2Status === 1) c.ncTwoDetails = nc;
  else if (c.nc3Status === 1) c.ncThreeDetails = nc;
  else if (c.nc4Status === 1) c.ncFourDetails = nc;
  else if (c.nc5Status === 1) c.ncFiveDetails = nc;
  c.activeNcDetails = nc;
  if (nc.siteExteriorPhotos != null && nc.siteExteriorPhotos.length > 0 && nc.siteExteriorPhotoData == null) {
    nc.siteExteriorPhotoData = [];
  }
}

// ---------- Normalisation of server data ----------

const str = (v: unknown): string => (v == null ? (v as unknown as string) : String(v));

/** Gson read numeric ids and codes into the String fields of the Kotlin models: do the same. */
export function normalizeElements(list: Element[] | null | undefined): Element[] | null {
  if (!list) return list ?? null;
  for (const e of list) {
    e.id = str(e.id);
    e.code = str(e.code);
    normalizeElements(e.subElements);
    for (const r of e.requirements ?? []) {
      r.id = str(r.id);
      r.code = str(r.code);
      for (const o of r.options ?? []) normalizeOption(o);
      for (const ev of r.evidences ?? []) {
        ev.id = str(ev.id);
        ev.code = str(ev.code);
        ev.validationRequired ??= false;
      }
    }
  }
  return list;
}

function normalizeOption(o: Option) {
  o.id = str(o.id);
  o.code = str(o.code);
  // 2026-12-21: a reply the server already has (sent from this or another phone) counts as sent.
  if (o.ncReply != null && o.ncStatus == null) {
    o.ncStatus = Status.SUBMITTED;
    o.ncComment ??= o.ncReply;
  }
  for (const s of o.subOptions ?? []) normalizeOption(s);
}

function normalizeCertification(c: CertificationDetails | null | undefined) {
  if (!c) return;
  c.status ??= 0;
  for (const k of ['nc1Status', 'nc2Status', 'nc3Status', 'nc4Status', 'nc5Status'] as const) c[k] ??= 0;
  c.finalSubmitDone ??= false;
  if (c.basicInformation) normalizeBasicInformation(c.basicInformation);
  normalizeElements(c.parameters);
}

export function normalizeStatus(s: MsmeStatus | null | undefined) {
  if (!s) return;
  s.financialAssistanceStatus ??= 0;
  normalizeCertification(s.bronze);
  normalizeCertification(s.silver);
  normalizeCertification(s.gold);
  normalizeCertification(s.zedx);
  for (const level of s.levels ?? []) normalizeCertification(level);
}

/** Fills what Gson's defaults would have filled (also for data saved by the legacy app). */
export function normalizeLoginResponse(r: LoginResponse): LoginResponse {
  r.remoteAssessmentData ??= { isSelfieSubmitted: false };
  r.remoteAssessmentData.isSelfieSubmitted ??= false;
  normalizeStatus(r.MsmeDetails?.msmeStatus);
  normalizeStatus(r.MsmeDetails?.msmeSurveillanceStatus);
  normalizeElements(r.parameters);
  return r;
}

export function normalizeNcDetails(nc: NcDetails): NcDetails {
  normalizeElements(nc.parameters);
  for (const p of nc.products ?? []) {
    if (p.productId != null) p.productId = String(p.productId);
    p.status ??= Status.TO_START;
  }
  nc.sitePhotosSubmitted ??= false;
  nc.formFields ??= [];
  return nc;
}

/** A stored answer of an NC field as the input shows it: several choices (a JSON array) as a list. */
export function ncFieldValue(f: NcFormField): unknown {
  const v = f.value;
  if (v == null) return null;
  if ((f.type === 'multiselect' || f.type === 'checkboxes') && v.startsWith('[')) {
    try {
      const list = JSON.parse(v);
      if (Array.isArray(list)) return list.map(String);
    } catch {
      // not a list: shown as text
    }
  }
  return v;
}

/** The evidences of all requirements of all parameters (EvidencesActivity.getEvidencesList). */
export function evidencesOf(c: CertificationDetails | null): Evidence[] {
  const out: Evidence[] = [];
  for (const e of c?.parameters ?? []) for (const r of e.requirements ?? []) out.push(...(r.evidences ?? []));
  return out;
}

/** The requirement each evidence of evidencesOf belongs to (for the requirement's video next to the evidence). */
export function evidenceRequirements(c: CertificationDetails | null): Map<Evidence, Requirement> {
  const out = new Map<Evidence, Requirement>();
  for (const e of c?.parameters ?? []) for (const r of e.requirements ?? []) for (const ev of r.evidences ?? []) out.set(ev, r);
  return out;
}

export function certificationLabel(type: CertificationType, adminName?: string | null): string {
  // R.string.Bronze_Certification / Silver_Certification / Gold_Certification ("Bronze Surveillance" in the surveillance build)
  return `${levelName(type, adminName)} Certification`;
}
