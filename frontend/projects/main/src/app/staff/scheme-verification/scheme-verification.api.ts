import { ChecklistItem } from '../quality/quality.api';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MessageResponse } from '@zed/shared';
import { BillUse } from './bill-used';

/** SchemeApplications statuses (backend Features/Incentives/SchemeApplications.cs), in the flow's order. */
export const SCHEME_STATUSES = [
  'Submitted', 'WithAgency', 'WithAssessor', 'Verifying', 'Correction',
  // Phase 2 (Desktop + Onsite flow): waiting for an onsite agency, with it, with its assessor, the visit started in the app.
  'OnsiteAllot', 'OnsiteWithAgency', 'OnsiteWithAssessor', 'OnsiteVisit',
  'Qc', 'Approved', 'Paid', 'Rejected', 'OnHold',
] as const;
export type SchemeStatus = (typeof SCHEME_STATUSES)[number];

/** Who sees which list: the Master Admin all, the agency its own, the assessor its own, the onsite agency its own (phase 2). */
export type SchemeRole = 'admin' | 'agency' | 'assessor' | 'onsite';

export const SCHEME_API: Record<SchemeRole, string> = {
  admin: '/api/staff/scheme-applications',
  agency: '/api/staff/scheme-verification/agency',
  assessor: '/api/staff/scheme-verification/assessor',
  onsite: '/api/staff/scheme-onsite/agency',
};

export interface SchemeListItem {
  id: number;
  zedId: string;
  unitName: string | null;
  state: string | null;
  schemeCode: string;
  schemeName: string;
  level: string | null;
  levelName: string | null;
  status: SchemeStatus;
  claimAmount: number | null;
  eligibleAmount: number | null;
  approvedAmount: number | null;
  submittedOn: string | null;
  decidedOn: string | null;
  correctionRound: number;
  correctionDueOn: string | null;
  holdReason: string | null;
  agency: string | null;
  agencyName: string | null;
  assessor: string | null;
  assessorName: string | null;
  allotmentType: string | null;
  reasonForRejection: string | null;
  agencyRemarks: string | null;
  assessorAcceptedOn: string | null;
  /** Phase 2: the unit's plant district and the onsite stage (agency, assessor, the date of verification). */
  district?: string | null;
  onsiteAgency?: string | null;
  onsiteAgencyName?: string | null;
  onsiteAssessor?: string | null;
  onsiteAssessorName?: string | null;
  onsiteAllotmentType?: string | null;
  visitStartedOn?: string | null;
}

export interface SchemeOption {
  code: string;
  name: string;
}

export interface SchemeList {
  rows: SchemeListItem[];
  counts: Partial<Record<SchemeStatus, number>>;
  schemes: SchemeOption[];
  states: string[];
  /** 2026-12-11: the verification agencies (desktop and onsite) of the rows, for the Admin list's Agency filter. */
  agencies?: SchemeOption[] | null;
}

/** The list's filters ('' = no filter). */
export interface SchemeFilter {
  scheme: string;
  status: string;
  state: string;
  from: string;
  to: string;
  /** 2026-12-11 (the user): the desktop or onsite verification agency's user ID (Master Admin list). */
  agency: string;
}

export const NO_SCHEME_FILTER: SchemeFilter = { scheme: '', status: '', state: '', from: '', to: '', agency: '' };

export interface SchemeCheck {
  status: 'Yes' | 'No';
  remarks: string | null;
  round: number;
  by: string | null;
  on: string | null;
  /** 2026-12-30: a certificate marked valid: where it was checked (text or a web link) and the screenshots. */
  source?: string | null;
  screenshots?: SchemeFile[] | null;
}

export interface SchemeFile {
  name: string;
  url: string;
  isPdf: boolean;
  /** 2026-12-30: when the claim's assessor opened it. */
  openedOn?: string | null;
}

