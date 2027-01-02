import { HttpClient, HttpParams } from '@angular/common/http';
import { BlockPeriodRequest, SectorStop } from './block-duration';
import { Injectable, inject } from '@angular/core';
import { MessageResponse } from '@zed/shared';
import { Observable } from 'rxjs';
import { allLevels, levelName } from '../../msme/shared/levels';
import { LevelCount } from './level-counts';

/** Row of SP_GET_USERS_BY_ROLE (RoleId 2) as returned by api/staff/users/agencies (legacy column names). */
export interface AgencyRow {
  /** 2026-12-10: when a timed block ends (blocked rows; none = blocked permanently). */
  BlockedUntil?: string | null;
  /** 2026-12-22: the day a blocked agency was blocked (its latest block in the History); null when not recorded. */
  BlockedOn?: string | null;
  Id: number;
  UserId: string;
  UserName: string;
  Address: string | null;
  Pincode: string | null;
  SpocName: string | null;
  MobileNo: string | null;
  Email: string | null;
  IsActive: boolean;
  IdStatus: string | null;
  DesktopVerfi: string | null;
  SiteVerifi: string | null;
  FinanceVerfi: string | null;
  NoOfUsers: number | null;
  NoOfBronzeAssessors: number | null;
  AllowBronzeAssessments: boolean;
  /** Main (2026-11-08): the other levels it may be allotted, and why a level was disabled. */
  AllowSilverAssessments?: boolean;
  AllowGoldAssessments?: boolean;
  AllowZedxAssessments?: boolean;
  LevelReasons?: Partial<Record<AgencyLevel, string | null>>;
  /** Main (2026-12-22): the day each level that is off was turned off (levels with no recorded day are left out). */
  LevelOffOn?: Partial<Record<AgencyLevel, string | null>>;
  /** Main (V4): Manufacturing, Services or Both; null when not set yet. */
  SectorActivity?: SectorActivity | null;
  /**
   * 2026-12-20 (migration 0258): what the agency really serves when the sector of the Master Admin who created it narrows its own
   * ('None': the two do not overlap, no unit); null when its own sector stands.
   */
  SectorLimitedTo?: 'Manufacturing' | 'Services' | 'None' | null;
  /** Main (2026-11-18): units allocated per enabled level; null when they could not be counted. */
  LevelCounts?: LevelCount[] | null;
  /** Consultancy (2026-12-15): cases allotted to the Consultant Organisation per milestone (code 1, 2, 3); null when not counted. */
  MilestoneCounts?: LevelCount[] | null;
  /** 2026-12-21 (option B): the sectors whose new cases are stopped for the agency. */
  SectorStops?: SectorStop[] | null;
  /** 2026-12-21: set when this login's Block stops only this sector's new cases (a single-sector login, an agency serving both). */
  StopSector?: string | null;
  /** 2026-12-21: the stopped sectors this login may resume. */
  ResumableSectors?: string[] | null;
  /** 2026-11-08: the levels the Admin added, Allow{Code}Assessments (NULL / missing = allowed). */
  [column: string]: unknown;
}

/**
 * The certification levels an agency may be allotted (Agencies -> Agency level allocation, 2026-11-08): Bronze, Silver,
 * Gold, ZEDX and the levels the Admin adds (Administration → Certification Levels).
 */
export type AgencyLevel = string;

export interface AgencyLevelInfo {
  code: AgencyLevel;
  name: string;
  /** The row's column: Users.Allow{Code}Assessments (ZED-X's hand-made AllowZedxAssessments). */
  field: string;
}

/** The column of a level on the agency rows (Users.Allow{Code}Assessments; NULL = allowed). */
export function agencyLevelField(code: string): string {
  return code.toUpperCase() === 'ZEDX' ? 'AllowZedxAssessments' : `Allow${code}Assessments`;
}

