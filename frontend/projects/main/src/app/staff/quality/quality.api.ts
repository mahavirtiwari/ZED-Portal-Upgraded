import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { MessageResponse } from '@zed/shared';
import { Observable } from 'rxjs';
import { t } from '../../content/page-text';
import { paramNo } from '../../msme/shared/parameter-number';

/** 2026-11-16 (approved): the ZED team's quality observations (api/staff/quality-observations, QualityObservationsController). */

export type QoStatus = 'Open' | 'Responded' | 'Closed';

export interface QoStep {
  /** 2026-12-14: 'FollowUp', the ZED team's follow-up (the observation waits for the agency's reply again). */
  kind: 'Raised' | 'Responded' | 'FollowUp' | 'Closed' | 'Reopened';
  text: string | null;
  at: string | null;
  by: string | null;
  byName: string | null;
}

export interface QoObservation {
  id: number;
  zedId: string;
  certification: string;
  status: QoStatus;
  text: string | null;
  raisedOn: string | null;
  raisedBy: string | null;
  raisedByName: string | null;
  round: number;
  stage: string | null;
  refType: string | null;
  refId: string | null;
  refLabel: string | null;
  category: string | null;
  severity: 'Minor' | 'Major' | 'Critical' | null;
  about: 'Desktop' | 'Lead' | 'Co' | 'Agency' | null;
  aboutUserId: string | null;
  aboutName: string | null;
  agencyId: string | null;
  agencyName: string | null;
  history: QoStep[];
  replyHours: number | null;
  closeHours: number | null;
  reopens: number;
  /** 2026-12-14: the ZED team's follow-ups so far. */
  followUps: number;
}

export interface QoUnitView {
  canRaise: boolean;
  canRespond: boolean;
  canClose: boolean;
  items: QoObservation[];
  /** 2026-11-17: the Admin's reasons in use (Admin → Observation reasons), each with the severity it carries (master admin only). */
  reasons: QoReason[];
  /**
   * 2026-12-22 (the user: "If I have selected [an assessor], it should go to the [assessor]… If I have selected agency, it will go to
   * agency only"): the observations this login may reply to; the others it reads only.
   */
  replyIds?: number[];
  /** 2026-12-22 (the user: "please also add name of assessment agency and assessors"): who is on the case (none where names are hidden). */
  people?: QoCasePeople | null;
}

/** A person on the case: the agency (consultant organisation) or an assessor with its part (Desktop / Lead / Co). */
export interface QoCasePerson {
  part: 'Agency' | 'Desktop' | 'Lead' | 'Co';
  userId: string;
  name: string | null;
}

export interface QoCasePeople {
  agency: QoCasePerson | null;
  assessors: QoCasePerson[];
  /** The case's flow (Desktop, Remote, Onsite, DesktopRemote, DesktopOnsite); none on the Consultancy portal. */
  flow: string | null;
}

export type QoSeverity = 'Minor' | 'Major' | 'Critical';

export interface QoReason {
  id: string;
  text: string;
  severity: QoSeverity;
}

/** Something on the page an observation can be about. */
export interface QoTarget {
  type: 'Overall' | 'Requirement' | 'Product' | 'Photo' | 'Meeting' | 'Attendance' | 'Section';
  id: string | null;
  label: string;
  /** 2026-12-15 (the "About" picker, Option A): the parameter a requirement is listed under, e.g. "2 · Swachh Workplace". */
  group?: string;
}

/**
 * 2026-12-22 (the user: "I am not able to see the assessment detail of the listed case"): a details page of a case, as the server worked it
 * out for this login (QualityCaseLinks): the desktop details, the site details, or (Consultancy) the milestone page. An assessor gets them
 * only while its own part of the case is open; none once it is on its Completed list.
 */
export interface QoDetailsLink {
  kind: 'Desktop' | 'Site' | 'Milestone';
  route: string;
}

/** A case of the list ("ZEDID|Level"): its flow, status and the details pages this login may open. */
export interface QoCase {
  flow: string | null;
  status: number;
  links: QoDetailsLink[];
}

