import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { DashboardPortalSwitchComponent } from '../dashboard-portal-switch';
import { PageHead } from '../../msme/shared/page-head';
import { PORTAL_SYSTEM } from '../../portal-system';
import { ChipFilter, FilterChip } from '../chip-filter';
import { staffCrumbs } from '../staff-crumbs';
import { DashIcon } from '../../msme/dashboard/dash-icon';
import { TableExport } from '../table-export';
import { ToastService } from '../toast';
import type { StaffMsmeProfile } from '../msme-profile/msme-profile';
import { TextPipe, t } from '../../content/page-text';

export interface HistoryRow {
  Source_DB: string | null;
  ZedId: string | null;
  Description: string | null;
  CreatedDate: string | null;
  CertificationType: string | null;
  StatusType: string | null;
  MiletoneNo: string | null;
}

/** Who did it (2026-11-17, design 13): the unit, its assessment agency, the assessor, or the ZED team / system; null when the line does not say. */
export type HistoryActor = 'MSME' | 'Agency' | 'Assessor' | 'ZED';

export interface TimelineEvent extends HistoryRow {
  /** What happened, as the code knows it (the STATUS_META key, or Registered / Payment / Accepted); label is the wording shown. */
  kind: string;
  label: string;
  icon: string;
  alert: boolean;
  done: boolean;
  actor: HistoryActor | null;
}

export interface TimelineGroup {
  cert: string;
  title: string;
  start: string | null;
  end: string | null;
  events: TimelineEvent[];
}

/** StatusType -> label and icon, as on the old page (icons replaced by text symbols: no font-awesome here). */
/**
 * 2026-11-17 (design 13): the actor of each status, only where the status itself says who acts: the unit applies and submits
 * its documents; the ZED team allots the agency and certifies; the agency allots its desktop assessor; the assessor raises
 * NCs and completes the desktop assessment. "Assessment Completed" and "Sent to Agency for QC" name no actor: untagged.
 */
// 2026-11-19 ("All page wording"): label() gives the wording the Admin can change (Texts → Page wording, staff.history.event.*).
interface Meta { kind: string; label: () => string; icon: string; alert?: boolean; actor?: HistoryActor }

const STATUS_META: Record<string, Meta> = {
  ApplicationReceived: { kind: 'ApplicationReceived', label: () => t('staff.history.event.applicationReceived', 'Application Received'), icon: '\u{1F4C4}', actor: 'MSME' },
  BasicInfoStatus: { kind: 'BasicInfoStatus', label: () => t('staff.history.event.basicInfo', 'Basic Info & Documents Submitted'), icon: '✎', actor: 'MSME' },
  AgencyAlloted: { kind: 'AgencyAlloted', label: () => t('staff.history.event.agencyAllotted', 'Assessment Agency Allotted'), icon: '☷', actor: 'ZED' },
  DocVerifiAllot: { kind: 'DocVerifiAllot', label: () => t('staff.history.event.assessorAllotted', 'Desktop Assessor Allotted'), icon: '+', actor: 'Agency' },
  NcRaised: { kind: 'NcRaised', label: () => t('staff.history.event.ncRaised', 'Non-Conformance Raised'), icon: '!', alert: true, actor: 'Assessor' },
  NcClosed: { kind: 'NcClosed', label: () => t('staff.history.event.ncClosed', 'Desktop Assessment Completed By Assessor'), icon: '✓', actor: 'Assessor' },
  Completed: { kind: 'Completed', label: () => t('staff.history.event.completed', 'Assessment Completed'), icon: '⚑' },
  GetCertified: { kind: 'GetCertified', label: () => t('staff.history.event.certified', 'Certified'), icon: '★', actor: 'ZED' },
  DirectQC: { kind: 'DirectQC', label: () => t('staff.history.event.directQc', 'Sent to Agency for QC'), icon: '?' },
  // 2026-12-01 (the user: "case send back to assessor is not recorded"): the send backs and the other decisions, each line with
  // who acted and the remarks (CaseHistory.cs; earlier ones copied from BackendChangesHistory by migration 0121).
  'Agency Send back to Assessor': { kind: 'SentBack', label: () => t('staff.history.event.sentBack', 'Sent Back to Assessor'), icon: '↩', alert: true, actor: 'Agency' },
  'MasterAdmin Send back to Assessor from Rejection': { kind: 'SentBack', label: () => t('staff.history.event.sentBack', 'Sent Back to Assessor'), icon: '↩', alert: true, actor: 'ZED' },
  'CO Send back to Consultant': { kind: 'SentBack', label: () => t('staff.history.event.sentBackConsultant', 'Sent Back to Consultant'), icon: '↩', alert: true, actor: 'Agency' },
  'Unit Rejected due to NCs': { kind: 'Rejected', label: () => t('staff.history.event.rejected', 'Certification Rejected'), icon: '✕', alert: true, actor: 'Agency' },
  'MasterAdmin Send back to Agency for Reallocation': { kind: 'SentBackToAgency', label: () => t('staff.history.event.sentBackToAgency', 'Sent Back to Agency for Re-allocation'), icon: '↩', alert: true, actor: 'ZED' },
  'MasterAdmin NC Step Back': { kind: 'NcSteppedBack', label: () => t('staff.history.event.ncSteppedBack', 'Non-Conformance Round Withdrawn'), icon: '↶', actor: 'ZED' },
  'MasterAdmin NC Closure Extended': { kind: 'NcClosureExtended', label: () => t('staff.history.event.ncClosureExtended', 'NC Closure Date Extended'), icon: '⏱', actor: 'ZED' },
};