/** The built-in levels (before the levels arrive). */
export const AGENCY_LEVELS: AgencyLevelInfo[] = [
  { code: 'Bronze', name: 'Bronze', field: 'AllowBronzeAssessments' },
  { code: 'Silver', name: 'Silver', field: 'AllowSilverAssessments' },
  { code: 'Gold', name: 'Gold', field: 'AllowGoldAssessments' },
  { code: 'ZEDX', name: 'ZED-X', field: 'AllowZedxAssessments' },
];

/**
 * Every level an agency may be allotted, in the Admin's order (api/public/levels/all, disabled levels too), and any level
 * the server's rows carry a reason for.
 */
export function agencyLevels(rows: readonly AgencyRow[] = []): AgencyLevelInfo[] {
  const list: AgencyLevelInfo[] = allLevels().map((l) => ({ code: l.code, name: levelName(l.code) || l.name, field: agencyLevelField(l.code) }));
  const known = new Set(list.map((l) => l.code.toLowerCase()));
  for (const r of rows) {
    for (const code of Object.keys(r.LevelReasons ?? {})) {
      if (known.has(code.toLowerCase())) continue;
      known.add(code.toLowerCase());
      list.push({ code, name: levelName(code), field: agencyLevelField(code) });
    }
  }
  return list;
}

/** A row's value by column, any case (SQL column names are case-insensitive). */
export function rowValue(row: Record<string, unknown>, column: string): unknown {
  if (column in row) return row[column];
  const key = Object.keys(row).find((k) => k.toLowerCase() === column.toLowerCase());
  return key ? row[key] : undefined;
}

export interface Sector {
  sectorCode: string;
  sectorName: string;
}

export interface OrgPartner {
  userId: string;
  name: string;
}

export interface CodeName {
  code: string;
  name: string;
}

export interface AgencyOptions {
  states: string[];
  sectors: Sector[];
  orgPartners: OrgPartner[];
  /** Consultancy: states a Consultant Organisation can prefer for Technology Upgradation (LGD code). */
  tuStates?: CodeName[] | null;
  /** The Master Admin's own category when its login is limited to one (migration 0057): the agency must match it. */
  scopeSector?: SectorActivity | null;
}

export interface District {
  districtCode: string;
  districtName: string;
}

/** Which MSMEs an agency / assessor may assess (V4, Main). */
export type SectorActivity = 'Manufacturing' | 'Services' | 'Both';
export const SECTOR_ACTIVITIES: { value: SectorActivity; label: string }[] = [
  { value: 'Manufacturing', label: 'Manufacturing' },
  { value: 'Services', label: 'Services' },
  { value: 'Both', label: 'Both' },
];

export interface AgencyRequest {
  userName: string;
  spocName: string;
  emailId: string;
  mobileNo: string;
  address: string;
  pinCode: string;
  gstNumber: string;
  states: string[];
  nicSectors: string[];
  orgPartnerId: string;
  desktopVerification: boolean;
  siteVerification: boolean;
  financialVerification: boolean;
  reasonForRejection: string;
  /** Consultancy only (Technology Upgradation preference of a CO with financial verification). */
  tuPreferredState?: string;
  tuPreferredDistricts?: string[];
  /** Main only (V4): required. */
  sectorActivity?: SectorActivity | '';
}

export interface AgencyDetails {
  userId: string;
  userName: string;
  spocName: string | null;
  emailId: string | null;
  mobileNo: string | null;
  address: string | null;
  pinCode: string | null;
  gstNumber: string | null;
  states: string[];
  nicSectors: string[];
  orgPartnerId: string | null;
  orgPartnerName: string | null;
  desktopVerification: boolean;
  siteVerification: boolean;
  financialVerification: boolean;
  reasonForRejection: string | null;
  isActive: boolean;
  tuPreferredState?: string | null;
  tuPreferredDistricts?: string[] | null;
  sectorActivity?: SectorActivity | null;
}

export interface CreatedUserResponse {
  message: string;
  userId: string | null;
}