export interface QoList {
  items: QoObservation[];
  canClose: boolean;
  canRespond?: boolean;
  /** 2026-12-22: the observations of the list this login may reply to. */
  replyIds?: number[];
  units?: Record<string, string>;
  cases?: Record<string, QoCase>;
}

/**
 * 2026-12-15: the requirements of a review page an observation can be about, from the page's parameter rows (`sections`) and
 * requirement rows: "{shown parameter number}.{requirement code} {name}", listed under "{shown parameter number} · {parameter
 * name}" (matched by SectionCode). The desktop, remote and site assessment pages and the handholding milestone page share it.
 */
export function requirementTargets(sections: readonly Readonly<Record<string, unknown>>[] | null | undefined,
  requirements: readonly Readonly<Record<string, unknown>>[] | null | undefined): QoTarget[] {
  const code = (row: Readonly<Record<string, unknown>>) => String(row['SectionCode'] ?? '').trim();
  const groups = new Map<string, string>();
  for (const s of sections ?? []) {
    const c = code(s);
    if (c && !groups.has(c)) groups.set(c, [paramNo(s), String(s['SectionName'] ?? '').trim()].filter(Boolean).join(' · '));
  }
  return (requirements ?? []).map((r) => ({
    type: 'Requirement' as const,
    id: String(r['Id'] ?? ''),
    label: `${paramNo(r)}.${r['RequirementCode'] ?? ''} ${(r['RequirementName'] as string | undefined) ?? ''}`.trim(),
    group: groups.get(code(r)) || undefined,
  }));
}

/**
 * 2026-12-03 (the user: "In observations, site tour, opening meeting, basic info, closing meeting etc are missing"): a part of
 * the case an observation can be about besides its requirements, kept as QoRefType 'Section' with the code below as QoRefId
 * (QualityObservations.Sections on the server).
 */
export type QoSection = 'plan' | 'opening' | 'basic' | 'siteTour' | 'evidence' | 'closing' | 'attendance' | 'esg'
  | 'consultancyPlan' | 'trainings' | 'ownerVideo';

/** The site assessment page's parts (sa-details tabs): the panel's default. */
export const QO_SITE_SECTIONS: QoSection[] = ['plan', 'opening', 'basic', 'siteTour', 'closing', 'attendance'];

/**
 * 2026-12-14 (the user: "In consultancy … site tour, training, etc. are missing like in assessment"): a handholding milestone's own
 * parts, in the order of the consultant app's milestones; its parameters follow in their own group.
 */
export const QO_MILESTONE_SECTIONS: QoSection[] = ['consultancyPlan', 'attendance', 'opening', 'basic', 'siteTour', 'trainings', 'ownerVideo', 'closing'];

/** A section as shown (read when showing, so the Admin's wording shows); an unknown code shows as it is. */
export function sectionLabel(code: string | null | undefined): string {
  switch (code) {
    case 'plan': return t('staff.quality.section.plan.label', 'Assessment plan');
    case 'opening': return t('staff.quality.section.opening.label', 'Opening meeting');
    case 'basic': return t('staff.quality.section.basic.label', 'Basic information');
    case 'siteTour': return t('staff.quality.section.siteTour.label', 'Site tour');
    case 'evidence': return t('staff.quality.section.evidence.label', 'Assessment evidence');
    case 'closing': return t('staff.quality.section.closing.label', 'Closing meeting');
    case 'attendance': return t('staff.quality.section.attendance.label', 'Attendance');
    case 'esg': return t('staff.quality.section.esg.label', 'ESG compliance');
    case 'consultancyPlan': return t('staff.quality.section.consultancyPlan.label', 'Consultancy plan');
    case 'trainings': return t('staff.quality.section.trainings.label', 'Trainings');
    case 'ownerVideo': return t('staff.quality.section.ownerVideo.label', 'Owner video bytes');
    default: return code ?? '';
  }
}