const REGISTERED: Meta = { kind: 'Registered', label: () => t('staff.history.event.registered', 'Registered on ZED Portal'), icon: '↑', actor: 'MSME' };
const PAYMENT: Meta = { kind: 'Payment', label: () => t('staff.history.event.payment', 'Payment'), icon: '₹', actor: 'MSME' };
const ACCEPTED: Meta = { kind: 'Accepted', label: () => t('staff.history.event.accepted', 'Accepted by Assessor'), icon: '✓', actor: 'Assessor' };
const UNKNOWN: Meta = { kind: '', label: () => '', icon: '•' };

function meta(row: HistoryRow): Meta {
  const m = row.StatusType ? STATUS_META[row.StatusType] : undefined;
  if (m) return m;
  const d = (row.Description ?? '').toLowerCase();
  if (d.startsWith('registered') || (d.includes('registered') && d.includes('udyam'))) return REGISTERED;
  if (d.includes('payment')) return PAYMENT;
  if (d.includes('accepted by assessor')) return ACCEPTED;
  return UNKNOWN;
}

/**
 * 2026-11-21 (UI audit W7): who acted, from the line itself, for the lines whose status names no actor (16 of 31 events of a
 * unit fell under "Other"): the site assessors' allotment (by the agency), the ZED team's and the system's actions (send
 * back, resets, payment status updates, quality observations, automatic rejections, certificate generation), the agency's
 * send back, and the assessor's rejections, NC closures, schedules and section allocation. Checked in this order.
 */
const ACTOR_PATTERNS: [RegExp, HistoryActor][] = [
  [/^(quality observation|staffaction)$/i, 'ZED'],
  [/\bsa for\b.*\bal+ot+ed\b|\bsite assessor allot/i, 'Agency'],
  [/\bmaster ?admin\b|\bqci\b|manual update|neft admin|certificate & report generated|\breset\b|auto rejected|closed automatically|system job|unit rejected|moved to rejection|recertification/i, 'ZED'],
  [/^agency send back|\bco send back\b/i, 'Agency'],
  [/assessor rejected|sections allocation|nc\(s\) closed|^scheduled on|accepted by assessor/i, 'Assessor'],
  [/^submitted|^registered/i, 'MSME'],
];