/** Row of SP_GET_ASSESSORS (MasterAdmin list). */
export interface AssessorRow {
  RowNumber: number | null;
  Id: number;
  UserId: string;
  UserName: string;
  /** Main (2026-11-14): the levels and modes the assessor may do. */
  Assessments?: AssessorAssessment[] | null;
  MobileNo: string | null;
  Email: string | null;
  Address: string | null;
  IdStatus: string | null;
  IsActive: boolean;
  /** 0157: when a blocked login is unblocked automatically; null/absent = permanently. */
  BlockedUntil?: string | null;
  AssessorType: string | null;
  /** Consultancy: Consultant; TechnicalExpert (RoleId 33) only on old logins, none are added since 2026-12-24. */
  UserType?: string | null;
  SectorActivity?: SectorActivity | null;
  AgencyUserId: string | null;
  AgencyUserName: string | null;
  /** Users.PanNo (2026-11-13), when the agency entered it. */
  PanNo?: string | null;
  /** Main (2026-11-18): assessments allocated per enabled level; null when they could not be counted. */
  LevelCounts?: LevelCount[] | null;
  /** Blocked: the reason and date of its latest block (2026-11-08). */
  BlockReason?: string | null;
  BlockedOn?: string | null;
}

/**
 * One entry of a login's history (2026-11-08: blocks and unblocks; 2026-11-21: the account's whole history, UserBlockHistory on the
 * server): Created, Edited (details = its change list, JSON), PasswordLink (reason 'self' = asked by the user, 'newPassword' = a new
 * password e-mailed), MobileReset, Blocked / Unblocked, and the Allotment entries read from the allotment histories.
 */
export interface BlockHistoryEntry {
  action: 'Blocked' | 'Unblocked' | 'Created' | 'Edited' | 'PasswordLink' | 'MobileReset' | 'SessionsEnded' | 'Allotment' | (string & {});
  reason: string | null;
  actionBy: string | null;
  actionByRole: number | null;
  actionDate: string | null;
  /** 2026-11-21: the name of who did it (Users.UserName), when found; the history shows it instead of the login ID. */
  actionByName?: string | null;
  /** The change list: [{ field, old, new, added, removed, addedCount, removedCount }] (JSON). */
  details?: string | null;
  /** 2026-12-10: a block's end (the day the login works again; null = lifetime, or before durations). */
  blockedUntil?: string | null;
  /** 2026-12-10: a block's choice (7d, 15d, 1m, 3m, 6m, 1y, date, lifetime), or 'auto' / 'auto-mail' on the automatic unblock at its end. */
  blockPeriod?: string | null;
  /** An allotment's ZED ID (or the old scheme's registration number) and level. */
  zedId?: string | null;
  level?: string | null;
  /** An allotment's type (Manual, Auto, Direct, Reallot, …) or the assessor's part (Desktop, Site, SiteCo, Expert, …). */
  allotment?: string | null;
  /** An assessor's allotment later given to someone else. */
  replaced?: boolean | null;
}

/** Row of SP_GET_USERS_BY_ROLE (RoleId 3): the signed-in agency's assessors. ID proof numbers are masked. */
export interface OwnAssessorRow {
  Id: number;
  UserId: string;
  UserName: string;
  /** Main (2026-11-14): the levels and modes the assessor may do. */
  Assessments?: AssessorAssessment[] | null;
  Address: string | null;
  MobileNo: string | null;
  Email: string | null;
  IdStatus: string | null;
  IsActive: boolean;
  /** 0157: when a blocked login is unblocked automatically; null/absent = permanently. */
  BlockedUntil?: string | null;
  AssessorType: string | null;
  SectorActivity?: SectorActivity | null;
  IsCertAttached: number;
  IdProofNumber: string | null;
  PhotoPath: string | null;
  /** Users.PanNo (2026-11-13), when the agency entered it. */
  PanNo?: string | null;
  /** Consultancy: "Consultant" ("Technical Expert" only on old logins). */
  UserType?: string | null;
  /** Main (2026-11-18): assessments allocated per enabled level; null when they could not be counted. */
  LevelCounts?: LevelCount[] | null;
}