export interface SchemeField {
  key: string;
  label: string;
  type: string;
  value: string | null;
  files: SchemeFile[];
  /** Set when the assessor checks this answer or document. */
  path: string | null;
  isClaim: boolean;
  check: SchemeCheck | null;
  /** 2026-12-29: the unit's other claims with this bill number. */
  usedIn?: BillUse[] | null;
  /** 2026-12-29: a date that must be after the unit's registration in ZED: that registration day (yyyy-MM-dd). */
  registeredOn?: string | null;
  /** 2026-12-30 (rule 53): the technology the unit changed in its last correction (the earlier one's name). */
  changedFrom?: string | null;
  /** 2026-12-30: a document marked only once the assessor opened all its files (false: a claim sent before that rule). */
  openFirst?: boolean;
  /** 2026-12-30: the certificate: marked valid with its source of validation and a screenshot. */
  isCertificate?: boolean;
}

export interface SchemeItem {
  index: number;
  pick: string | null;
  pickName: string | null;
  fields: SchemeField[];
}

export interface SchemeSection {
  key: string;
  title: string;
  repeating: boolean;
  items: SchemeItem[];
}

export interface SchemePerson {
  userId: string;
  name: string | null;
}

export interface SchemeApplication {
  id: number;
  zedId: string;
  unitName: string | null;
  unitAddress: string | null;
  schemeCode: string;
  schemeName: string;
  level: string | null;
  levelName: string | null;
  certNo: string | null;
  status: SchemeStatus;
  claimAmount: number | null;
  eligibleAmount: number | null;
  approvedAmount: number | null;
  correctionRound: number;
  correctionRounds: number;
  correctionDays: number;
  correctionDueOn: string | null;
  submittedOn: string | null;
  decidedOn: string | null;
  holdReason: string | null;
  agency: SchemePerson | null;
  assessor: SchemePerson | null;
  assessorAcceptedOn: string | null;
  allotmentType: string | null;
  reasonForRejection: string | null;
  agencyRemarks: string | null;
  accountNo: string | null;
  ifscCode: string | null;
  branchAddress: string | null;
  bankName: string | null;
  /** 2026-12-29: when the unit confirmed the dates are after its registration in ZED (null: sent before that rule). */
  datesCheckedFrom?: string | null;
}

export interface SchemeActions {
  /** 2027-01-02 (rule 92): the Master Admin rejects it, until the agency approves it. */
  adminReject?: boolean;
  allot: boolean;
  hold: boolean;
  respond: boolean;
  qc: boolean;
  accept: boolean;
  check: boolean;
  correction: boolean;
  reject: boolean;
  recommend: boolean;
  roundsLeft: number;
  /** 2026-11-20 (the product owner): no correction round is left, so "Correction" rejects the application automatically. */
  correctionRejects?: boolean;
  checked: number;
  checkable: number;
  notValid: number;
  /** Phase 2: the Master Admin allots an onsite agency; the onsite agency accepts / rejects, names (another) assessor, does the QC. */
  onsiteAllot?: boolean;
  onsiteRespond?: boolean;
  onsiteAssessor?: boolean;
  /** 2027-01-02 (rule 78): the desktop agency gives it to another of its officers, until the final submission or a correction. */
  desktopAssessor?: boolean;
  onsiteQc?: boolean;
}

/** A photo of the onsite visit: the selfie, the site photo or an item's photo (with the item's title). */
export interface SchemeOnsitePhoto {
  photoId: string;
  kind: 'selfie' | 'site' | 'item' | 'earlier' | 'meeting' | 'out';
  title: string | null;
  /** The item's photo: "section/index", and which picture of the technology it is (the visit of rule 64). */
  item?: string | null;
  point?: string | null;
  url: string;
  timeStamp: string | null;
  latitude: string | null;
  longitude: string | null;
  on: string | null;
  /** 2026-12-30: the unit from outside, let through by the app without confirming it as real. */
  notConfirmed?: boolean;
}

/** An answer the onsite assessor checks at the visit, with the check once made. */
export interface SchemeOnsiteCheck {
  path: string;
  label: string;
  value: string | null;
  status: 'Yes' | 'No' | null;
  remarks: string | null;
  by: string | null;
  on: string | null;
  /** 2026-12-30: a document's files, and when the onsite assessor had opened them all. */
  files?: SchemeFile[];
  openedOn?: string | null;
}