/** The actor of a line whose status names none (null when the line does not say). */
export function actorOf(row: Pick<HistoryRow, 'Description' | 'StatusType'>): HistoryActor | null {
  const status = (row.StatusType ?? '').trim();
  const d = (row.Description ?? '').trim();
  for (const [re, actor] of ACTOR_PATTERNS) if ((status && re.test(status)) || re.test(d)) return actor;
  return null;
}

/**
 * 2026-11-21 (UI audit W7): the legacy procedures write "Alotted" (and "Alotted to" with no space before the user ID) into the
 * stored history; shown as "Allotted to …". V4 itself does not write these lines.
 * <p>2026-12-11 (Consultancy Master Admin audit; the user: "Why agency and assessor words are used for handholding module?"):
 * the stored lines are shown tidied, the table is not changed (the TAT reads them): no empty "and" of a site allotment without
 * co-assessors ("Allotted to ZEDCC4631 and and"), "Done by ZEDCC4631 for Gold" (not "ZEDCC4631forGold"), single spaces; and the
 * handholding lines (source HANDHOLDING) in the handholding's words: consultants and Consultant Organisations, the site visit.</p>
 */
export function cleanDescription(text: string | null, source?: string | null, status?: string | null): string | null {
  if (!text) return text;
  let d = text.replace(/\bAl+ot+ed\b/gi, (w) => (w[0] === 'a' ? 'allotted' : 'Allotted')).replace(/\b(Allotted to)(?=[A-Z0-9])/g, '$1 ');
  d = d.replace(/\b(by\s+[A-Z0-9]+?)for\s*(Bronze|Silver|Gold|ZED-?X\b[^\s]*)/gi, '$1 for $2').replace(/\s{2,}/g, ' ').trim();
  const site = /^SA for (\S+) Allotted to\s*(.*)$/i.exec(d);
  if (source === 'HANDHOLDING') return handholdingLine(d, status, site);
  if (site) {
    const people = site[2].split(/\band\b/i).map((x) => x.trim()).filter(Boolean);
    return `SA for ${site[1]} Allotted to ${people.join(' and ')}`.trim();
  }
  return d;
}

/** A handholding line in the handholding's words (cleanDescription has already tidied the spelling and spaces). */
function handholdingLine(d: string, status: string | null | undefined, site: RegExpExecArray | null): string {
  if (site) {
    const [lead, co, experts] = site[2].split(/\band\b/i).map((x) => x.trim().replace(/\s*,\s*/g, ', '));
    const who = [
      lead ? t('staff.history.hh.lead', 'lead consultant {id}', { id: lead }) : '',
      co ? t('staff.history.hh.co', 'co-consultants {ids}', { ids: co }) : '',
      experts ? t('staff.history.hh.experts', 'technical experts {ids}', { ids: experts }) : '',
    ].filter(Boolean).join('; ');
    return t('staff.history.hh.consultantsAllotted', '{level} handholding: consultants allotted, {who}', { level: site[1], who });
  }
  if (/^Sections allocation done/i.test(d)) return t('staff.history.hh.sections', 'Parameters allocated by the lead consultant to the co-consultants');
  const co = /^DA for (\S+) Allotted to Agency\s*(\S*)/i.exec(d);
  if (co) return t('staff.history.hh.coAllotted', '{level} handholding allotted to Consultant Organisation {id}', { level: co[1], id: co[2] });
  const scheduled = /^Scheduled on\s*(.*)$/i.exec(d);
  if (status === 'ScheduledOn' && scheduled) return t('staff.history.hh.scheduled', 'Site visit scheduled on {date}', { date: scheduled[1] });
  const from = /^BDS Start Date:\s*(.*)$/i.exec(d);
  if (from) return t('staff.history.hh.visitFrom', 'Site visit from {date}', { date: from[1] });
  const review = /^PR\s*(\d+)\s*Date:\s*(.*)$/i.exec(d);
  if (review) return t('staff.history.hh.reviewVisit', 'Progress review {number} visit on {date}', { number: review[1], date: review[2] });
  const meeting = /^(Open|Close) Meeting Done by (\S+) for (\S+)$/i.exec(d);
  if (meeting) {
    return meeting[1].toLowerCase() === 'open'
      ? t('staff.history.hh.opening', 'Opening meeting done by consultant {id} ({level})', { id: meeting[2], level: meeting[3] })
      : t('staff.history.hh.closing', 'Closing meeting done by consultant {id} ({level})', { id: meeting[2], level: meeting[3] });
  }
  return d.replace(/^Agency Completed On\b/i, () => t('staff.history.hh.coCompleted', 'Consultant Organisation completed on'));
}