/** How the Add form verifies a certified professional (Admin → Settings → Professional Verification, per portal). */
export type VerificationMode = 'Off' | 'TrainingPortal' | 'Api';

export interface AssessorOptions {
  states: string[];
  sectors: Sector[];
  areasOfKnowledge: string[];
  /** Off (the default): the agency types the details; TrainingPortal: certificate + e-mail; Api: certificate + PAN. */
  verification?: { mode: VerificationMode; needsPan: boolean };
  /** Main (2026-11-14): the enabled levels and the modes their flows have (Desktop, Remote, Onsite). */
  levels?: LevelModes[];
}

/** A level of the assessor grid and the modes the assessor can be ticked for. */
export interface LevelModes {
  code: string;
  name: string;
  modes: AssessmentModeName[];
}

export type AssessmentModeName = 'Desktop' | 'Remote' | 'Onsite';

/** One level's ticks of an assessor (Users.AssessmentModes, migration 0072). */
export interface AssessorAssessment {
  level: string;
  modes: AssessmentModeName[];
}

export interface AssessorDetails {
  userId: string;
  userName: string;
  emailId: string | null;
  mobileNo: string | null;
  address: string | null;
  pinCode: string | null;
  assessorType: string | null;
  certificateNo: string | null;
  idProofType: string | null;
  idProofNumberMasked: string | null;
  states: string[];
  nicSectors: string[];
  areasOfKnowledge: string[];
  reasonForRejection: string | null;
  isActive: boolean;
  /** 0157: blocked logins only: the day the login works again; null = permanently. */
  blockedUntil?: string | null;
  agencyUserId: string | null;
  canEdit: boolean;
  /** Consultancy: Consultant (TechnicalExpert only on old logins). */
  userType?: string | null;
  sectorActivity?: SectorActivity | null;
  /** The agency's own (an assessor cannot cover more). */
  agencySectorActivity?: SectorActivity | null;
  /** Users.PanNo (2026-11-13). */
  panNo?: string | null;
  /** Main (2026-11-14): the levels and modes the assessor may do. */
  assessments?: AssessorAssessment[] | null;
  /** 2027-01-02 (rule 90): fetched details the edit may not change now (the Admin's check is on). */
  locked?: FetchedDetail[] | null;
  /** An incentive agency's verification officer: no certificate, PAN or levels. */
  officer?: boolean;
}

/** FetchedDetails.cs */
export type FetchedDetail = 'certificateNo' | 'pan' | 'name' | 'email' | 'mobile';

export interface Professional {
  name: string;
  email: string;
  mobileNo: string;
  address: string | null;
  pinCode: string | null;
  selfieUrl: string | null;
}

export interface AssessorCreateRequest {
  assessorType: string;
  certificateNo: string;
  professionalEmail: string;
  address: string;
  pinCode: string;
  idProofType: string;
  idProofNumber: string;
  states: string[];
  nicSectors: string[];
  areasOfKnowledge: string[];
  /** Consultancy technical experts (assessorType "TechnicalExpert"): typed name, e-mail and mobile. */
  userName?: string;
  emailId?: string;
  mobileNo?: string;
  sectorActivity?: SectorActivity | '';
  /** The professional's PAN (verification off or by API). */
  pan?: string;
  /** Main (2026-11-14): the ticked levels and modes; the old type follows them. */
  assessments?: AssessorAssessment[];
  /** 2027-01-02: the verification the form shows (409 when the Admin has changed it meanwhile). */
  verification?: VerificationMode;
}

export interface AssessorUpdateRequest {
  /** 2026-11-13: the mobile number is changed here (SP_UPDATE_USER, also on the ZED_SURVEILLANCE copy on main). */
  mobileNo?: string;
  /** Main (2026-11-14): the ticked levels and modes. */
  assessments?: AssessorAssessment[];
  address: string;
  pinCode: string;
  idProofType: string;
  idProofNumber: string;
  states: string[];
  nicSectors: string[];
  areasOfKnowledge: string[];
  reasonForRejection: string;
  sectorActivity?: SectorActivity | '';
  /** 2027-01-02 (rule 90): only those the page lets change; left out = kept. */
  userName?: string;
  emailId?: string;
  certificateNo?: string;
  pan?: string;
}