/** Phase 2: the onsite stage of a Desktop + Onsite application (the Master Admin's and the onsite agency's detail). */
export interface SchemeOnsiteReport {
  agency: SchemePerson | null;
  assessor: SchemePerson | null;
  allotmentType: string | null;
  allotmentDate: string | null;
  rejectedAgencies: string | null;
  /** The date of verification: when the assessor started the visit in the app. */
  visitStartedOn: string | null;
  visitSubmittedOn: string | null;
  latitude: string | null;
  longitude: string | null;
  representativeName: string | null;
  representativeMobile: string | null;
  remarks: string | null;
  verifiedClaim: number | null;
  eligible: number | null;
  photosMin: number;
  photosMax: number;
  photos: SchemeOnsitePhoto[];
  checks: SchemeOnsiteCheck[];
  /** 2026-12-30 (rule 64): the visit as the site assessment; null for an application verified by the earlier visit. */
  visit?: SchemeVisitReport | null;
}

/** An answer or document at the visit: in the claim, the verifier's mark and what was found. */
export interface SchemeVisitAnswer {
  path: string;
  label: string;
  type: string;
  value: string | null;
  files: SchemeFile[];
  status: 'Yes' | 'No' | null;
  found: string | null;
}

export interface SchemeVisitItem {
  key: string;
  title: string;
  technology: boolean;
  claimed: number | null;
  verified: number | null;
  reason: string | null;
  make: string | null;
  model: string | null;
  serial: string | null;
  makeMatches: boolean | null;
  modelMatches: boolean | null;
  answers: SchemeVisitAnswer[];
}

export interface SchemeVisitReport {
  endedOn: string | null;
  endLatitude: string | null;
  endLongitude: string | null;
  faceIn: string | null;
  faceOut: string | null;
  meetingOn: string | null;
  meetingRemarks: string | null;
  participants: { name: string; designation: string; verifier: boolean }[];
  checklist: string[];
  items: SchemeVisitItem[];
  bank: SchemeVisitAnswer[];
}

export interface SchemeDetail {
  application: SchemeApplication;
  sections: SchemeSection[];
  totals: { claimed: number; verified: number; eligible: number; sharePercent: number | null; maxAmount: number | null };
  history: { on: string | null; text: string }[];
  actions: SchemeActions;
  onsite?: SchemeOnsiteReport | null;
}

export interface AgencyOption {
  userId: string;
  userName: string;
  rejectedBefore: boolean;
}

export interface UserOption {
  userId: string;
  userName: string;
}

export interface RejectionReasonOption {
  id: string;
  text: string;
  action: 'Auto' | 'MasterAdmin';
  active: boolean;
}

export interface CheckInput {
  path: string;
  status: 'Yes' | 'No';
  remarks: string | null;
  /** The certificate marked valid: its source of validation and the names of the uploaded screenshots. */
  source?: string | null;
  screenshots?: string[];
}

export interface SchemeTick {
  code: string;
  name: string;
  desktop: boolean;
  onsite: boolean;
  canDesktop: boolean;
  canOnsite: boolean;
}

export interface SchemeTicks {
  userId: string;
  userName: string | null;
  schemes: SchemeTick[];
  canEdit: boolean;
}

/** The staff side of the incentive schemes (Features/Incentives/Staff). */
@Injectable({ providedIn: 'root' })
export class SchemeVerificationApi {
  private readonly http = inject(HttpClient);

  list(role: SchemeRole, f: SchemeFilter = NO_SCHEME_FILTER): Observable<SchemeList> {
    let params = new HttpParams();
    for (const [k, v] of Object.entries(f)) if (v) params = params.set(k, v);
    return this.http.get<SchemeList>(SCHEME_API[role], { params });
  }

  detail(role: SchemeRole, id: number): Observable<SchemeDetail> {
    return this.http.get<SchemeDetail>(`${SCHEME_API[role]}/${id}`);
  }

  // Master Admin
  agencies(id: number): Observable<AgencyOption[]> {
    return this.http.get<AgencyOption[]>(`${SCHEME_API.admin}/${id}/agencies`);
  }