/**
 * 2026-12-11: the handholding lines that repeat another since the one site visit range (2026-12-01): the allotment writes "Completed
 * On" with the visit date of its "Scheduled on", and "HAP Start Date" with the BDS date (empty from milestone 2). Not shown; a HAP date
 * other than the allotment's BDS date (a case allotted with two ranges) still is.
 */
export function repeatsAnother(row: HistoryRow, rows: readonly HistoryRow[]): boolean {
  if (row.Source_DB !== 'HANDHOLDING') return false;
  if (row.StatusType === 'AllocationCompleted') return rows.some((r) => r !== row && r.Source_DB === 'HANDHOLDING' && r.StatusType === 'ScheduledOn' && r.CreatedDate === row.CreatedDate);
  if (row.StatusType !== 'HapScheduledOn') return false;
  const value = (r: HistoryRow) => (r.Description ?? '').replace(/^[^:]*:/, '').trim();
  const hap = value(row);
  return !hap || rows.some((r) => r.Source_DB === 'HANDHOLDING' && r.StatusType === 'BdsScheduledOn' && r.CreatedDate === row.CreatedDate && value(r) === hap);
}

/**
 * An actor (MSME, Agency, Assessor, ZED, Other) as shown; the code value stays for the filter and data-actor. 2026-12-11 (the user:
 * "It should be consultant organisation and Consultant"): a handholding line's agency is its Consultant Organisation and its assessor
 * the consultant; with no line (the chips and the rail), the handholding portal's words on that portal.
 */
export function actorText(actor: string | null | undefined, source?: string | null): string {
  const handholding = source === 'HANDHOLDING';
  switch (actor) {
    case 'MSME': return t('staff.history.actor.msme', 'MSME');
    case 'CO': return t('staff.history.actor.consultantOrganisation', 'Consultant Organisation');
    case 'Consultant': return t('staff.history.actor.consultant', 'Consultant');
    case 'Agency': return handholding ? t('staff.history.actor.consultantOrganisation', 'Consultant Organisation') : t('staff.history.actor.agency', 'Agency');
    case 'Assessor': return handholding ? t('staff.history.actor.consultant', 'Consultant') : t('staff.history.actor.assessor', 'Assessor');
    case 'ZED': return t('staff.history.actor.zed', 'ZED');
    case 'Other': return t('staff.history.actor.other', 'Other');
    default: return actor ?? '';
  }
}

/** 2026-12-11: the status labels of the handholding lines, where the certification's say "assessment", "assessor" or "certification". */
const HANDHOLDING_LABELS: Record<string, () => string> = {
  AgencyAlloted: () => t('staff.history.hh.event.coAllotted', 'Consultant Organisation Allotted'),
  DocVerifiAllot: () => t('staff.history.hh.event.consultantAllotted', 'Consultant Allotted'),
  Completed: () => t('staff.history.hh.event.completed', 'Milestone Completed'),
  Rejected: () => t('staff.history.hh.event.rejected', 'Handholding Rejected'),
  Accepted: () => t('staff.history.hh.event.accepted', 'Accepted by Consultant'),
};

export const HISTORY_ACTORS: HistoryActor[] = ['MSME', 'Agency', 'Assessor', 'ZED'];

