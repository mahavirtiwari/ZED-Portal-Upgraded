import { HttpClient } from '@angular/common/http';
import { Injectable, InjectionToken, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { MessageResponse } from '@zed/shared';
import { PORTAL_SYSTEM, PortalSystem } from '../../portal-system';
import { t } from '../../content/page-text';
import type { AgencyRejection, RejectResponse } from '../assessment/assessment.api';

/** The system this build serves (a token so the specs can render the Consultancy and Surveillance variants). */
export const SITE_SYSTEM = new InjectionToken<PortalSystem>('SITE_SYSTEM', { providedIn: 'root', factory: () => PORTAL_SYSTEM });

/** Rows keep the procedure's column names (ZedId, PUnitName, SiteAssessorId, ...). */
export type Row = Record<string, string | number | boolean | string[] | null>;

export interface Assessor {
  userId: string;
  userName: string;
  /** V4: Manufacturing, Services or Both; null when not set (no limit). */
  sectorActivity?: string | null;
  /** 2026-11-14: the levels and modes the assessor may do (absent = not limited, e.g. surveillance). */
  assessments?: { level: string; modes: string[] }[] | null;
  /** 2026-11-30: the assessor's applicable states and NIC sectors (2 digits); empty = every one. */
  states?: string[] | null;
  nicSectors?: string[] | null;
  /** 2027-01-02 (rule 81): days already taken by an onsite assessment (yyyy-MM-dd, inclusive); the unit only for the agency's own case. */
  busy?: { from: string; to: string; zedId?: string | null; certification?: string | null }[] | null;
}

export interface AllotmentsResponse {
  units: Row[];
  assessors: Assessor[];
}

export interface AllotRequest {
  zedId: string;
  certification: string;
  siteAssessorId: string;
  coAssessorId: string | null;
  /** yyyy-MM-dd */
  assessmentDate: string;
  modeOfAssessment: string;
  /** Surveillance only: the external video meeting (http/https). */
  meetingLink?: string | null;
}

/** Consultancy: the CO's units, consultants. */
export interface CoAllotmentsResponse {
  units: Row[];
  consultants: Assessor[];
}

export interface CoAllotRequest {
  zedId: string;
  certification: string;
  leadConsultantId: string;
  coConsultantIds: string[];
  /** yyyy-MM-dd */
  bdsFromDate: string;
  bdsToDate: string;
  /** Milestone 1 only. */
  hapFromDate: string | null;
  hapToDate: string | null;
}

/** The only mode the old allotment pop-up offered. */
export const ONSITE = 'Onsite Assessment';
/** 2026-11-14: a main remote assessment (Desktop + Remote / Remote only levels), held on the agency's meeting link. */
export const REMOTE = 'Remote Assessment';

/**
 * Consultancy milestone review page of package C2 (staff/consultancy/milestones/...). The consultants' lists link
 * there; keep in step with the route the coordinator registers.
 */
export function milestoneReviewLink(zedId: string, certification: string, _milestone?: number | string): string {
  // The review page always shows the unit's current milestone (staff/consultancy/milestones/milestones.routes.ts).
  return `/staff/consultancy/milestones/${encodeURIComponent(zedId)}/${encodeURIComponent(certification)}`;
}

/**
 * 2026-11-22 (Consultant audit: Monitoring showed a BDS of 16-17 November as "November 16", the consultant's list as
 * "November 17"): a visit's days from the procedures' "November 16, 2026" texts, as one span: "November 16 – 17, 2026",
 * "November 30 – December 2, 2026", or the day alone when both ends are the same (or one is missing).
 */
export function dateSpan(from: unknown, to: unknown): string {
  const a = String(from ?? '').trim();
  const b = String(to ?? '').trim();
  if (!a || !b || a === b) return a || b;
  const re = /^([A-Za-z]+) (\d{1,2}), (\d{4})$/;
  const x = re.exec(a);
  const y = re.exec(b);
  if (!x || !y) return `${a} – ${b}`;
  if (x[3] !== y[3]) return `${a} – ${b}`;
  return x[1] === y[1] ? `${x[1]} ${x[2]} – ${y[2]}, ${x[3]}` : `${x[1]} ${x[2]} – ${y[1]} ${y[2]}, ${x[3]}`;
}

/**
 * 2026-12-10 (the user: "At present there is only one date range selection"): since 2026-12-01 a milestone is allotted with one
 * visit range, which milestone 1 still stores as both its BDS and HAP dates (the procedures and the apps read both). True when
 * the HAP dates are missing or the same as the BDS ones: the pages then show the one range; an older case allotted with two
 * different ranges keeps both.
 */
export function oneVisitRange(row: Record<string, unknown> | null | undefined): boolean {
  if (!row) return true;
  const v = (k: string) => String(row[k] ?? '').trim();
  return (!v('HapFromDate') && !v('HapToDate')) || (v('HapFromDate') === v('BdsFromDate') && v('HapToDate') === v('BdsToDate'));
}

/** Client for api/staff/site-assessment (SiteAssessmentController; ConsultancyAllotmentController under /consultancy). */
@Injectable({ providedIn: 'root' })
export class SiteAssessmentApi {
  private readonly http = inject(HttpClient);

  allotments(): Observable<AllotmentsResponse> {
    return this.http.get<AllotmentsResponse>('/api/staff/site-assessment/allotments');
  }

  allot(req: AllotRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>('/api/staff/site-assessment/allotments', req);
  }

  /**
   * 2026-11-18: the agency rejects a unit of its site-assessment allotment. 2026-11-19 (rejection reasons, approved): with a
   * reason of Admin → Rejection Reasons and optional remarks; the reason decides whether it goes to another agency.
   */
  reject(zedId: string, certification: string, rejection: AgencyRejection): Observable<RejectResponse> {
    return this.http.post<RejectResponse>('/api/staff/site-assessment/allotments/reject', { zedId, certification, ...rejection });
  }

  /**
   * 2026-12-17 (certification test): the agency moves an allotted visit (status 8, or 9 once the parameters are allocated) to another
   * date, until the opening meeting. The server checks the assessors are free on the new days and mails the unit and assessors.
   */
  changeVisitDate(zedId: string, certification: string, assessmentDate: string, reason: string | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>('/api/staff/site-assessment/visit-date', { zedId, certification, assessmentDate, reason });
  }

  remoteAssessments(): Observable<Row[]> {
    return this.http.get<Row[]>('/api/staff/site-assessment/remote-assessments');
  }

  coAllotments(): Observable<CoAllotmentsResponse> {
    return this.http.get<CoAllotmentsResponse>('/api/staff/site-assessment/consultancy/allotments');
  }

  coAllot(req: CoAllotRequest): Observable<MessageResponse> {
    return this.http.post<MessageResponse>('/api/staff/site-assessment/consultancy/allotments', req);
  }

  /** 2026-12-01: the CO rejects a milestone with a reason of Admin → Rejection Reasons (Consultancy) and optional remarks. */
  coReject(zedId: string, certification: string, rejection: AgencyRejection): Observable<RejectResponse> {
    return this.http.post<RejectResponse>('/api/staff/site-assessment/consultancy/allotments/reject', { zedId, certification, ...rejection });
  }

  milestone(milestone: number): Observable<Row[]> {
    return this.http.get<Row[]>(`/api/staff/site-assessment/consultancy/milestones/${milestone}`);
  }
}

/** Today in the browser's time zone as yyyy-MM-dd (min of the date picker; the old picker used minDate: today). */
export function todayIso(now = new Date()): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${now.getFullYear()}-${p(now.getMonth() + 1)}-${p(now.getDate())}`;
}

/** 2027-01-02 (rule 89, the user: "Restrict it to 2 months only"): how many months ahead a visit's date may be chosen. */
export const VISIT_MONTHS_AHEAD = 2;

/** The calendars' last day, yyyy-MM-dd (the same day as the server's VisitDates.LastDay: 31 December gives the last day of February). */
export function lastVisitDayIso(now = new Date()): string {
  const d = new Date(now.getFullYear(), now.getMonth() + VISIT_MONTHS_AHEAD, 1);
  d.setDate(Math.min(now.getDate(), new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate()));
  return todayIso(d);
}

/** What a page says about a visit's date after the last day. */
export function visitDateTooFar(): string {
  return t('staff.saAllotment.visitDate.tooFarError', 'Please select a date within {months} months from today.', { months: VISIT_MONTHS_AHEAD });
}

/** http/https address check done before sending (the API checks again). */
export function isWebLink(value: string): boolean {
  const v = value.trim();
  if (!v || /\s/.test(v)) return false;
  try {
    const u = new URL(v);
    return (u.protocol === 'https:' || u.protocol === 'http:') && !!u.hostname;
  } catch {
    return false;
  }
}