  allot(id: number, agencyUserId: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API.admin}/${id}/allot`, { agencyUserId });
  }

  resume(id: number): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API.admin}/${id}/resume`, {});
  }

  adminReject(id: number, reason: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API.admin}/${id}/reject`, { reason });
  }

  /** Phase 2: the onsite agencies of the unit's state and district. */
  onsiteAgencies(id: number): Observable<AgencyOption[]> {
    return this.http.get<AgencyOption[]>(`${SCHEME_API.admin}/${id}/onsite-agencies`);
  }

  onsiteAllot(id: number, agencyUserId: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API.admin}/${id}/onsite-allot`, { agencyUserId });
  }

  // Agency (desktop), or with role 'onsite' the onsite verification agency (phase 2: the same calls under its own API)
  assessors(id: number, role: 'agency' | 'onsite' = 'agency'): Observable<UserOption[]> {
    return this.http.get<UserOption[]>(`${SCHEME_API[role]}/${id}/assessors`);
  }

  rejectionReasons(role: 'agency' | 'onsite' = 'agency'): Observable<RejectionReasonOption[]> {
    return this.http.get<RejectionReasonOption[]>(`${SCHEME_API[role]}/rejection-reasons`);
  }

  accept(id: number, assessorUserId: string, role: 'agency' | 'onsite' = 'agency'): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API[role]}/${id}/accept`, { assessorUserId });
  }

  agencyReject(id: number, reasonId: string, remarks: string | null, role: 'agency' | 'onsite' = 'agency'): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API[role]}/${id}/reject`, { reasonId, remarks });
  }

  /** 2026-12-09: with the ids of the ticked items of the Admin's incentive agency quality check checklist. */
  approve(id: number, amount: number, role: 'agency' | 'onsite' = 'agency', checklist: string[] = [], remarks: string | null = null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API[role]}/${id}/approve`, { amount, checklist, ...(remarks ? { remarks } : {}) });
  }

  /**
   * 2026-12-09: the items of an incentive submission checklist asked at a stage (Admin → Submission checklists): the officer's
   * final submit or the agency's quality check, Desktop or Onsite.
   */
  checklist(code: 'incentive-officer-submit' | 'incentive-agency-qc', stage: 'Desktop' | 'Onsite'): Observable<{ title: string; items: ChecklistItem[] }> {
    return this.http.get<{ title: string; items: ChecklistItem[] }>(`/api/staff/submission-checklists/items/${code}?stage=${stage}`);
  }

  back(id: number, remarks: string, role: 'agency' | 'onsite' = 'agency'): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API[role]}/${id}/back`, { remarks });
  }

  // Assessor
  assessorAccept(id: number): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API.assessor}/${id}/accept`, {});
  }

  assessorReturn(id: number, reason: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API.assessor}/${id}/return`, { reason });
  }

  saveChecks(id: number, checks: CheckInput[]): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`${SCHEME_API.assessor}/${id}/checks`, { checks });
  }

  /** 2026-12-30: a screenshot for the check of the certificate at the path; its stored name goes with the next save of the checks. */
  addScreenshot(id: number, path: string, file: File): Observable<{ name: string }> {
    const body = new FormData();
    body.append('path', path);
    body.append('file', file);
    return this.http.post<{ name: string }>(`${SCHEME_API.assessor}/${id}/screenshots`, body);
  }

  /** 2026-12-09: a recommend or reject sends the ids of the ticked items of the officer's final submit checklist. */
  decide(id: number, decision: 'correction' | 'reject' | 'recommend', reason: string | null = null, checklist: string[] = []): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${SCHEME_API.assessor}/${id}/decision`, { decision, reason, checklist });
  }

  // Users' scheme ticks
  ticks(kind: 'agencies' | 'assessors', userId: string): Observable<SchemeTicks> {
    return this.http.get<SchemeTicks>(`/api/staff/users/${kind}/${encodeURIComponent(userId)}/schemes`);
  }

  saveTicks(kind: 'agencies' | 'assessors', userId: string, ticks: { code: string; desktop: boolean; onsite: boolean }[]): Observable<MessageResponse> {
    return this.http.put<MessageResponse>(`/api/staff/users/${kind}/${encodeURIComponent(userId)}/schemes`, { ticks });
  }
}
