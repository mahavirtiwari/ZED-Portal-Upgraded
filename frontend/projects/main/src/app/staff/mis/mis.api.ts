import { formatDate } from '@angular/common';
import { t } from '../../content/page-text';

/**
 * 2026-12-03 (approved MIS module): the MIS pages' API (Zed.Portal Features/Staff/Mis): the dashboard (MisDashboardController), the
 * Admin's targets (MisTargetsController) and an owner's own targets (MisMyController).
 */
export const MIS_DASHBOARD_API = '/api/staff/mis-dashboard';
export const MIS_TARGETS_API = '/api/staff/mis-targets';
export const MIS_MY_API = '/api/staff/mis-my';
export const MIS_REPORT_ROUTE = '/staff/mis-report';

export type MisPeriodType = 'Year' | 'Quarter' | 'Month';
export type MisRag = 'green' | 'amber' | 'red';
export interface MisOption { code: string; name: string }

export interface MisTrendPoint { month: string; achieved: number | null; frozen: boolean }

export interface MisScoreRow {
  indicatorId: number;
  code: string;
  name: string;
  goalId: number;
  goalName: string;
  /** 'System' (counted by the portal) or 'Owner' (entered by its owner). */
  kind: string;
  /** 'Count' or 'INR'. */
  unit: string;
  measure: string | null;
  /** 'National' or 'State'. */
  targetScope: string;
  ownerId: number | null;
  ownerName: string | null;
  greenAt: number;
  amberAt: number;
  target: number | null;
  achieved: number | null;
  percent: number | null;
  rag: MisRag | null;
  trend: MisTrendPoint[];
  projected: number | null;
  projectedPercent: number | null;
  projectedRag: MisRag | null;
  frozen: boolean;
  unavailable: boolean;
}

export interface MisHeatCell { indicatorId: number; stateCode: string; achieved: number | null; target: number | null; percent: number | null; rag: MisRag | null }

export interface MisNote {
  noteId: number;
  indicatorId: number;
  monthStart: string;
  note: string;
  action: string | null;
  enteredBy: string;
  enteredByName: string | null;
  onBehalf: boolean;
  enteredOn: string;
}

export interface MisEntry {
  entryId: number;
  monthStart: string;
  stateCode: string;
  achieved: number;
  remark: string | null;
  proofName: string | null;
  enteredBy: string;
  enteredByName: string | null;
  onBehalf: boolean;
  enteredOn: string;
  frozen: boolean;
}

export interface MisHistory { entries: MisEntry[]; notes: MisNote[]; frozenMonths: string[] }

export interface MisPeriodView { type: MisPeriodType; fyStart: number; no: number; label: string; from: string; to: string; months: string[] }

export interface MisDashboardResponse {
  generatedAt: string;
  period: MisPeriodView;
  rows: MisScoreRow[];
  heat: {
    states: MisOption[];
    indicators: { indicatorId: number; code: string; name: string; unit: string; targetScope: string; goalId: number }[];
    cells: MisHeatCell[];
  };
  notes: MisNote[];
  options: { fys: number[]; currentFy: number; goals: MisOption[]; owners: MisOption[]; states: MisOption[] };
  /** The state names the user's dashboard covers; null = all India. */
  scopeStates: string[] | null;
  unavailable: string[];
  frozenMonths: string[];
  canEdit: boolean;
  isAdmin: boolean;
}

export interface MisNotesResponse { indicatorId: number; name: string; notes: MisNote[] }

/** The dashboard's filters (the query of GET api/staff/mis-dashboard, and of the report page). */
export interface MisFilter { type: MisPeriodType; fy: number | null; no: number; state: string; goal: string; owner: string }

export const NO_MIS_FILTER: MisFilter = { type: 'Year', fy: null, no: 0, state: '', goal: '', owner: '' };

/** The filters as a query, blanks left out (the year has no number). */
export function misQuery(f: MisFilter): Record<string, string> {
  const q: Record<string, string> = { type: f.type };
  if (f.fy) q['fy'] = String(f.fy);
  if (f.type !== 'Year' && f.no) q['no'] = String(f.no);
  if (f.state) q['state'] = f.state;
  if (f.goal) q['goal'] = f.goal;
  if (f.owner) q['owner'] = f.owner;
  return q;
}

