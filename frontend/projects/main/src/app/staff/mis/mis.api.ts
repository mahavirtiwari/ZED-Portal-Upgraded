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
/** 2026-12-09 (migration 0155): 'Higher' is better (most indicators) or 'Lower' is better (NCs, rejections, expenditure, days, pending). */
export type MisDirection = 'Higher' | 'Lower';
/** How an indicator's months add up: 'Sum', 'Ratio' (an average or a share) or 'Latest' (a level: its last month). */
export type MisAggregate = 'Sum' | 'Ratio' | 'Latest';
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
  /** 'Count', 'INR', 'Percent', 'Days' or 'Rating'. */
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
  /** 2026-12-09 (0155): sent by the server; 'Higher' when left out. */
  direction?: MisDirection;
  aggregate?: MisAggregate;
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
  /** 2026-12-25: a Master Admin's own part: achieved figures, no targets. */
  part?: boolean;
  unavailable: string[];
  frozenMonths: string[];
  canEdit: boolean;
  isAdmin: boolean;
  /** 2026-12-09: action items linked to a shown indicator and not closed yet. */
  openActions?: MisOpenAction[] | null;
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

/** A figure in its unit: "1,25,000", "₹ 1,25,000", "85.5%", "42 days", "4.2 / 5"; "–" when there is none. */
export function misAmount(value: number | null | undefined, unit: string): string {
  if (value === null || value === undefined) return '–';
  switch (unit) {
    case 'INR': return `₹ ${indian.format(value)}`;
    case 'Percent': return `${indian.format(value)}%`;
    case 'Days': return t('staff.mis.unit.daysValue', '{n} days', { n: indian.format(value) });
    case 'Rating': return t('staff.mis.unit.ratingValue', '{n} / 5', { n: indian.format(value) });
    default: return indian.format(value);
  }
}

export function misPercent(value: number | null | undefined): string {
  return value === null || value === undefined ? '–' : `${indian.format(value)}%`;
}

/** The RAG chip's words (Admin → Texts); with a target but no figure yet it says so rather than "No target". */
export function ragText(rag: MisRag | null | undefined, target?: number | null): string {
  if (!rag && target !== null && target !== undefined) return t('staff.mis.rag.noFigure', 'No figure yet');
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
  switch (unit) {
    case 'INR': return t('staff.mis.unit.inr', 'Rupees (₹)');
    case 'Percent': return t('staff.mis.unit.percent', 'Percent (%)');
    case 'Days': return t('staff.mis.unit.days', 'Days');
    case 'Rating': return t('staff.mis.unit.rating', 'Rating (out of 5)');
    default: return t('staff.mis.unit.count', 'Number');
  }
}

/** "Higher is better" / "Lower is better" (Admin → Texts). */
export function directionText(direction: string | null | undefined): string {
  return direction === 'Lower' ? t('staff.mis.direction.lower', 'Lower is better') : t('staff.mis.direction.higher', 'Higher is better');
}

/**
 * The RAG limits in words, by the direction: "Green from 100% · amber from 80%" (higher is better) or "Green up to 100% · amber up
 * to 120%" (lower is better: above amber is red).
 */
export function ragLimitsText(greenAt: number, amberAt: number, direction: string | null | undefined): string {
  return direction === 'Lower'
    ? t('staff.mis.limits.lower', 'Green up to {green}% · amber up to {amber}%', { green: indian.format(greenAt), amber: indian.format(amberAt) })
    : t('staff.mis.limits.higher', 'Green from {green}% · amber from {amber}%', { green: indian.format(greenAt), amber: indian.format(amberAt) });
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
  direction?: MisDirection;
  /** 2026-12-12: each month's figure, April to March (null after the current month). */
  months?: (number | null)[] | null;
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
  /** 2026-12-25: a Master Admin's own part: achieved figures, no targets. */
  part?: boolean;
}

/** A card's status chip (Admin → Texts): green On track, amber Behind, red At risk. */
export function cardStatusText(rag: MisRag | null | undefined, target?: number | null): string {
  if (!rag && target !== null && target !== undefined) return t('staff.mis.rag.noFigure', 'No figure yet');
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
  /** 2026-12-09: the indicator the item is about. */
  indicatorId?: number | null;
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
  /** 2026-12-09: the indicators an item can be linked to, and the latest figure of each linked one. */
  indicators?: { indicatorId: number; name: string; goalName: string; isActive: boolean }[] | null;
  figures?: MisIndicatorFigure[] | null;
}

/** 2026-12-09: a linked indicator's latest figure (the current financial year to date). */
export interface MisIndicatorFigure {
  indicatorId: number;
  name: string;
  unit: string;
  direction: MisDirection;
  period: string;
  target: number | null;
  achieved: number | null;
  percent: number | null;
  rag: MisRag | null;
  unavailable: boolean;
}

/** 2026-12-09: an item linked to an indicator that is not closed yet (the scorecard's "open actions"). */
export interface MisOpenAction { item: MisActionItem; meetingDate: string; meetingTitle: string }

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

// ------------------------------------------------------------------ 2026-12-09 (migration 0155): Targets grid and targets upload

/** A row of the Targets grid (MisTargetsController.GridRow). */
export interface MisGridRow {
  indicatorId: number;
  code: string;
  name: string;
  goalId: number;
  goalName: string;
  unit: string;
  targetScope: string;
  direction: MisDirection;
  aggregate: MisAggregate;
  /** Set for the state picked: a national indicator with no state, a state-wise one with a state. */
  editable: boolean;
  split: MisPeriodType | null;
  values: number[] | null;
  year: number | null;
}

/** GET api/staff/mis-targets/grid?fy=&state=. */
export interface MisGridResponse { fyStart: number; stateCode: string; rows: MisGridRow[] }

/** Of a financial year, the active indicators with a target and all of them (the setup checklist). */
export interface MisTargetsSet { fyStart: number; withTarget: number; indicators: number }

/** The year of a split's values: added up (a count), averaged (a share or an average) or the last (a level). */
export function misYearOf(aggregate: string, values: readonly number[]): number {
  if (values.length === 0) return 0;
  if (aggregate === 'Latest') return values[values.length - 1];
  const sum = values.reduce((a, b) => a + b, 0);
  return aggregate === 'Ratio' ? Math.round((100 * sum) / values.length) / 100 : Math.round(100 * sum) / 100;
}
