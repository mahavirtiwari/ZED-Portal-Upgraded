/**
 * The ZED MSME applicant app's calls: the MSME code base's WebService (base mobileapi/msme/, the `retrofit` instance
 * that the Bronze surveillance build left unused), RegistrationWebService (portal Msme/), RemoteWebService
 * (mobileapi/RA/) and PaymentWebService (portal Msme/ and Pay/), with the same paths, field names and multipart
 * shapes as apps/msme. Every request also carries `version` and `deviceInfo`.
 *
 * Bases:
 *   mobileapi/msme/               sign-in, certification steps, NC replies, documents, passwords (Zed.Main.MobileApi MsmeController)
 *   surveillancemobileapi/msme/   the replies to a surveillance round's NCs: GetMsmeStatus, GetNcDetailsByType,
 *                                 SubmitSiteExteriorInfo, SubmitNcProduct, SubmitNcRequirement, FinalSubmit
 *                                 (`surveillance = true`; the legacy `surveillanceNcWebService`, SurveillanceMsmeController)
 *   mobileapi/RA/                 remote assessment
 *   Msme/ and Pay/                portal: registration, payment details, token, zero payment
 *   mobileapi/                    Admin texts and forms of the main system
 *
 * New in V4 (2.0): the Udyam record comes from the server (Msme/LookupUdyam); the old app read the Udyam service
 * itself with a built-in key and showed a SafetyNet captcha (both gone).
 */
import {
  apiBase,
  baseRequest,
  contextFields,
  uploadExtension,
  uploadFileName,
  fileUri,
  gsonJson,
  HttpClient,
  type BaseServiceResponse,
  type AppTextsResponse,
  type Environment,
  type FormDefinition,
  type MultipartField,
  type PhotoData,
  type RequestContext,
} from '@zed/shared';
import type { FeedbackAnswers, FeedbackResponse } from './feedback';
import type { FinancialAssistance } from './financialAssistance';
import type { SchemeAccount, SchemePage, SchemesDashboard, SchemeUpload } from './incentiveSchemes';
import type { BasicInformation, CertificationType, Element, LoginResponse, MsmeStatus, NcDetails, ProductDetailsNc, RemoteTourSection } from './models';

export type EsgField = {
  id: string;
  type: string;
  selected_option?: string | null;
  question: string;
  options?: string[] | null;
  answer?: string | null;
  is_visable?: boolean | string | null;
  dependent_fields?: EsgField[] | null;
};

export type EsgSection = { section_title: string; section_key?: string | null; fields: EsgField[] };

export type EsgResponse = BaseServiceResponse & {
  version?: string;
  user_name?: string;
  certification_type?: string;
  sections: EsgSection[];
};

export type EsgChecklistItem = {
  code: string;
  question: string;
  answer: string;
  ifYesQuestion: string;
  ifYesAnswer: string;
  ifNoQuestion: string;
  ifNoAnswer: string;
  dependentCode0?: string | null;
  dependentVisibilityIf0?: string | null;
  dependentCode1?: string | null;
  dependentVisibilityIf1?: string | null;
};

export type EsgChecklistSubmitDataRequest = {
  version: string;
  userName: string;
  certificationType: string;
  esgChecklist: EsgChecklistItem[];
  socialOhsChecklist: EsgChecklistItem[];
};

export type PaymentDetails = {
  Id: number;
  EnterpriseTypee: string;
  Certification: string;
  AssessmentFee: number;
  Gst: number;
  Total: number;
  Coupon?: number | null;
  AssessmentFeeAfterCoupon?: number | null;
  GstAfterCoupon?: number | null;
  TotalAfterCoupon?: number | null;
  SubsidyPer?: number | null;
  SubsidyAmount?: number | null;
  GstAfterSubsidy?: number | null;
  ApplicantContributionAfterSubsidy?: number | null;
  Tds15?: number | null;
  Tds75?: number | null;
  NetPaybleTds15?: number | null;
  NetPaybleTds75?: number | null;
  IsActive?: boolean | null;
  SpecialCategory?: string | null;
  SubsidyPercentage?: number | null;
  Subsidy?: number | null;
  SubsidyLabel?: string | null;
  /** Handholding fee rows (SP_CONSULTANCY_MSME_GET_PAYMENT_DETAILS): the milestone, a state subsidy's label, and "pay all at milestone 1". */
  MileStone?: number | string | null;
  StateSubsidyLabel?: string | null;
  /** The state whose subsidy it is (2026-12-24: any state the Admin switched on), in capitals. */
  StateName?: string | null;
  PayAllAtMilestone1?: boolean | number | string | null;
};

/**
 * 2026-11-15: Msme/AppReportLink. The report is a page of the portal (docs/designs/reports-html.html); the app's sign-in
 * token is no web sign-in, so the portal answers the page's address with a signed token valid for 10 minutes.
 */
export type ReportLinkResponse = BaseServiceResponse & { url?: string | null };
/** 2026-12-21: Msme/SubmitNcFormFieldPhotos' answer: the stored photo ids (the field's new answer, in order). */
export type NcFormFieldPhotosResponse = BaseServiceResponse & { photoIds?: string[] | null };

export type PaymentDetailsResponse = BaseServiceResponse & {
  WithCoupon?: PaymentDetails[] | null;
  WithOutCoupon?: PaymentDetails[] | null;
  CouponStatus?: Array<{ IsCouponUsed?: number | null }> | null;
  /**
   * 2026-12-03: the Admin's joining reward switch (Master → Payments): Enabled 0 while it is switched off (the portal then
   * also sends no WithCoupon row, which hides the reward in apps built before this). Missing (an older portal): on.
   */
  JoiningReward?: Array<{ Enabled?: number | null }> | null;
};

export type ProfileRow = Record<string, string | number | null | undefined>;
export type AppProfileResponse = BaseServiceResponse & { Msme?: ProfileRow | null; BasicInfo?: ProfileRow | null; RegisteredEmail?: string | null };
export type UdyamActivity = { Activity: string; Two_DigitActivity: string; Four_DigitActivity: string; Five_DigitActivity: string };
export type EditHistoryRow = { Id: number; At: string; Channel: string; Action: string; Result: string; Message?: string | null; Data?: string | null };
export type EditHistoryResponse = BaseServiceResponse & { Total?: number; PageNo?: number; PageSize?: number; Rows?: EditHistoryRow[] | null };

export type VerifyGstinResponse = BaseServiceResponse & { PanMatches?: boolean; GstinPan?: string | null; UdyamPan?: string | null };