/** What an observation is about, as shown: the whole assessment (milestone), a section (by its code) or the item's label. */
export function refText(o: Pick<QoObservation, 'refType' | 'refId' | 'refLabel'>, handholding: boolean): string {
  if (o.refType === 'Section' && o.refId) {
    const shown = sectionLabel(o.refId);
    return shown !== o.refId ? shown : o.refLabel || shown;
  }
  if (o.refLabel) return o.refLabel;
  if (o.refType === 'Overall' || !o.refType)
    return handholding ? t('staff.quality.item.wholeMilestone.label', 'Whole milestone') : t('staff.quality.item.wholeAssessment.label', 'Whole assessment');
  return o.refType;
}

export interface QoRaise {
  refType: string;
  refId: string | null;
  refLabel: string | null;
  /** The reason's key; the severity is the reason's. */
  category: string;
  about: string;
  text: string;
}

export interface QoStanding {
  kind: 'Agency' | 'Assessor';
  userId: string;
  name: string | null;
  agencyId: string | null;
  assessments: number;
  total: number;
  open: number;
  responded: number;
  closed: number;
  minor: number;
  major: number;
  critical: number;
  reopens: number;
  avgReplyHours: number | null;
  avgCloseHours: number | null;
  score: number;
  rank: number;
}

export interface QoDashboard {
  agencies: QoStanding[];
  assessors: QoStanding[];
  total: number;
  open: number;
  responded: number;
  closed: number;
  avgReplyHours: number | null;
  avgCloseHours: number | null;
  categories: { category: string; total: number; major: number }[];
}

/**
 * 2026-11-18 (the user): the lists' and the dashboard's filter: a preset period (days) or a custom range (from / to as
 * yyyy-MM-dd, on the date the observation was raised), and the certification level (empty = every level).
 */
export interface QoFilter {
  days?: number | null;
  from?: string | null;
  to?: string | null;
  level?: string | null;
}

const API = '/api/staff/quality-observations';

function withQuery(url: string, f: QoFilter, status: QoStatus | '' = ''): string {
  const q = new URLSearchParams();
  if (status) q.set('status', status);
  if (f.days) q.set('days', String(f.days));
  if (f.from) q.set('from', f.from);
  if (f.to) q.set('to', f.to);
  if (f.level) q.set('level', f.level);
  const qs = q.toString();
  return qs ? `${url}?${qs}` : url;
}

@Injectable({ providedIn: 'root' })
export class QualityApi {
  private readonly http = inject(HttpClient);

  unit(zedId: string, certification: string): Observable<QoUnitView> {
    return this.http.get<QoUnitView>(`${API}/${encodeURIComponent(zedId)}/${encodeURIComponent(certification)}`);
  }

  raise(zedId: string, certification: string, body: QoRaise): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${API}/${encodeURIComponent(zedId)}/${encodeURIComponent(certification)}`, body);
  }

  respond(id: number, text: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${API}/items/${id}/respond`, { text });
  }

  close(id: number, text: string | null): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${API}/items/${id}/close`, { text });
  }

  /** 2026-12-14: a follow-up (no reply, or the reply is not enough); the observation stays open, waiting for the agency again. */
  followUp(id: number, text: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${API}/items/${id}/follow-up`, { text });
  }

  reopen(id: number, text: string): Observable<MessageResponse> {
    return this.http.post<MessageResponse>(`${API}/items/${id}/reopen`, { text });
  }

  list(status: QoStatus | '' = '', filter: QoFilter = {}): Observable<QoList> {
    return this.http.get<QoList>(withQuery(API, filter, status));
  }

  dashboard(filter: QoFilter = {}): Observable<QoDashboard> {
    return this.http.get<QoDashboard>(withQuery(`${API}/dashboard`, filter));
  }
}

// ------------------------------------------------------------------ 2026-11-17 (approved): submission checklists

/** An item the pop-up asks (api/staff/submission-checklists/items/{code}, or the final-submit check's "checklist"). */
export interface ChecklistItem {
  id: string;
  text: string;
}