/**
 * 2026-12-15 (the user, Consultancy ZED ID History: the Bronze lines' agency and assessor were counted as "Consultant Organisation 1"
 * and "Consultant 1"): who acted, as the chips and the rail count it. A handholding line's agency is its Consultant Organisation (CO)
 * and its assessor the consultant; a certification line keeps its agency and assessor, on every portal.
 */
export type HistoryRole = HistoryActor | 'CO' | 'Consultant';
export function roleOf(e: Pick<TimelineEvent, 'actor' | 'Source_DB'>): HistoryRole | null {
  if (e.Source_DB === 'HANDHOLDING' && e.actor === 'Agency') return 'CO';
  if (e.Source_DB === 'HANDHOLDING' && e.actor === 'Assessor') return 'Consultant';
  return e.actor;
}
/** The chips in order; the portal's own pair always shows, the other pair only when the history has its lines. */
const ROLES: HistoryRole[] = ['MSME', 'Agency', 'Assessor', 'CO', 'Consultant', 'ZED'];
function rolesShown(counts: Record<string, number>): HistoryRole[] {
  const own: HistoryRole[] = PORTAL_SYSTEM === 'consultancy' ? ['CO', 'Consultant'] : ['Agency', 'Assessor'];
  return ROLES.filter((r) => r === 'MSME' || r === 'ZED' || own.includes(r) || counts[r] > 0);
}
/** The chip of the events no portal is named for. */
export const OTHER = 'Other';

/** The searched ZED IDs kept in this browser (newest first). */
export const RECENT_KEY = 'zed.staff.history.recent';
const RECENT_MAX = 5;

function readRecent(): string[] {
  try {
    const v = JSON.parse(localStorage.getItem(RECENT_KEY) ?? '[]');
    return Array.isArray(v) ? v.filter((x): x is string => typeof x === 'string' && /^[A-Z0-9]{3,30}$/.test(x)).slice(0, RECENT_MAX) : [];
  } catch {
    return [];
  }
}

function writeRecent(list: string[]): void {
  try {
    localStorage.setItem(RECENT_KEY, JSON.stringify(list));
  } catch {
    // Storage blocked: the recent searches only last this visit.
  }
}

/** Sorts by date and groups events by certification level and phase (same rules as the old page). */
export function buildTimeline(rows: HistoryRow[]): TimelineGroup[] {
  const sorted = [...rows].filter((r) => !repeatsAnother(r, rows))
    .sort((a, b) => new Date(a.CreatedDate ?? 0).getTime() - new Date(b.CreatedDate ?? 0).getTime());
  const groups: TimelineGroup[] = [];
  const byKey = new Map<string, TimelineGroup>();
  for (const r of sorted) {
    const m = meta(r);
    const handholding = r.Source_DB === 'HANDHOLDING';
    // 2026-12-11: the handholding of a level is its own group ("Gold Handholding"), apart from the level's certification.
    const phase = r.Source_DB === 'SURVEILLANCE' ? 'Surveillance' : handholding && r.CertificationType ? 'Handholding' : 'Certification';
    const cert = r.CertificationType ?? '';
    const key = `${cert}|${phase}`;
    let g = byKey.get(key);
    if (!g) {
      const title = !cert ? t('staff.history.group.registration', 'Registration')
        : phase === 'Surveillance' ? t('staff.history.group.surveillance', '{level} Surveillance', { level: cert })
        : phase === 'Handholding' ? t('staff.history.group.handholding', '{level} Handholding', { level: cert })
        : t('staff.history.group.certification', '{level} Certification', { level: cert });
      g = { cert, title, start: r.CreatedDate, end: r.CreatedDate, events: [] };
      byKey.set(key, g);
      groups.push(g);
    }
    g.end = r.CreatedDate;
    const label = (handholding && HANDHOLDING_LABELS[m.kind]) || m.label;
    g.events.push({ ...r, Description: cleanDescription(r.Description, r.Source_DB, r.StatusType), kind: m.kind, label: label(), icon: m.icon, alert: !!m.alert,
      done: r.StatusType === 'GetCertified' || r.StatusType === 'Completed', actor: m.actor ?? actorOf(r) });
  }
  return groups;
}