/** A unit found by findAccounts: the ZED ID is partly hidden (ZEDM•••123); no e-mail address. */
export type FoundUnit = { Ref: string; UnitName: string; District: string; State: string; ZedId: string };
export type FindAccountsResponse = BaseServiceResponse & { Units?: FoundUnit[] | null };
export type SendResetLinkResponse = BaseServiceResponse & { MaskedEmail?: string | null };

export type PaymentTokenRequest = {
  PaymentRefId: string;
  ZedId: string;
  Certification: string;
  Amount: string;
  UseCoupon: string;
  UnitGstin?: string | null;
  Gst?: string | null;
  TdsDeductible?: string | null;
  Tds?: string | null;
  Tan?: string | null;
  /**
   * New (2026-11-21), handholding milestone 1 only (ConsultancyPay/GetToken and SubmitZeroPaymentDetails; required there):
   * "Did any Consultant Organisation assist you?" "Yes"/"No", and with "Yes" the organisation's user id.
   */
  AssistedByCo?: string | null;
  AssistedCoId?: string | null;
};

export type PaymentHashResponse = BaseServiceResponse & {
  requestHash: string;
  orderId: string;
  merchantId: string;
  accessCode: string;
  amount: string;
  /** V4: the CCAvenue SDK environment of the server's gateway (app_live or app_staging). */
  paymentEnvironment?: string | null;
};

export type ParametersResponse = BaseServiceResponse & { parameters?: Element[] | null };
/** Msme/AppCertificationStatus: the status page's fields (SP_MSME_GET_DETAILS), null when a step is not reached. */
/**
 * 2026-12-18 (Admin review): the values of the {{placeholders}} in the Admin texts, from the Admin's settings: `common`
 * (DesktopCertified, VisitNote, RewardAmount) and per level code (Level, Parameters, the unit's Fee once signed in).
 */
export type TextValues = { common?: Record<string, string> | null; levels?: Record<string, Record<string, string>> | null };
export type TextValuesResponse = BaseServiceResponse & TextValues;
export type CertificationStatusResponse = BaseServiceResponse & { certification?: string; steps?: Record<string, string | null> };
export type RemoteAssessmentStatusResponse = BaseServiceResponse & {
  assementDate?: string | null;
  allowCalling?: boolean;
  /** 2026-12-29: the form of this level's current case has arrived (left out when the server does not know). */
  selfieSubmitted?: boolean | null;
};
/**
 * 2026-12-04: Msme/AppNcHelp on the portal (sign-in token): the help on the open NC, as the web's NC section shows it. Only what
 * the Admin entered (no video, purpose, actions or templates: left out); none for Bronze.
 */
export type NcHelpVideo = { kind: 'youtube' | 'file' | 'page'; src: string };
export type NcHelpTemplate = { id: number; name: string; fileType: string; fileName: string };
export type NcHelpCheckpoint = {
  optionCode: string;
  text: string;
  answer: 'No' | 'Partial';
  remarks?: string | null;
  whatToDo: string[];
  templates: NcHelpTemplate[];
};
export type NcHelpRequirement = {
  sectionCode: string;
  requirementCode: string;
  requirementName?: string | null;
  purpose?: string | null;
  video?: NcHelpVideo | null;
  checkpoints: NcHelpCheckpoint[];
};
export type NcHelpResponse = BaseServiceResponse & { help?: { certification: string; ncCount: number; requirements: NcHelpRequirement[] } | null };

/** Msme/LookupUdyam: the fields of the Udyam record the app shows, and the plants and activities to choose from. */
export type UdyamRecord = Record<string, string | null | undefined>;
export type UdyamLookupResponse = BaseServiceResponse & {
  BasicDetails?: UdyamRecord | null;
  Plants?: UdyamRecord[] | null;
  Activities?: UdyamRecord[] | null;
};

/** Msme/FinalSubmit (RegistrationRequest): the server registers from its own Udyam lookup; these identify the choice. */
export type RegistrationRequest = {
  DateOfPledge: string;
  PledgeEmailId: string;
  RegistrationType: 'UDYAM';
  RegistrationFrom: 'Android';
  BasicDetails: UdyamRecord;
  PlantDetails: UdyamRecord;
  ActivityDetails: UdyamRecord;
  /** 2026-12-03: the contact person of the e-mail screen (its e-mail is PledgeEmailId); older builds sent none. */
  ContactPersonName?: string;
  ContactPersonDesignation?: string;
  ContactPersonMobile?: string;
};

/** GetMyDocuments (DocumentsResponse). */
/** Level (2026-12-03): set on the Certification Requirements PDFs the portal lists first, the level's code (Bronze, ZEDX ...). */
export type GuidelineDocument = { DocumentName?: string | null; DocumentPath?: string | null; OrderNo?: number | string | null; Level?: string | null };
export type CertificateLinks = {
  Pledge?: string | null;
  Bronze?: string | null;
  Silver?: string | null;
  Gold?: string | null;
  /** New in V4: ZED-X's certificate once certified. */
  ZEDX?: string | null;
  /** 2026-11-08 (generic levels): the certificate of every level the Admin added, under its code (e.g. PLATINUM). */
  [code: string]: string | null | undefined;
};
/** New in V4: a level the Admin has enabled (portal api/public/levels; Administration → Certification Levels). */
export type PublicLevel = {
  code: string;
  name: string;
  description?: string | null;
  comment?: string | null;
  /** The portal's address of the Admin's logo (relative), or null. */
  logoUrl?: string | null;
  validityMonths?: number | null;
  fee?: number | null;
  /** "Desktop" (Bronze's statuses) or "Site" (Gold's). */
  assessmentMode?: string | null;
  /** 2026-11-14: Desktop | Remote | Onsite | DesktopRemote | DesktopOnsite: the level's steps (Admin → Certification Levels). */
  assessmentFlow?: string | null;
};

/**
 * New in V4: a built-in incentive card as the Admin set it (Admin → Incentives → Main Dashboard Cards); `card` is
 * JOINING_REWARD, FINANCIAL_ASSISTANCE, HANDHOLDING, TECHNOLOGY_UPGRADATION or another code.
 */
export type PublicBuiltInIncentiveCard = {
  card: string;
  title?: string | null;
  highlight?: string | null;
  /** Simple HTML. */
  details?: string | null;
  active: boolean;
};
/** New in V4: an incentive the Admin shows on the dashboard (one extra card each, in the server's order). */
export type PublicIncentive = {
  id: number;
  title?: string | null;
  highlight?: string | null;
  /** Simple HTML. */
  details?: string | null;
  department?: string | null;
  contactPerson?: string | null;
  email?: string | null;
  mobileNo?: string | null;
  /** http(s) only (filtered by the server). */
  webLink?: string | null;
  videoLink?: string | null;
  applicableForBronze?: boolean;
  applicableForSilver?: boolean;
  applicableForGold?: boolean;
};
/** New in V4: portal api/public/incentive-cards (no sign-in). Both lists are empty when the portal cannot answer. */
export type PublicIncentiveCards = {
  builtIn: PublicBuiltInIncentiveCard[];
  incentives: PublicIncentive[];
};