export type ChecklistCode = 'agency-qc' | 'assessor-submit' | 'co-qc' | 'consultant-submit' | 'incentive-officer-submit' | 'incentive-agency-qc';

/** The ticks recorded with one submission. */
export interface ChecklistRecord {
  id: number;
  checklist: ChecklistCode | string;
  title: string;
  stage: string | null;
  round: number | null;
  role: string | null;
  byName: string | null;
  at: string | null;
  items: string[];
}

const CHECKLIST_API = '/api/staff/submission-checklists';

@Injectable({ providedIn: 'root' })
export class SubmissionChecklistApi {
  private readonly http = inject(HttpClient);

  items(code: ChecklistCode, stage?: string): Observable<{ title: string; items: ChecklistItem[] }> {
    const q = stage ? `?stage=${encodeURIComponent(stage)}` : '';
    return this.http.get<{ title: string; items: ChecklistItem[] }>(`${CHECKLIST_API}/items/${code}${q}`);
  }

  records(zedId: string, certification: string): Observable<ChecklistRecord[]> {
    return this.http.get<ChecklistRecord[]>(`${CHECKLIST_API}/${encodeURIComponent(zedId)}/${encodeURIComponent(certification)}`);
  }
}

/**
 * Whose work an observation is about, as shown (handholding, on the consultancy portal: consultants and the Consultant
 * Organisation). Read it when showing (not into a class field), so the Admin's wording shows.
 */
export function aboutLabels(system: string): Record<string, string> {
  return system === 'consultancy'
    ? {
        Desktop: t('staff.quality.about.consultancy.desktop.label', 'Consultant'), Lead: t('staff.quality.about.consultancy.lead.label', 'Lead consultant'),
        Co: t('staff.quality.about.consultancy.co.label', 'Co-consultant'), Agency: t('staff.quality.about.consultancy.agency.label', 'The consultant organisation'),
      }
    : {
        Desktop: t('staff.quality.about.desktop.label', 'Desktop assessor'), Lead: t('staff.quality.about.lead.label', 'Lead assessor'),
        Co: t('staff.quality.about.co.label', 'Co-assessor'), Agency: t('staff.quality.about.agency.label', 'The agency'),
      };
}

/** A severity as shown (the code value stays for logic and styles). */
export function severityLabel(s: QoSeverity | string | null | undefined): string {
  switch (s) {
    case 'Minor': return t('staff.quality.severity.minor.label', 'Minor');
    case 'Major': return t('staff.quality.severity.major.label', 'Major');
    case 'Critical': return t('staff.quality.severity.critical.label', 'Critical');
    default: return s ?? '';
  }
}

/** An observation's status as shown ("Responded" shows as Replied). */
export function statusLabel(s: QoStatus | string | null | undefined): string {
  switch (s) {
    case 'Open': return t('staff.quality.status.open.label', 'Open');
    case 'Responded': return t('staff.quality.status.replied.label', 'Replied');
    case 'Closed': return t('staff.quality.status.closed.label', 'Closed');
    default: return s ?? '';
  }
}

/** A step of an observation's time history as shown. */
export function stepLabel(kind: QoStep['kind'] | string): string {
  switch (kind) {
    case 'Raised': return t('staff.quality.step.raised.label', 'Raised');
    case 'Responded': return t('staff.quality.step.responded.label', 'Responded');
    case 'Closed': return t('staff.quality.step.closed.label', 'Closed');
    case 'Reopened': return t('staff.quality.step.reopened.label', 'Reopened');
    case 'FollowUp': return t('staff.quality.step.followUp.label', 'Follow-up');
    default: return kind;
  }
}

/**
 * 2026-12-14 (the user: follow-ups on observations): where an observation stands, as its chip shows it: waiting for the agency's
 * (or consultant organisation's) reply, after which follow-up; replied (the ZED team closes it or follows up); closed.
 */