/** One key date of the summary rail. */
export interface KeyDate {
  label: string;
  date: string | null;
}

/** The key dates the history has: registration, then per level its application and its certification. */
export function keyDates(events: TimelineEvent[]): KeyDate[] {
  const first = (test: (e: TimelineEvent) => boolean) => events.find(test)?.CreatedDate ?? null;
  const out: KeyDate[] = [];
  const registered = first((e) => e.kind === 'Registered');
  if (registered) out.push({ label: t('staff.history.keyDate.registered', 'Registered'), date: registered });
  const levels = [...new Set(events.map((e) => e.CertificationType).filter((c): c is string => !!c))];
  for (const level of levels) {
    const applied = first((e) => e.CertificationType === level && e.StatusType === 'ApplicationReceived');
    if (applied) out.push({ label: t('staff.history.keyDate.applied', '{level} applied', { level }), date: applied });
    const certified = first((e) => e.CertificationType === level && e.StatusType === 'GetCertified');
    if (certified) out.push({ label: t('staff.history.keyDate.certified', '{level} certified', { level }), date: certified });
  }
  return out;
}

/**
 * Certification history of a ZED ID across certification, handholding and surveillance (MasterAdmin; on every portal also
 * the dashboard logins, as "Customer History"). Port of Views/Msme/History.cshtml. The old page had no search box and
 * posted an empty ZED ID; here the ZED ID is entered (or given as ?zedId=).
 * 2026-11-17 (the user's staff design 13): a result page: the unit's header (from its profile, when the login may read it)
 * with its MSME profile / assessment details links and the Export, each event tagged with who did it (MSME, Agency,
 * Assessor, ZED; untagged when the line does not say) with filter chips, newest first, the key dates and the counts by
 * actor beside it, and the last searched ZED IDs beside the box (this browser only).
 * <p>2026-11-18 (the user: staff pages 'not aligned with SVG files'): the chips add up: the events no portal is named for
 * (e.g. the handholding lines) get their own "Other" chip and rail bar, so All = the sum of the others; "Recent:" only when
 * there is a recent ZED ID to show; no "By" label; "By portal" in the rail; "✓ … certified" in the unit's header.</p>
 */
@Component({
  selector: 'zed-staff-zed-history',
  imports: [FormsModule, DatePipe, RouterLink, DashboardPortalSwitchComponent, PageHead, ChipFilter, DashIcon, TextPipe],
  templateUrl: './zed-history.html',
  styleUrl: './zed-history.css',
})
export class ZedHistoryPage {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly exporter = inject(TableExport);
  private readonly toast = inject(ToastService);
  private readonly roleId = inject(AuthService).currentUser()?.roleId ?? 0;
  /** The dashboard logins (SuperAdmin, CitizenFeedback, QC) know it as Customer History. */
  private readonly customer = [10, 11, 17].includes(this.roleId);
  protected readonly heading = computed(() => (this.customer ? t('staff.history.customerTitle', 'Customer History') : t('staff.history.title', 'ZED ID History')));
  protected readonly crumbs = computed(() => staffCrumbs({ label: this.heading() }));
  protected readonly actorText = actorText;
  protected readonly actors = computed(() => rolesShown(this.counts()));

  protected zedId = '';
  protected readonly rows = signal<HistoryRow[]>([]);
  protected readonly searched = signal('');
  protected readonly loading = signal(false);
  protected readonly loaded = signal(false);
  protected readonly error = signal('');
  protected readonly recent = signal<string[]>(readRecent());
  /** The unit's profile for the header (null when the login may not read it or it is not loaded). */
  protected readonly profile = signal<StaffMsmeProfile | null>(null);
  protected readonly actor = signal('');
  protected readonly newestFirst = signal(true);
  protected readonly exporting = signal(false);