/** 2026-11-25: Msme/AppIncentiveSchemes… (the web's api/msme/incentive-schemes with the sign-in token). */
export type SchemesDashboardResponse = BaseServiceResponse & { dashboard?: SchemesDashboard | null };
export type SchemePageResponse = BaseServiceResponse & { page?: SchemePage | null };
export type SchemeUploadResponse = BaseServiceResponse & { upload?: SchemeUpload | null };

export type DocumentsResponse = BaseServiceResponse & {
  Guidelines?: GuidelineDocument[] | null;
  Certificates?: CertificateLinks[] | null;
};

/** OkHttp asRequestBody media types of the legacy uploads. */
function filePart(name: string, photo: PhotoData, fileName: string): MultipartField {
  return { name, file: { uri: fileUri(photo.photoPath ?? ''), name: fileName, type: photo.isPdf ? 'application/pdf' : 'image/*' } };
}

/** A form's values as sent: a cleared value (null) as "" so that it reaches the server (postJson leaves nulls out). */
const sent = (values: Record<string, string | null>) => Object.fromEntries(Object.entries(values).map(([k, v]) => [k, v ?? '']));

/** The upload copy of a photo: the base64 cleared (`it.photo = null`) before its JSON goes into the form. */
const metadata = (p: PhotoData) => gsonJson({ ...p, photo: null });

/** An agency an applicant assisted by a ZED Facilitator may choose (2026-11-14). */
export interface FacilitatorAgency {
  userId: string;
  userName: string;
}

export interface FacilitatorAgenciesResponse extends BaseServiceResponse {
  agencies?: FacilitatorAgency[] | null;
}

/** New (2026-11-21): a Consultant Organisation the unit may name at the handholding milestone 1 payment (active, purchase order not used up). */
export interface ConsultantOrganisation {
  userId: string;
  userName: string;
}

export interface ConsultantOrganisationsResponse extends BaseServiceResponse {
  organisations?: ConsultantOrganisation[] | null;
}

/** New (2026-11-21): a handholding level of the unit (ConsultancyPay/GetHandholdingStatus), as the web page evaluates it. */
export interface HandholdingLevel {
  /** Silver, Gold or ZEDX. */
  certification: string;
  /** The name shown (ZED-X for ZEDX). */
  name: string;
  milestonesStarted: number;
  /** The milestone the next payment is for (1-3). */
  nextMilestone: number;
  canPay: boolean;
  /** Why the next milestone cannot be paid now. */
  refusal?: string | null;
  /** A milestone waiting for the unit's acceptance. */
  awaitingAcceptance?: number | null;
  /** 2026-12-17: the unit can apply now or has a milestone running (the three cards are always listed). */
  enabled?: boolean | null;
  /** 2026-12-17: NotStarted, InProgress, Completed or Locked. */
  phase?: 'NotStarted' | 'InProgress' | 'Completed' | 'Locked' | null;
  /** 2026-12-17: why a level is closed: bronze, certified, zedx, taken (with lockWith, lockOpensAt) or busy (with lockWith). */
  lockCode?: string | null;
  /** 2026-12-29: the server's sentence when the unit's certificate closes the level ("Your Silver certificate is suspended. ..."). */
  lockReason?: string | null;
  /** The level taken (taken) or running (busy), as named. */
  lockWith?: string | null;
  /** taken: the certificate at which the level opens again. */
  lockOpensAt?: string | null;
  /** The unit's certified level (Bronze, Silver, Gold, ZEDX), else null. */
  certifiedLevel?: string | null;
  /** Earlier rounds of this level (Gold taken at Bronze, then again at Silver), whose reports stay readable. */
  earlierRounds?: number | null;
}

export interface HandholdingStatusResponse extends BaseServiceResponse {
  levels?: HandholdingLevel[] | null;
}

/**
 * "Accept Milestone n" (2026-11-21): Started = one payment for all milestones, the next milestone has started; Pay = open the
 * payment of nextMilestone; Completed = the level's three milestones are done.
 */
export interface AcceptMilestoneResponse extends BaseServiceResponse {
  message?: string | null;
  next?: 'Completed' | 'Started' | 'Pay' | null;
  nextMilestone?: number | null;
}

/** 2026-12-16: the accept / reject screen of a milestone (ConsultancyPay/MilestoneDecision). */
export interface MilestoneDecisionResponse extends BaseServiceResponse {
  levelName?: string | null;
  milestoneName?: string | null;
  /** The milestone waits for the unit's acceptance. */
  waiting?: boolean | null;
  /** Where the OTP goes (the contact person's e-mail); null when none is registered. */
  otpEmail?: string | null;
  /** The Admin's reasons in use (Admin → Milestone Rejection Reasons). */
  reasons?: Array<{ id: string; text: string }> | null;
  maxRemarks?: number | null;
}

export interface MilestoneOtpResponse extends BaseServiceResponse {
  message?: string | null;
  sentTo?: string | null;
}

export interface RejectMilestoneResponse extends BaseServiceResponse {
  message?: string | null;
}

export type MilestoneAction = 'accept' | 'reject';

/** Msme/GetRemoteSiteTour. */
export type RemoteSiteTourResponse = BaseServiceResponse & {
  open?: boolean;
  sections?: RemoteTourSection[] | null;
  otherCount?: number;
  otherMax?: number;
};

export class MsmeApi {
  readonly http: HttpClient;
  /** The portal site (pledge certificate, Msme/ViewStatus). */
  readonly site: string;
  private readonly msme: string;
  private readonly surveillanceMsme: string;
  private readonly remote: string;
  private readonly portalMsme: string;
  private readonly pay: string;
  private readonly consultancyPay: string;
  private readonly host: string;

  constructor(env: Environment, private readonly ctx: () => RequestContext, http?: HttpClient) {
    this.http = http ?? new HttpClient();
    this.site = env.baseUrl + '/';
    this.msme = apiBase(env, 'mobileapi/msme/');
    this.surveillanceMsme = apiBase(env, 'surveillancemobileapi/msme/');
    this.remote = apiBase(env, 'mobileapi/RA/');
    this.portalMsme = apiBase(env, 'Msme/');
    this.pay = apiBase(env, 'Pay/');
    this.consultancyPay = apiBase(env, 'ConsultancyPay/');
    this.host = apiBase(env, 'mobileapi/');
  }

  /** New in V4 (docs/mobile/ZEDX-MSME-APP.md): the levels the Admin has enabled, with name, description and logo. */
  getPublicLevels() {
    return this.http.getJson<PublicLevel[]>(this.site + 'api/public/levels');
  }