export function stateLabel(o: Pick<QoObservation, 'status' | 'followUps'>, mine = false): string {
  if (o.status === 'Closed') return statusLabel('Closed');
  if (o.status === 'Responded') return statusLabel('Responded');
  // 2026-12-14 (agency and assessor logins): the one who answers reads "your reply".
  if (mine)
    return o.followUps > 0
      ? t('staff.quality.state.followUpYours.label', 'Follow-up {count} · awaiting your reply', { count: o.followUps })
      : t('staff.quality.state.awaitingYours.label', 'Awaiting your reply');
  return o.followUps > 0
    ? t('staff.quality.state.followUp.label', 'Follow-up {count} · awaiting reply', { count: o.followUps })
    : t('staff.quality.state.awaiting.label', 'Awaiting reply');
}

/** 2026-12-22: an observation about the agency (consultant organisation), as opposed to one about an assessor (consultant). */
export function aboutAgency(about: string | null | undefined): boolean {
  return !about || about === 'Agency';
}

/**
 * 2026-12-14: a step's title in a trail: follow-ups numbered, replies by who replies; 2026-12-22 the agency (consultant organisation),
 * or the assessor (consultant) the observation is about.
 */
export function stepTitle(o: Pick<QoObservation, 'history'> & { about?: string | null }, index: number, handholding: boolean): string {
  const h = o.history[index];
  if (h.kind === 'FollowUp') {
    const n = o.history.slice(0, index + 1).filter((s) => s.kind === 'FollowUp').length;
    return t('staff.quality.step.followUpN.label', 'Follow-up {count}', { count: n });
  }
  if (h.kind === 'Responded') {
    if (!aboutAgency(o.about))
      return handholding ? t('staff.quality.step.repliedConsultant.label', 'Consultant replied') : t('staff.quality.step.repliedAssessor.label', 'Assessor replied');
    return handholding ? t('staff.quality.step.repliedCo.label', 'Organisation replied') : t('staff.quality.step.replied.label', 'Agency replied');
  }
  return stepLabel(h.kind);
}

/**
 * 2026-12-14 (the user: many observations on a case; the agency and assessor list): what waits on the login first (the ZED team:
 * replied, to close or follow up; the others: awaiting the agency's reply), then the other open ones, the closed ones last; the
 * order given (newest first) within each.
 */
export function byTurn<T extends Pick<QoObservation, 'status'>>(items: readonly T[], team: boolean): T[] {
  const first = team ? 'Responded' : 'Open';
  const rank = (o: T) => (o.status === first ? 0 : o.status === 'Closed' ? 2 : 1);
  return [...items].sort((a, b) => rank(a) - rank(b));
}

/** 2026-12-22: a details link's wording (the desktop, site or milestone page of the case). */
export function detailsLabel(kind: QoDetailsLink['kind']): string {
  switch (kind) {
    case 'Desktop': return t('staff.quality.details.desktop.link', 'Desktop details');
    case 'Site': return t('staff.quality.details.site.link', 'Site details');
    default: return t('staff.quality.details.milestone.link', 'Milestone details');
  }
}

/**
 * 2026-12-22: the wording of a person's part on the case card: the agency (consultant organisation), the desktop assessor, the lead
 * assessor (the remote assessor in a remote flow; the lead consultant in handholding) and each co-assessor (co-consultant).
 */
export function personLabel(part: QoCasePerson['part'], flow: string | null, system: string): string {
  const cons = system === 'consultancy';
  switch (part) {
    case 'Agency': return cons ? t('staff.quality.case.agency.consultancy.label', 'Consultant organisation') : t('staff.quality.case.agency.label', 'Assessment agency');
    case 'Desktop': return t('staff.quality.case.desktop.label', 'Desktop assessor');
    case 'Lead': return cons ? t('staff.quality.case.lead.consultancy.label', 'Lead consultant')
      : flow === 'Remote' || flow === 'DesktopRemote' ? t('staff.quality.case.remote.label', 'Remote assessor') : t('staff.quality.case.lead.label', 'Lead assessor');
    default: return cons ? t('staff.quality.case.co.consultancy.label', 'Co-consultant') : t('staff.quality.case.co.label', 'Co-assessor');
  }
}