  protected readonly groups = computed(() => buildTimeline(this.rows()));
  protected readonly events = computed(() => this.groups().flatMap((g) => g.events).sort(
    (a, b) => new Date(a.CreatedDate ?? 0).getTime() - new Date(b.CreatedDate ?? 0).getTime()));
  protected readonly latest = computed(() => this.events().at(-1) ?? null);
  /**
   * 2026-12-15: the current stage. On the Consultancy portal, the latest handholding step; with no handholding yet, the latest line
   * named with its level ("Bronze: Accepted by Assessor"), so a certification step does not read as the handholding's.
   */
  protected readonly stage = computed(() => {
    const text = (e: TimelineEvent | null | undefined) => (e ? e.label || e.Description || '' : '');
    if (PORTAL_SYSTEM !== 'consultancy') return text(this.latest());
    const hh = [...this.events()].reverse().find((e) => e.Source_DB === 'HANDHOLDING');
    if (hh) return text(hh);
    const last = this.latest();
    return last?.CertificationType && last.Source_DB === 'CERTIFICATION' ? `${last.CertificationType}: ${text(last)}` : text(last);
  });
  protected readonly dates = computed(() => keyDates(this.events()));
  protected readonly counts = computed(() => {
    const out: Record<string, number> = {};
    for (const a of ROLES) out[a] = this.events().filter((e) => roleOf(e) === a).length;
    return out;
  });
  /** Events whose line names no portal (the "Other" chip; shown only when there are some). */
  protected readonly others = computed(() => this.events().filter((e) => !e.actor).length);
  protected readonly maxCount = computed(() => Math.max(1, this.others(), ...ROLES.map((a) => this.counts()[a])));
  protected readonly chips = computed<FilterChip[]>(() => [
    { key: '', label: t('staff.history.chip.all', 'All'), count: this.events().length },
    ...this.actors().map((a) => ({ key: a, label: actorText(a), count: this.counts()[a] })),
    ...(this.others() ? [{ key: OTHER, label: actorText(OTHER), count: this.others() }] : []),
  ]);
  /** The recent ZED IDs other than the one shown ("Recent:" is hidden when there is none). */
  protected readonly recentShown = computed(() => this.recent().filter((r) => r !== this.searched()));
  /** The timeline as shown: the actor chosen, newest (or oldest) first, still grouped by level and phase. */
  protected readonly shownGroups = computed(() => {
    const a = this.actor();
    const groups = this.groups()
      .map((g) => ({ ...g, events: a ? g.events.filter((e) => (a === OTHER ? !e.actor : roleOf(e) === a)) : g.events }))
      .filter((g) => g.events.length);
    return this.newestFirst() ? groups.reverse().map((g) => ({ ...g, events: [...g.events].reverse() })) : groups;
  });
  /** The level of the latest event, and whether the history shows it certified. */
  protected readonly level = computed(() => {
    const level = [...this.events()].reverse().find((e) => e.CertificationType)?.CertificationType ?? null;
    return level ? { level, certified: this.events().some((e) => e.CertificationType === level && e.StatusType === 'GetCertified') } : null;
  });
  protected readonly unitName = computed(() => {
    const p = this.profile();
    return p ? String(p.unit['PUnitName'] ?? '') || String(p.enterprise['EnterpriseName'] ?? '') : '';
  });
  protected readonly unitLine = computed(() => {
    const p = this.profile();
    if (!p) return '';
    const v = (row: Record<string, unknown>, f: string) => String(row[f] ?? '').trim();
    return [v(p.enterprise, 'UdyogAadharNo'), [v(p.unit, 'PDistrictName'), v(p.unit, 'PStateName')].filter(Boolean).join(', '), v(p.enterprise, 'EnterpriseTypee')]
      .filter(Boolean).join(' · ');
  });
  /** Assessment details of the latest level (the assessment pages are not on the consultancy portal). */
  protected readonly assessmentLink = computed(() => {
    const l = this.level();
    return l && PORTAL_SYSTEM !== 'consultancy' ? ['/staff/assessment/da-details', this.searched(), l.level] : null;
  });