  /** 2026-12-18: the values of the texts' {{placeholders}} before sign-in (portal api/public/text-values). */
  getPublicTextValues() {
    return this.http.getJson<TextValues>(this.site + 'api/public/text-values');
  }

  /** 2026-12-18: the signed-in unit's values of the texts' {{placeholders}} (Msme/AppTextValues on the portal). */
  getTextValues() {
    return this.http.getJson<TextValuesResponse>(this.portalMsme + 'AppTextValues', { keepSession: true });
  }

  /** New in V4: the incentive cards the Admin manages (Admin → Incentives → Main Dashboard Cards), no sign-in. */
  getPublicIncentiveCards() {
    return this.http.getJson<PublicIncentiveCards>(this.site + 'api/public/incentive-cards');
  }

  /** The full address of a level's logo (`logoUrl` is relative to the portal). */
  levelLogoUrl(logoUrl: string) {
    return /^https?:\/\//i.test(logoUrl) ? logoUrl : this.site + logoUrl.replace(/^\/+/, '');
  }

  /** New in V4 (docs/mobile/APP-TEXTS.md): the Admin texts of this host's system. */
  getTexts() {
    return this.http.getJson<AppTextsResponse>(this.host + 'Content/Texts');
  }

  /** New in V4 (docs/mobile/APP-FORMS.md): the Basic Information form as the Admin set it. */
  getFormDefinition(form: string, unit?: { zedId: string; certificationType: string }) {
    // 2026-12-29: with the unit, the form as its case was paid with it (the details of each product on a new case).
    const of = unit ? `&zedId=${encodeURIComponent(unit.zedId)}&certificationType=${encodeURIComponent(unit.certificationType)}` : '';
    return this.http.getJson<FormDefinition>(this.host + 'Forms/Definition?form=' + encodeURIComponent(form) + of);
  }

  private req<T extends object>(userName: string, fields: T) {
    return baseRequest(this.ctx(), userName, fields);
  }

  /** The NC calls' base: the main system's, or the surveillance host's for a surveillance round's NCs. */
  private ncBase(surveillance: boolean) {
    return surveillance ? this.surveillanceMsme : this.msme;
  }

  /** LoginRequest(username, password, zedId = username): the applicant signs in with the ZED ID and password only. */
  login(username: string, password: string) {
    return this.http.postJson<LoginResponse>(this.msme + 'login', this.req(username, { password, zedId: username }));
  }

  /**
   * GetMsmeStatus: the certification statuses (pull to refresh, after a payment); `surveillance`: the surveillance
   * round's, from the surveillance host (NonConformancesActivity.handleSurveillanceFlow).
   */
  getMsmeStatus(username: string, surveillance = false) {
    return this.http.postJson<MsmeStatus>(this.ncBase(surveillance) + 'GetMsmeStatus', this.req(username, {}));
  }

  /** GetMyDocuments: `{ zedId }` only (a Map in the legacy code, no version). */
  getMyDocuments(zedId: string) {
    return this.http.postJson<DocumentsResponse>(this.msme + 'GetMyDocuments', { zedId });
  }

  /**
   * A document of My Documents, or the pledge certificate (`pledge`), with the sign-in token (Msme/AppDocument on the
   * portal). `path` is the address GetMyDocuments answers; V4 no longer serves those as public files.
   */
  documentUrl(path: string) {
    return this.portalMsme + 'AppDocument?path=' + encodeURIComponent(path);
  }

  /**
   * New in V4: the status steps behind a certification card's VIEW DETAILS, with the sign-in token
   * (Msme/AppCertificationStatus on the portal; the legacy app showed the unsigned Msme/ViewStatus page in a WebView).
   */
  getCertificationStatus(certification: CertificationType) {
    return this.http.getJson<CertificationStatusResponse>(this.portalMsme + 'AppCertificationStatus?certification=' + encodeURIComponent(certification));
  }

  /**
   * 2026-12-17: the address of a handholding milestone's report page (Msme/AppReportLink?milestone=n), signed for 10 minutes;
   * `round`: an earlier round of the level (Gold taken at Bronze, then again at Silver).
   */
  getMilestoneReportLink(certification: string, milestone: number, round?: number) {
    const q = `certification=${encodeURIComponent(certification)}&milestone=${milestone}` + (round ? `&round=${round}` : '');
    return this.http.getJson<ReportLinkResponse>(this.portalMsme + 'AppReportLink?' + q, { keepSession: true });
  }

  /**
   * 2026-11-15: the address of the certification's report page, signed for 10 minutes (Msme/AppReportLink on the portal,
   * with the sign-in token); "View Report" opens it in the browser, where Download PDF saves it on the phone.
   */
  getReportLink(certification: CertificationType) {
    // 2026-12-01: a refused token never signs the user out here (AppTokenRefusedError; the screen renews it and asks again).
    return this.http.getJson<ReportLinkResponse>(this.portalMsme + 'AppReportLink?certification=' + encodeURIComponent(certification), {
      keepSession: true,
    });
  }

  /**
   * 2026-12-04: the help on the open NC of a level (Msme/AppNcHelp on the portal, sign-in token): `surveillance` for a
   * surveillance round's NC. A refused token never signs the user out here (AppTokenRefusedError; renewed and asked again).
   */
  getNcHelp(certification: CertificationType, surveillance: boolean) {
    return this.http.getJson<NcHelpResponse>(
      this.portalMsme + 'AppNcHelp?certification=' + encodeURIComponent(certification) + '&surveillance=' + (surveillance ? 'true' : 'false'),
      { keepSession: true },
    );
  }

  /** 2026-12-04: a suggested template of the open NC (Msme/AppNcSample, downloaded with the sign-in token). */
  ncSampleUrl(certification: CertificationType, surveillance: boolean, templateId: number) {
    return (
      this.portalMsme +
      'AppNcSample?certification=' + encodeURIComponent(certification) +
      '&surveillance=' + (surveillance ? 'true' : 'false') +
      '&evidenceId=' + encodeURIComponent(String(templateId))
    );
  }

  /**
   * New 2026-12-01 (Msme/RenewToken on the mobile host): a new sign-in token for the current one while that one is valid
   * there. Asked once when the portal refuses the token for a certificate or report (a token issued before the portal could
   * read the mobile host's tokens); `{ status: "0" }` otherwise, never the "sign-in has expired" text.
   */
  renewToken() {
    // 2026-12-01: the renewal never waits for a renewal of its own (HttpClient.useTokenRenewal).
    return this.http.postJson<BaseServiceResponse & { appToken?: string | null }>(this.msme + 'RenewToken', {}, { noTokenRenewal: true });
  }