export type ManagedKind = 'agencies' | 'assessors';

/**
 * 2026-11-17 (Password Reset Link): who a MasterAdmin's link would go to (GET api/staff/password-reset/{userId}, read-only,
 * scoped like the send): the address (in full since 2026-11-18, the user), and the send's refusal up front when it cannot be sent.
 */
export interface ResetTarget {
  userId: string;
  userName: string;
  roleId: number;
  role: string;
  isActive: boolean;
  email: string | null;
  canSend: boolean;
  reason: string | null;
}

/** Asked before an administrator sends a password reset link. */
export const RESET_CONFIRM =
  'Send this user a link to set a new password? It goes to the user’s registered e-mail address; you do not see or set the password.';

/** Client for api/staff/users (Zed.Main.Api StaffAgenciesController / StaffAssessorsController). */
@Injectable({ providedIn: 'root' })
export class UsersApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/staff/users';

  agencies(): Observable<AgencyRow[]> {
    return this.http.get<AgencyRow[]>(`${this.base}/agencies`);
  }

  /** Consultancy: districts of a Technology Upgradation state. */
  districts(state: string): Observable<District[]> {
    return this.http.get<District[]>(`${this.base}/agencies/districts`, { params: new HttpParams().set('state', state) });
  }

  agencyOptions(): Observable<AgencyOptions> {
    return this.http.get<AgencyOptions>(`${this.base}/agencies/options`);
  }

  agency(userId: string): Observable<AgencyDetails> {
    return this.http.get<AgencyDetails>(`${this.base}/agencies/${encodeURIComponent(userId)}`);
  }

  createAgency(req: AgencyRequest): Observable<CreatedUserResponse> {
    return this.http.post<CreatedUserResponse>(`${this.base}/agencies`, req);
  }

  updateAgency(userId: string, req: AgencyRequest): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${this.base}/agencies/${encodeURIComponent(userId)}`, req);
  }

  bronzeAssessments(userId: string, allow: boolean, reason: string): Observable<MessageResponse> {
    return this.levelAssessments(userId, 'Bronze', allow, reason);
  }

  /** Enables or disables one level's allotment for an agency (a reason when disabling). */
  levelAssessments(userId: string, level: AgencyLevel, allow: boolean, reason: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/agencies/${encodeURIComponent(userId)}/level-assessments`, { level, allow, reason });
  }

  allAssessors(agencyId: string, type: string): Observable<AssessorRow[]> {
    let params = new HttpParams();
    if (agencyId) params = params.set('agencyId', agencyId);
    if (type) params = params.set('type', type);
    return this.http.get<AssessorRow[]>(`${this.base}/assessors`, { params });
  }

  /** Main (2026-11-18): the signed-in agency's own units allocated per level. */
  myLevelCounts(): Observable<LevelCount[]> {
    return this.http.get<LevelCount[]>(`${this.base}/assessors/mine/level-counts`);
  }

  myAssessors(): Observable<OwnAssessorRow[]> {
    return this.http.get<OwnAssessorRow[]>(`${this.base}/assessors/mine`);
  }

  /** The signed-in agency's sector type (Main; message "" when not set). */
  agencySectorActivity(): Observable<MessageResponse> {
    return this.http.get<MessageResponse>(`${this.base}/assessors/agency-sector-activity`);
  }

  assessorOptions(): Observable<AssessorOptions> {
    return this.http.get<AssessorOptions>(`${this.base}/assessors/options`);
  }

  assessor(userId: string): Observable<AssessorDetails> {
    return this.http.get<AssessorDetails>(`${this.base}/assessors/${encodeURIComponent(userId)}`);
  }

  /** `verification`: the mode the form shows; the server answers 409 when the Admin has changed it meanwhile. */
  lookupProfessional(assessorType: string, certificateNo: string, email: string, verification: VerificationMode): Observable<Professional> {
    return this.http.post<Professional>(`${this.base}/assessors/lookup`, { assessorType, certificateNo, email, verification });
  }

  /** Verification by another portal's API: certificate number and PAN. */
  lookupProfessionalByPan(assessorType: string, certificateNo: string, pan: string, verification: VerificationMode): Observable<Professional> {
    return this.http.post<Professional>(`${this.base}/assessors/lookup`, { assessorType, certificateNo, pan, verification });
  }

  /** With a check on: the mobile number the training portal (the other portal's API) has now for a saved assessor / consultant. */
  registeredMobile(userId: string): Observable<{ mobileNo: string }> {
    return this.http.post<{ mobileNo: string }>(`${this.base}/assessors/${encodeURIComponent(userId)}/registered-mobile`, null);
  }

  createAssessor(req: AssessorCreateRequest): Observable<CreatedUserResponse> {
    return this.http.post<CreatedUserResponse>(`${this.base}/assessors`, req);
  }

  updateAssessor(userId: string, req: AssessorUpdateRequest): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${this.base}/assessors/${encodeURIComponent(userId)}`, req);
  }

  /** 2026-12-10: with its period (<code>{ period, until }</code>; none = lifetime). */
  block(kind: ManagedKind, userId: string, reason: string, period?: BlockPeriodRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/${kind}/${encodeURIComponent(userId)}/block`, { reason, ...(period ?? {}) });
  }

  /** 2026-11-16: with its reason (recorded and e-mailed to the user); 2026-12-21: an agency's sector resumes it (option B). */
  unblock(kind: ManagedKind, userId: string, reason: string, sector?: string | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/${kind}/${encodeURIComponent(userId)}/unblock`, sector ? { reason, sector } : { reason });
  }

  /** Every block and unblock of an assessor / consultant, latest first. */
  assessorHistory(userId: string): Observable<BlockHistoryEntry[]> {
    return this.http.get<BlockHistoryEntry[]>(`${this.base}/assessors/${encodeURIComponent(userId)}/history`);
  }

  /** 2026-11-17: every block and unblock of an agency / Consultant Organisation, latest first (MasterAdmin). */
  agencyHistory(userId: string): Observable<BlockHistoryEntry[]> {
    return this.http.get<BlockHistoryEntry[]>(`${this.base}/agencies/${encodeURIComponent(userId)}/history`);
  }

  /** Its assessments not certified yet (null when not known). */
  assessorOpenAssessments(userId: string): Observable<{ count: number | null }> {
    return this.http.get<{ count: number | null }>(`${this.base}/assessors/${encodeURIComponent(userId)}/open-assessments`);
  }

  resetMobile(kind: ManagedKind, userId: string, mobileNo: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/${kind}/${encodeURIComponent(userId)}/mobile`, { mobileNo });
  }

  /** E-mails the user a link to set a new password (the caller never sees or sets it). */
  passwordReset(kind: ManagedKind, userId: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/${kind}/${encodeURIComponent(userId)}/password-reset`, null);
  }
}

/** Surveillance: agency row of api/staff/surveillance-users/agencies. */
export interface SurveillanceAgency {
  userId: string;
  userName: string | null;
  spocName: string | null;
  email: string | null;
  mobileNo: string | null;
  isActive: boolean | null;
  /** 0157: blocked logins only: the day the login works again; null = permanently. */
  blockedUntil?: string | null;
  reasonForRejection: string | null;
  desktopVerification: boolean | null;
  siteVerification: boolean | null;
  allowBronzeSurveillance: boolean | null;
  reasonForRejectionForBS: string | null;
  tuPreferredState: string | null;
  noOfUsers: number;
  /** 2026-11-18: units allocated per level in surveillance; null when they could not be counted. */
  levelCounts?: LevelCount[] | null;
  /** 2026-12-21 (option B): as AgencyRow's SectorStops, StopSector and ResumableSectors. */
  sectorStops?: SectorStop[] | null;
  stopSector?: string | null;
  resumableSectors?: string[] | null;
}

export interface SurveillanceAssessor {
  userId: string;
  userName: string | null;
  email: string | null;
  mobileNo: string | null;
  isActive: boolean | null;
  /** 0157: blocked logins only: the day the login works again; null = permanently. */
  blockedUntil?: string | null;
  reasonForRejection: string | null;
  desktopVerification: boolean | null;
  siteVerification: boolean | null;
  allowBronzeSurveillance: boolean | null;
  agencyUserId: string | null;
  agencyUserName: string | null;
  /** 2026-11-18: assessments allocated per level in surveillance; null when they could not be counted. */
  levelCounts?: LevelCount[] | null;
}

export interface BronzeSurveillanceRequest {
  allow: boolean;
  reason?: string;
  preferredState?: string;
  districts?: string[];
}

/** Client for api/staff/surveillance-users (Surveillance host: accounts are mastered in main, nothing is created here). */
@Injectable({ providedIn: 'root' })
export class SurveillanceUsersApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/staff/surveillance-users';

  /** Every block and unblock of a Surveillance login, latest first (2026-11-08). */
  history(kind: 'agencies' | 'assessors', userId: string): Observable<BlockHistoryEntry[]> {
    return this.http.get<BlockHistoryEntry[]>(`${this.base}/${kind}/${encodeURIComponent(userId)}/history`);
  }

  states(): Observable<CodeName[]> {
    return this.http.get<CodeName[]>(`${this.base}/states`);
  }

  districts(state: string): Observable<District[]> {
    return this.http.get<District[]>(`${this.base}/districts`, { params: new HttpParams().set('state', state) });
  }

  agencies(): Observable<SurveillanceAgency[]> {
    return this.http.get<SurveillanceAgency[]>(`${this.base}/agencies`);
  }

  agency(userId: string): Observable<{ agency: SurveillanceAgency; districts: string[] }> {
    return this.http.get<{ agency: SurveillanceAgency; districts: string[] }>(`${this.base}/agencies/${encodeURIComponent(userId)}`);
  }

  setAgencyBronze(userId: string, req: BronzeSurveillanceRequest): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${this.base}/agencies/${encodeURIComponent(userId)}/bronze-surveillance`, req);
  }

  /** 2026-11-18: the signed-in agency's own units allocated per level in surveillance. */
  levelCounts(): Observable<LevelCount[]> {
    return this.http.get<LevelCount[]>(`${this.base}/level-counts`);
  }

  assessors(agencyId = ''): Observable<SurveillanceAssessor[]> {
    const params = agencyId ? new HttpParams().set('agencyId', agencyId) : undefined;
    return this.http.get<SurveillanceAssessor[]>(`${this.base}/assessors`, { params });
  }

  setAssessorBronze(userId: string, allow: boolean): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${this.base}/assessors/${encodeURIComponent(userId)}/bronze-surveillance`, { allow });
  }

  /** 2026-12-10: with its period (<code>{ period, until }</code>; none = lifetime). */
  block(kind: ManagedKind, userId: string, reason: string, period?: BlockPeriodRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/${kind}/${encodeURIComponent(userId)}/block`, { reason, ...(period ?? {}) });
  }

  /** 2026-11-16: with its reason (recorded and e-mailed to the user); 2026-12-21: an agency's sector resumes it (option B). */
  unblock(kind: ManagedKind, userId: string, reason: string, sector?: string | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/${kind}/${encodeURIComponent(userId)}/unblock`, sector ? { reason, sector } : { reason });
  }

  /** E-mails the user a link to set a new password; refused for accounts whose password the main portal holds. */
  passwordReset(kind: ManagedKind, userId: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${this.base}/${kind}/${encodeURIComponent(userId)}/password-reset`, null);
  }
}