/** The filters of a query (the report page's address). */
export function misFilterOf(q: Record<string, string | undefined>): MisFilter {
  const type = (['Year', 'Quarter', 'Month'] as const).find((x) => x === q['type']) ?? 'Year';
  const fy = Number(q['fy']);
  const no = Number(q['no']);
  return { type, fy: Number.isInteger(fy) && fy > 2000 ? fy : null, no: type === 'Year' || !Number.isInteger(no) ? 0 : no, state: q['state'] ?? '', goal: q['goal'] ?? '', owner: q['owner'] ?? '' };
}

/** "FY 2026-27". */
export function fyLabel(fy: number): string {
  return t('staff.mis.fyLabel', 'FY {from}-{to}', { from: fy, to: String((fy + 1) % 100).padStart(2, '0') });
}

/** The quarters of a financial year (Q1 = April–June). */
export function misQuarters(fy: number): { no: number; label: string }[] {
  return [1, 2, 3, 4].map((no) => {
    const from = new Date(fy, 3 + 3 * (no - 1), 1);
    const to = new Date(fy, 3 + 3 * (no - 1) + 2, 1);
    return { no, label: t('staff.mis.quarterLabel', 'Q{no} ({from}–{to})', { no, from: formatDate(from, 'MMM', 'en-US'), to: formatDate(to, 'MMM yyyy', 'en-US') }) };
  });
}

/** The months of a financial year (1 = April). */
export function misMonths(fy: number): { no: number; label: string; value: string }[] {
  return Array.from({ length: 12 }, (_, i) => {
    const d = new Date(fy, 3 + i, 1);
    return { no: i + 1, label: formatDate(d, 'MMM yyyy', 'en-US'), value: formatDate(d, 'yyyy-MM', 'en-US') };
  });
}

/** "2026-11-01T00:00:00" → "Nov 2026". */
export function monthLabel(month: string): string {
  return formatDate(month.slice(0, 7) + '-01T00:00:00', 'MMM yyyy', 'en-US');
}

/** "2026-11-01T00:00:00" → "2026-11". */
export function monthValue(month: string): string {
  return month.slice(0, 7);
}

const indian = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 2 });

/** A figure in its unit: "1,25,000" or "₹ 1,25,000"; "–" when there is none. */
export function misAmount(value: number | null | undefined, unit: string): string {
  if (value === null || value === undefined) return '–';
  return unit === 'INR' ? `₹ ${indian.format(value)}` : indian.format(value);
}

export function misPercent(value: number | null | undefined): string {
  return value === null || value === undefined ? '–' : `${indian.format(value)}%`;
}

/** The RAG chip's words (Admin → Texts). */
export function ragText(rag: MisRag | null | undefined): string {
  switch (rag) {
    case 'green': return t('staff.mis.rag.green', 'On track');
    case 'amber': return t('staff.mis.rag.amber', 'Watch');
    case 'red': return t('staff.mis.rag.red', 'Behind');
    default: return t('staff.mis.rag.none', 'No target');
  }
}

export function kindText(kind: string): string {
  return kind === 'System' ? t('staff.mis.kind.system', 'Counted by the portal') : t('staff.mis.kind.owner', 'Entered by the owner');
}

export function scopeText(scope: string): string {
  return scope === 'State' ? t('staff.mis.scope.state', 'Per state') : t('staff.mis.scope.national', 'National');
}

export function unitText(unit: string): string {
  return unit === 'INR' ? t('staff.mis.unit.inr', 'Rupees (₹)') : t('staff.mis.unit.count', 'Number');
}

/**
 * The small trend of a row: one bar per month of the period, scaled on its highest month (empty months and those not reached yet
 * have no bar).
 */
export function trendBars(trend: readonly MisTrendPoint[]): { month: string; label: string; height: number; empty: boolean; frozen: boolean }[] {
  const max = Math.max(0, ...trend.map((p) => p.achieved ?? 0));
  return trend.map((p) => ({
    month: p.month,
    label: `${monthLabel(p.month)}: ${p.achieved === null ? '–' : indian.format(p.achieved)}`,
    height: p.achieved === null || max <= 0 ? 0 : Math.max(6, (100 * p.achieved) / max),
    empty: p.achieved === null,
    frozen: p.frozen,
  }));
}