  // ----- Financial Assistance (FinAssistanceViewModel) -----

  /** SubmitFinancialPhotos: `zedId` and the files of one upload field, named photoId + extension. */
  submitFinancialPhotos(zedId: string, photos: PhotoData[]) {
    return this.http.postMultipart<BaseServiceResponse>(this.msme + 'SubmitFinancialPhotos', [
      { name: 'zedId', value: zedId },
      ...contextFields(this.ctx()),
      ...photos.map(p => filePart('files', p, p.photoId + uploadExtension(p))),
    ]);
  }

  /** SubmitFinancialData: the claim as JSON (the photos' metadata without base64). */
  submitFinancialData(claim: FinancialAssistance) {
    const strip = (list: PhotoData[]) => list.map(p => ({ ...p, photo: null }));
    return this.http.postJson<BaseServiceResponse>(this.msme + 'SubmitFinancialData', {
      ...claim,
      CertificationDetails: { ...claim.CertificationDetails, Photos: strip(claim.CertificationDetails.Photos) },
      ExpenditureDetails: {
        ...claim.ExpenditureDetails,
        Photos: strip(claim.ExpenditureDetails.Photos),
        InvoicePhotos: strip(claim.ExpenditureDetails.InvoicePhotos),
      },
      AccountDetails: { ...claim.AccountDetails, Photos: strip(claim.AccountDetails.Photos) },
    });
  }

  /** Incentive/DetailsMobile: the incentives page (a WebView in the legacy app, the browser here). */
  get incentivesUrl() {
    return this.site + 'Incentive/DetailsMobile';
  }

  // ----- Registration (portal Msme/, no sign-in) -----

  lookupUdyam(udyamNumber: string, mobileNo: string) {
    return this.http.postJson<UdyamLookupResponse>(this.portalMsme + 'LookupUdyam', { udyamNumber, mobileNo });
  }

  validatePlantAndActivity(UdyogAadharNo: string, PlantIdNo: string, TwoDigitActivity: string) {
    return this.http.postJson<BaseServiceResponse>(this.portalMsme + 'ValidatePlantAndActivity', { UdyogAadharNo, PlantIdNo, TwoDigitActivity });
  }

  sendPledgeEmailOtp(email: string) {
    // 2026-11-25: the same 6-digit OTP as the web registration (builds before this got 4 characters).
    return this.http.postJson<BaseServiceResponse>(this.portalMsme + 'SendPledgeEmailOtp', { email, otpDigits: 6 });
  }

  /** 2026-12-15: the contact person's e-mail checked when its box is left (an assessor's e-mail is refused there, not at the pledge). */
  checkPledgeEmail(email: string) {
    return this.http.postJson<BaseServiceResponse>(this.portalMsme + 'CheckPledgeEmail', { email });
  }

  verifyPledgeEmailOtp(email: string, otp: string) {
    return this.http.postJson<BaseServiceResponse>(this.portalMsme + 'VerifyPledgeEmailOtp', { email, otp });
  }

  register(request: RegistrationRequest) {
    return this.http.postJson<BaseServiceResponse>(this.portalMsme + 'FinalSubmit', request);
  }

  getParametersByType(username: string, certificationType: CertificationType) {
    return this.http.postJson<ParametersResponse>(this.msme + 'GetParametersByType', this.req(username, { certificationType }));
  }

  /**
   * @GET("GetEsgChecklist"). 2026-12-04: with the unit's ZED ID and certification type the server leaves out the questions the
   * Admin limited to other levels, sectors or NIC sectors (and, as for every call, the disabled ones).
   */
  getEsgChecklist(zedId?: string | null, certificationType?: string | null) {
    const query = zedId && certificationType
      ? `?zedId=${encodeURIComponent(zedId)}&certificationType=${encodeURIComponent(certificationType)}` : '';
    return this.http.getJson<EsgResponse>(this.msme + 'GetEsgChecklist' + query);
  }

  submitEsgChecklist(request: EsgChecklistSubmitDataRequest) {
    const ctx = this.ctx();
    return this.http.postJson<BaseServiceResponse>(this.msme + 'SubmitEsgChecklist', {
      ...request,
      ...(ctx.deviceInfo ? { deviceInfo: ctx.deviceInfo } : {}),
    });
  }

  /** New: `customFields` and `formVersion` next to `basicInformation` (docs/mobile/APP-FORMS.md "What to send"). */
  submitBasicInfo(
    username: string,
    certificationType: CertificationType,
    basicInformation: BasicInformation,
    form?: { customFields: Record<string, unknown>; formVersion: string; productWise?: boolean },
  ) {
    return this.http.postJson<BaseServiceResponse>(
      this.msme + 'SubmitBasicInformation',
      this.req(username, { certificationType, basicInformation, ...(form ?? {}) }),
    );
  }

  /** @Multipart SubmitEvidenceV2: text parts and the file in `file_data` (its own file name). */
  submitEvidence(username: string, certificationType: string, evidenceId: string, photo: PhotoData, isFirst: boolean, isLast: boolean) {
    return this.http.postMultipart<BaseServiceResponse>(this.msme + 'SubmitEvidenceV2', [
      { name: 'userName', value: username },
      { name: 'certificationType', value: certificationType },
      { name: 'evidenceId', value: evidenceId },
      { name: 'photo', value: metadata(photo) },
      { name: 'isFirst', value: String(isFirst) },
      { name: 'isLast', value: String(isLast) },
      ...contextFields(this.ctx()),
      filePart('file_data', photo, uploadFileName(photo)),
    ]);
  }

  /**
   * @Multipart SubmitFacilitatorDetails (restored 2026-11-08): the ZED Facilitator who assisted the unit, checked by the server
   * against the trained facilitators (SP_INSERT_FACILITATOR_DETAILS); the selfie is optional. Before FinalSubmit, whose
   * agency allotment uses the facilitator.
   */
  submitFacilitatorDetails(username: string, certificationType: string, phoneNumber: string, email: string) {
    return this.http.postMultipart<BaseServiceResponse>(this.msme + 'SubmitFacilitatorDetails', [
      { name: 'userName', value: username },
      { name: 'certificationType', value: certificationType },
      { name: 'phoneNumber', value: phoneNumber },
      { name: 'email', value: email },
      ...contextFields(this.ctx()),
    ]);
  }

  /** SubmitPhotos: userName, certificationType and `files` named photoId + extension. */
  submitPhotos(username: string, certificationType: string, photos: PhotoData[]) {
    return this.http.postMultipart<BaseServiceResponse>(this.msme + 'SubmitPhotos', [
      { name: 'userName', value: username },
      { name: 'certificationType', value: certificationType },
      ...contextFields(this.ctx()),
      ...photos.map(p => filePart('files', p, p.photoId + uploadExtension(p))),
    ]);
  }