  constructor() {
    const initial = inject(ActivatedRoute).snapshot.queryParamMap.get('zedId');
    if (initial) {
      this.zedId = initial;
      void this.search();
    }
  }

  /** "4 events" beside a group. */
  protected eventsText(n: number): string {
    return n === 1 ? t('staff.history.group.event', '{count} event(s)', { count: n }) : t('staff.history.group.events', '{count} event(s)', { count: n });
  }

  /** The empty timeline of an actor chip. */
  protected noneText(): string {
    const a = this.actor();
    return t('staff.history.filteredEmpty', 'No {actor} events in this history.', { actor: a === OTHER ? t('staff.history.actor.otherLower', 'other') : actorText(a) });
  }

  protected pick(id: string): void {
    this.zedId = id;
    void this.search();
  }

  protected async search(): Promise<void> {
    const id = this.zedId.trim().toUpperCase();
    this.error.set('');
    if (!/^[A-Za-z0-9]{3,30}$/.test(id)) {
      this.error.set(t('staff.history.zedIdError', 'Please enter a valid ZED ID.'));
      return;
    }
    this.loading.set(true);
    this.actor.set('');
    this.profile.set(null);
    try {
      this.rows.set(await firstValueFrom(this.http.get<HistoryRow[]>(`/api/staff/history/${encodeURIComponent(id)}`)));
      this.searched.set(id);
      this.remember(id);
      void this.router.navigate([], { queryParams: { zedId: id }, replaceUrl: true });
      if (this.rows().length) void this.loadProfile(id);
    } catch (err) {
      this.rows.set([]);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
      this.loaded.set(true);
    }
  }

  /** 2026-12-01 (the user, Dashboard Admin: "Introduce refresh button"): the shown unit's history again, its actor chip kept. */
  protected async refresh(): Promise<void> {
    const id = this.searched();
    if (!id || this.loading()) return;
    this.loading.set(true);
    this.error.set('');
    try {
      this.rows.set(await firstValueFrom(this.http.get<HistoryRow[]>(`/api/staff/history/${encodeURIComponent(id)}`)));
      if (this.rows().length) void this.loadProfile(id);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  /** The header's name, Udyam number and place (optional: without them the header shows the ZED ID only). */
  private async loadProfile(id: string): Promise<void> {
    try {
      const p = await firstValueFrom(this.http.get<StaffMsmeProfile>(`/api/staff/msme-profile/${encodeURIComponent(id)}`));
      if (this.searched() === id) this.profile.set(p);
    } catch {
      this.profile.set(null);
    }
  }

  private remember(id: string): void {
    const list = [id, ...this.recent().filter((x) => x !== id)].slice(0, RECENT_MAX);
    this.recent.set(list);
    writeRecent(list);
  }

  protected async export(): Promise<void> {
    this.exporting.set(true);
    try {
      await this.exporter.xlsx(`zed-id-history-${this.searched()}`, [{
        name: 'History',
        columns: [
          t('staff.history.export.column.date', 'Date'), t('staff.history.export.column.by', 'By'), t('staff.history.export.column.event', 'Event'),
          t('staff.history.export.column.description', 'Description'), t('staff.history.export.column.level', 'Level'),
          t('staff.history.export.column.phase', 'Phase'), t('staff.history.export.column.portal', 'Portal'),
        ],
        rows: this.events().map((e) => [e.CreatedDate, e.actor ? actorText(e.actor, e.Source_DB) : '', e.label, e.Description, e.CertificationType,
          e.Source_DB === 'SURVEILLANCE' ? t('staff.history.export.phase.surveillance', 'Surveillance')
            : e.CertificationType ? t('staff.history.export.phase.certification', 'Certification') : t('staff.history.export.phase.registration', 'Registration'),
          e.Source_DB]),
      }]);
    } catch (err) {
      this.toast.error(t('staff.history.toast.exportFailed', 'Export failed'), apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }
}