// ------------------------------------------------------------------ 2026-12-05 (migration 0141)

export const MIS_MEETINGS_API = `${MIS_DASHBOARD_API}/meetings`;
export const MIS_LINK_API = '/api/mis-link';

/** A card's indicator with its year-to-date figures (MisCardItem). */
export interface MisCardItem {
  indicatorId: number;
  code: string;
  name: string;
  kind: string;
  unit: string;
  ownerId: number | null;
  ownerName: string | null;
  ytdAchieved: number | null;
  ytdTarget: number | null;
  annualTarget: number | null;
  percent: number | null;
  rag: MisRag | null;
  unavailable: boolean;
}

/** A programme card (MisCardView); cardId null = an indicator on no card, shown on its own. */
export interface MisCardView { cardId: number | null; code: string; name: string; goalId: number; goalName: string; headlineIndicatorId: number; items: MisCardItem[] }

/** GET api/staff/mis-dashboard/cards (MisDashboardController.CardsResponse). */
export interface MisCardsResponse {
  fyStart: number;
  fyLabel: string;
  asOf: string | null;
  goals: MisOption[];
  cards: MisCardView[];
  unavailable: string[];
  fys: number[];
  currentFy: number;
  states: MisOption[];
  scopeStates: string[] | null;
}

/** A card's status chip (Admin → Texts): green On track, amber Behind, red At risk. */
export function cardStatusText(rag: MisRag | null | undefined): string {
  switch (rag) {
    case 'green': return t('staff.mis.cards.status.green', 'On track');
    case 'amber': return t('staff.mis.cards.status.amber', 'Behind');
    case 'red': return t('staff.mis.cards.status.red', 'At risk');
    default: return t('staff.mis.cards.status.none', 'No target');
  }
}

export type MisActionStatus = 'Open' | 'InProgress' | 'Closed';

export interface MisOwnerRef { ownerId: number; name: string }

export interface MisActionItem {
  actionId: number;
  meetingId: number;
  sortOrder: number;
  agenda: string;
  action: string;
  deadline: string | null;
  atr: string | null;
  status: MisActionStatus;
  overdue: boolean;
  closedOn: string | null;
  atrBy: string | null;
  atrByName: string | null;
  atrOn: string | null;
  owners: MisOwnerRef[];
}

export interface MisMeeting {
  meetingId: number;
  meetingDate: string;
  title: string;
  attendees: string | null;
  notes: string | null;
  updatedBy: string | null;
  updatedOn: string | null;
  actions: MisActionItem[];
}

/** GET api/staff/mis-dashboard/meetings. */
export interface MisMeetingsResponse {
  meetings: MisMeeting[];
  owners: { ownerId: number; name: string; designation: string | null; isActive: boolean }[];
  canEdit: boolean;
  today: string;
}

/** An owner's item with its meeting (My Targets and the e-mail link). */
export interface MisMyAction { item: MisActionItem; meetingDate: string; meetingTitle: string }

/** The status words (Admin → Texts). */
export function actionStatusText(status: string): string {
  switch (status) {
    case 'InProgress': return t('staff.mis.mom.status.inProgress', 'In progress');
    case 'Closed': return t('staff.mis.mom.status.closed', 'Closed');
    default: return t('staff.mis.mom.status.open', 'Open');
  }
}

/** A row of an upload's report (MasterSheet SheetRow). */
export interface MisUploadRow { row: number; values: string[]; result: 'new' | 'changed' | 'same' | 'skipped' | 'error'; changed: string[]; was: string[] | null; errors: string[]; notes: string[] }

/** POST …/upload/check. */
export interface MisUploadCheck { columns: string[]; matchRule: string; new: number; changed: number; unchanged: number; skipped: number; errors: number; rows: MisUploadRow[] }

/** POST …/upload/apply. */
export interface MisUploadApplied { saved: boolean; message: string; added: number; updated: number; check: MisUploadCheck }

/** "2026-12-05T00:00:00" → "05-12-2026". */
export function dayText(value: string | null | undefined): string {
  return value ? formatDate(value, 'dd-MM-yyyy', 'en-US') : '–';
}