  /**
   * FinalSubmit (BaseCertificationRequest): the documents of a level, and the close of its NC replies (`surveillance`:
   * of the surveillance round's NC, on the surveillance host).
   */
  finalSubmit(username: string, certificationType: string, surveillance = false, facilitatorAgencyId?: string | null) {
    // 2026-11-14: with the agency the applicant chose when a ZED Facilitator assisted it (the case is allotted to it).
    return this.http.postJson<BaseServiceResponse>(
      this.ncBase(surveillance) + 'FinalSubmit',
      this.req(username, { certificationType, ...(facilitatorAgencyId ? { facilitatorAgencyId } : {}) }),
    );
  }

  /** 2026-11-14: the agencies the applicant may choose for the level (Msme/GetFacilitatorAgencies). */
  getFacilitatorAgencies(username: string, certificationType: string) {
    return this.http.postJson<FacilitatorAgenciesResponse>(this.msme + 'GetFacilitatorAgencies', this.req(username, { certificationType }));
  }

  getNcDetails(username: string, certificationType: string, ncCount: number, surveillance = false) {
    return this.http.postJson<NcDetails>(this.ncBase(surveillance) + 'GetNcDetailsByType', this.req(username, { certificationType, ncCount }));
  }

  /** NcSitePhotosSubmitRequest: JSON with the photos (base64 filled in) and the MSME remarks. */
  submitNcSitePhotos(username: string, certificationType: string, photos: PhotoData[], msmeRemarks: string, surveillance = false) {
    return this.http.postJson<BaseServiceResponse>(
      this.ncBase(surveillance) + 'SubmitSiteExteriorInfo',
      this.req(username, { certificationType, photos, msmeRemarks }),
    );
  }

  /** SubmitNcFormField (main system only): the new answer to an NC on a Basic Information field. */
  submitNcFormField(username: string, certificationType: string, form: string, key: string, value: unknown) {
    return this.http.postJson<BaseServiceResponse>(this.msme + 'SubmitNcFormField', this.req(username, { certificationType, form, key, value }));
  }

  /**
   * 2026-12-21 (the user: own photo fields can be "Validation required"): SubmitNcFormFieldPhotos (main system only), the new
   * camera photos for an NC on an Admin's own photo field: multipart userName, certificationType, form, key and the photos as
   * `files` (1 to the field's maxItems), named photoId + extension. The server stores them under its own ids (`photoIds`), which
   * become the field's new answer; a refusal is `status` "0" with the reason.
   */
  submitNcFormFieldPhotos(username: string, certificationType: string, form: string, key: string, photos: PhotoData[]) {
    return this.http.postMultipart<NcFormFieldPhotosResponse>(this.msme + 'SubmitNcFormFieldPhotos', [
      { name: 'userName', value: username },
      { name: 'certificationType', value: certificationType },
      { name: 'form', value: form },
      { name: 'key', value: key },
      ...contextFields(this.ctx()),
      ...photos.map(p => filePart('files', p, p.photoId + uploadExtension(p))),
    ]);
  }

  /** SubmitNcProduct: productDetailsNc as JSON (photos without base64) and both photos in `files`. */
  submitNcProduct(username: string, certificationType: string, product: ProductDetailsNc, surveillance = false) {
    const photos = [product.productPhoto, product.productDescriptionPhoto].filter((p): p is PhotoData => p != null);
    const json = gsonJson({
      ...product,
      productPhoto: product.productPhoto ? { ...product.productPhoto, photo: null } : null,
      productDescriptionPhoto: product.productDescriptionPhoto ? { ...product.productDescriptionPhoto, photo: null } : null,
    });
    return this.http.postMultipart<BaseServiceResponse>(this.ncBase(surveillance) + 'SubmitNcProduct', [
      { name: 'userName', value: username },
      { name: 'certificationType', value: certificationType },
      { name: 'productDetailsNc', value: json },
      ...contextFields(this.ctx()),
      ...photos.map(p => filePart('files', p, p.photoId + uploadExtension(p))),
    ]);
  }

  /** SubmitNcRequirement: one photo per request, `file_data` with its own file name. */
  submitNcRequirement(
    username: string,
    certificationType: string,
    requirementId: string,
    requirementCode: string,
    photo: PhotoData,
    isFirst: boolean,
    isLast: boolean,
    msmeRemarks: string | null | undefined,
    surveillance = false,
  ) {
    const fields: MultipartField[] = [
      { name: 'userName', value: username },
      { name: 'certificationType', value: certificationType },
      { name: 'requirementId', value: requirementId },
      { name: 'requirementCode', value: requirementCode },
      { name: 'photo', value: metadata(photo) },
      { name: 'isFirst', value: String(isFirst) },
      { name: 'isLast', value: String(isLast) },
    ];
    if (msmeRemarks != null) fields.push({ name: 'msmeRemarks', value: msmeRemarks });
    fields.push(...contextFields(this.ctx()), filePart('file_data', photo, uploadFileName(photo)));
    return this.http.postMultipart<BaseServiceResponse>(this.ncBase(surveillance) + 'SubmitNcRequirement', fields);
  }

  /**
   * 2026-12-21 (migration 0263): SubmitNcCheckpoint, the reply to one raised checkpoint: one live camera photo per request, as
   * SubmitNcRequirement, with the comment (`msmeRemarks`); the last photo completes the reply.
   */
  submitNcCheckpoint(
    username: string,
    certificationType: string,
    requirementId: string,
    optionCode: string,
    photo: PhotoData,
    isFirst: boolean,
    isLast: boolean,
    comment: string | null | undefined,
    surveillance = false,
  ) {
    const fields: MultipartField[] = [
      { name: 'userName', value: username },
      { name: 'certificationType', value: certificationType },
      { name: 'requirementId', value: requirementId },
      { name: 'optionCode', value: optionCode },
      { name: 'photo', value: metadata(photo) },
      { name: 'isFirst', value: String(isFirst) },
      { name: 'isLast', value: String(isLast) },
    ];
    if (comment != null) fields.push({ name: 'msmeRemarks', value: comment });
    fields.push(...contextFields(this.ctx()), filePart('file_data', photo, uploadFileName(photo)));
    return this.http.postMultipart<BaseServiceResponse>(this.ncBase(surveillance) + 'SubmitNcCheckpoint', fields);
  }

  changePassword(request: { userName: string; oldPassword: string; newPassword: string }) {
    return this.http.postJson<BaseServiceResponse>(this.msme + 'ChangePassword', this.req(request.userName, request));
  }

  resetPassword(userName: string) {
    return this.http.postJson<BaseServiceResponse>(this.msme + 'ResetPassword', this.req(userName, {}));
  }

  // ----- Enterprise Profile and Edit History, as on the web (portal Msme/App*, sign-in token; 2026-11-07) -----

  getProfile() {
    return this.http.getJson<AppProfileResponse>(this.portalMsme + 'AppProfile');
  }

  getProfileActivities() {
    return this.http.getJson<BaseServiceResponse & { Activities?: UdyamActivity[] | null }>(this.portalMsme + 'AppActivities');
  }

  updateProfileActivity(fiveDigitActivity: string) {
    return this.http.postJson<BaseServiceResponse>(this.portalMsme + 'AppActivity', { fiveDigitActivity });
  }

  /**
   * 2026-12-15 (the user: documents listed though not uploaded): of the My Documents paths, the ones the portal cannot serve
   * (not in its storage); the screen leaves those rows out. Portal Msme/AppDocumentsMissing, the app token.
   */
  getMissingDocuments(paths: string[]) {
    return this.http.postJson<BaseServiceResponse & { Missing?: string[] | null }>(this.portalMsme + 'AppDocumentsMissing', { paths }, { keepSession: true });
  }

  sendEmailOtp(email: string) {
    return this.http.postJson<BaseServiceResponse & { SentTo?: string }>(this.portalMsme + 'AppEmailOtp', { email });
  }

  verifyEmailOtp(otp: string) {
    return this.http.postJson<BaseServiceResponse & { Email?: string }>(this.portalMsme + 'AppEmailVerify', { otp });
  }

  getEditHistory(pageNo: number, pageSize = 20) {
    return this.http.getJson<EditHistoryResponse>(this.portalMsme + `AppEditHistory?pageNo=${pageNo}&pageSize=${pageSize}`);
  }

  // ----- Feedback (2026-12-03, the product owner approved the Feedback module): mobileapi/msme, the app token -----

  /** The cards waiting for an answer, each with its step's form (2026-12-09: no tickets). */
  getFeedback(username: string) {
    return this.http.postJson<FeedbackResponse>(this.msme + 'GetFeedback', this.req(username, {}));
  }

  /** The answers to one card, question key by question key (2026-12-09: the step's form). */
  submitFeedback(username: string, id: number, answers: FeedbackAnswers) {
    return this.http.postJson<BaseServiceResponse>(this.msme + 'SubmitFeedback', this.req(username, { id, answers }));
  }

  /** "Not now" on a card (it can still be answered from the mail's link). */
  // ----- Incentive schemes, as on the web (portal Msme/AppIncentiveSchemes, sign-in token; 2026-11-25) -----

  private scheme(code: string, rest = '') {
    return this.portalMsme + 'AppIncentiveSchemes/' + encodeURIComponent(code) + rest;
  }

  /** The tiles of My Incentives: the Admin's schemes, the Financial Assistance and Technology Upgradation cards' schemes. */
  getIncentiveSchemes() {
    return this.http.getJson<SchemesDashboardResponse>(this.portalMsme + 'AppIncentiveSchemes');
  }

  /** One scheme's page: the form, the unit, the claim window, the application and its history. */
  getIncentiveScheme(code: string) {
    return this.http.getJson<SchemePageResponse>(this.scheme(code));
  }

  /** Starts (or returns) the application of the open claim window. */
  startSchemeDraft(code: string) {
    return this.http.postJson<SchemePageResponse>(this.scheme(code, '/Draft'), {});
  }

  /** A plain section's values (a cleared value is sent empty, not left out). */
  saveSchemeSection(code: string, section: string, values: Record<string, string | null>) {
    return this.http.postJson<SchemePageResponse>(this.scheme(code, '/Section'), { section, values: sent(values) });
  }

  /** An "Add more" item (index = the number of items: a new one). */
  saveSchemeItem(code: string, section: string, index: number, pick: string | null, values: Record<string, string | null>) {
    return this.http.postJson<SchemePageResponse>(this.scheme(code, '/Item'), { section, index, pick, values: sent(values) });
  }

  removeSchemeItem(code: string, section: string, index: number) {
    return this.http.postJson<SchemePageResponse>(this.scheme(code, '/RemoveItem'), { section, index });
  }

  /** One document of a field (or the cancelled cheque: section "_bank", field "cheque"): the photo or PDF taken on the phone. */
  uploadSchemeDocument(code: string, section: string, item: number, field: string, photo: PhotoData) {
    return this.http.postMultipart<SchemeUploadResponse>(this.scheme(code, '/Document'), [
      { name: 'section', value: section },
      { name: 'item', value: String(item) },
      { name: 'field', value: field },
      {
        name: 'file',
        file: { uri: fileUri(photo.photoPath ?? ''), name: uploadFileName(photo), type: photo.isPdf ? 'application/pdf' : 'image/jpeg' },
      },
    ]);
  }

  /** The address of one of the unit's scheme documents (Msme/AppIncentiveSchemes/{code}/File), downloaded with the token. */
  schemeDocumentUrl(code: string, name: string) {
    return this.scheme(code, '/File?name=' + encodeURIComponent(name));
  }

  submitScheme(code: string, body: { account: SchemeAccount | null; cheque: string[]; unitConfirmed: boolean; declaration: boolean }) {
    return this.http.postJson<SchemePageResponse>(this.scheme(code, '/Submit'), body);
  }

  submitSchemeCorrection(code: string, body: { account: SchemeAccount | null; cheque: string[] | null }) {
    return this.http.postJson<SchemePageResponse>(this.scheme(code, '/Correction'), body);
  }

  /**
   * New (2026-11-07): the Contact ZED page the web portal links to (Admin -> Links, else the portal's setting), from the
   * portal's public /api/config; the ZED contact page when it cannot be read.
   */
  async contactUrl(): Promise<string> {
    const fallback = 'https://zed.msme.gov.in/contact-us';
    try {
      const c = await this.http.getJson<{ contactUrl?: string | null; links?: { contact?: string | null } | null }>(this.site + 'api/config');
      const url = c.links?.contact || c.contactUrl;
      return url && /^https:\/\//i.test(url) ? url : fallback;
    } catch {
      return fallback;
    }
  }

  /** New (2026-11-07): the payment page's GSTIN check, as the web's (format, Protean, PAN of the GSTIN vs the Udyam PAN). */
  verifyGstin(certification: string, gstin: string) {
    return this.http.postJson<VerifyGstinResponse>(this.portalMsme + 'AppVerifyGstin', { certification, gstin });
  }

  /** "PAN Mismatch Detected": the Udyam PAN becomes the PAN of the verified GSTIN. */
  correctPan(certification: string, gstin: string, pan: string) {
    return this.http.postJson<BaseServiceResponse>(this.portalMsme + 'AppCorrectPan', { certification, gstin, pan });
  }

  /** New (2026-11-07): "Forgot password" by ZED ID, PAN or e-mail on the portal: the units found, each with an opaque Ref. */
  findAccounts(by: 'zedid' | 'pan' | 'email', value: string) {
    return this.http.postJson<FindAccountsResponse>(this.portalMsme + 'FindAccounts', { by, value });
  }

  /** The reset link for the unit picked from findAccounts; the answer names the e-mail, partly hidden. */
  sendResetLink(reference: string) {
    return this.http.postJson<SendResetLinkResponse>(this.portalMsme + 'SendResetLink', { reference });
  }

  // ----- Remote assessment (mobileapi/RA/) -----

  /**
   * RA/SubmitSelfie. 2026-11-28: the Remote Assessment form of Admin → App Forms (msme.remoteAssessment): fields the Admin
   * left out are not sent, the Admin's own answers go in `customFields` with `formVersion`, and the photos of the Admin's
   * repeating entries in `customPhotos`.
   */
  submitSelfie(
    username: string,
    certificationType: string,
    body: {
      photo?: PhotoData | null;
      representativeName?: string | null;
      representativeDesignation?: string | null;
      siteExteriorPhoto?: PhotoData | null;
      customFields?: Record<string, unknown>;
      formVersion?: string;
      customPhotos?: PhotoData[];
    },
  ) {
    return this.http.postJson<BaseServiceResponse>(this.remote + 'SubmitSelfie', this.req(username, { certificationType, ...body }));
  }

  checkAssessment(username: string, certificationType: string) {
    return this.http.postJson<RemoteAssessmentStatusResponse>(this.remote + 'CheckAssessment', this.req(username, { certificationType }));
  }

  /** 2026-12-30 (rule 59): the site tour sections of a remote assessment and what the server has; `open`: pictures can be sent. */
  getRemoteSiteTour(username: string, certificationType: string, surveillance: boolean) {
    return this.http.postJson<RemoteSiteTourResponse>(this.ncBase(surveillance) + 'GetRemoteSiteTour', this.req(username, { certificationType }));
  }

  /** One picture of the site tour; no section: "Other pictures". The same picture sent again is answered as saved. */
  submitRemoteSiteTourPhoto(username: string, certificationType: string, surveillance: boolean, section: string | null, photo: PhotoData) {
    return this.http.postJson<BaseServiceResponse>(this.ncBase(surveillance) + 'SubmitRemoteSiteTourPhoto', this.req(username, { certificationType, section, photo }));
  }

  // ----- Portal payment -----

  getPaymentDetailsByType(certification: string, zedId: string) {
    return this.http.postJson<PaymentDetailsResponse>(this.portalMsme + 'GetPaymentDetailsByType', { certification, zedId });
  }

  getPaymentToken(request: PaymentTokenRequest) {
    return this.http.postJson<PaymentHashResponse>(this.pay + 'GetToken', request);
  }

  submitZeroPaymentDetails(request: PaymentTokenRequest) {
    return this.http.postJson<BaseServiceResponse>(this.pay + 'SubmitZeroPaymentDetails', request);
  }

  /**
   * New (2026-11-21, the product owner's rule): the organisations for "Did any Consultant Organisation assist you?" at the
   * handholding milestone 1 payment (the server refuses for milestones 2 and 3). The answer goes with the handholding payment
   * request (PaymentTokenRequest.AssistedByCo / AssistedCoId to ConsultancyPay/GetToken or SubmitZeroPaymentDetails).
   */
  getConsultantOrganisations(certification: string, zedId: string) {
    return this.http.postJson<ConsultantOrganisationsResponse>(this.consultancyPay + 'GetConsultantOrganisations', { certification, zedId });
  }

  // ----- Handholding payment (2026-11-21: the app's own screens instead of the web) -----

  /** The unit's handholding levels: milestones started, the milestone due, whether it can be paid now. */
  getHandholdingStatus(zedId: string) {
    return this.http.postJson<HandholdingStatusResponse>(this.consultancyPay + 'GetHandholdingStatus', { zedId });
  }

  /**
   * "Accept Milestone n" of a level (the milestone waiting for the unit's acceptance). 2026-12-16 (the user): only with the OTP
   * mailed to the contact e-mail (sendMilestoneOtp with "accept").
   */
  acceptHandholdingMilestone(certification: string, milestone: number, zedId: string, otp: string) {
    return this.http.postJson<AcceptMilestoneResponse>(this.consultancyPay + 'AcceptMilestone', { certification, milestone, zedId, otp });
  }

  /** 2026-12-16: whether the milestone waits for the unit, where the OTP goes and the reasons to reject it. */
  getMilestoneDecision(certification: string, milestone: number, zedId: string) {
    return this.http.postJson<MilestoneDecisionResponse>(this.consultancyPay + 'MilestoneDecision', { certification, milestone, zedId });
  }

  /** 2026-12-16: mails the OTP to accept or reject the milestone to the unit's contact e-mail. */
  sendMilestoneOtp(certification: string, milestone: number, zedId: string, action: MilestoneAction) {
    return this.http.postJson<MilestoneOtpResponse>(this.consultancyPay + 'MilestoneOtp', { certification, milestone, zedId, action });
  }

  /**
   * 2026-12-16 (the user: "I had a reject with OTP in MSME app too"): rejects the milestone with one or more of the Admin's
   * reasons, a remark and the OTP; it goes back to the Consultant Organisation's quality check.
   */
  rejectHandholdingMilestone(certification: string, milestone: number, zedId: string, reasonIds: string[], remarks: string, otp: string) {
    return this.http.postJson<RejectMilestoneResponse>(this.consultancyPay + 'RejectMilestone', {
      certification, milestone, zedId, reasonIds: reasonIds.join(','), remarks, otp,
    });
  }

  /** The handholding fee rows of the level's milestone due (WithCoupon / WithOutCoupon / CouponStatus). */
  getConsultancyPaymentDetails(certification: string, zedId: string) {
    return this.http.postJson<PaymentDetailsResponse>(this.portalMsme + 'GetConsultancyPaymentDetailsByType', { certification, zedId });
  }

  /** The handholding order for the CCAvenue checkout (milestone 1 carries the Consultant Organisation answer). */
  getConsultancyPaymentToken(request: PaymentTokenRequest) {
    return this.http.postJson<PaymentHashResponse>(this.consultancyPay + 'GetToken', request);
  }

  /** A handholding milestone with nothing to pay, confirmed without the gateway. */
  submitConsultancyZeroPayment(request: PaymentTokenRequest) {
    return this.http.postJson<BaseServiceResponse>(this.consultancyPay + 'SubmitZeroPaymentDetails', request);
  }
}
