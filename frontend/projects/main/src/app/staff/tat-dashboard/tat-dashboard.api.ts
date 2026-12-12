import { t } from '../../content/page-text';

/** GET api/staff/tat-dashboard (Zed.Portal TatDashboardController). */
export const TAT_DASHBOARD_API = '/api/staff/tat-dashboard';
export const TAT_DASHBOARD_ROUTE = '/staff/tat-dashboard';

export interface TatModuleTile {
  module: string;
  open: number;
  within: number;
  delayed: number;
  noTat: number;
  waitingOnMsme: number;
  onTimePercent: number | null;
  averageDays: number | null;
  /** False when the module's cases could not be read now. */
  available: boolean;
}

/** within: 2026-12-09 (the rest are delayed or have no TAT). */
export interface TatStatusBar { module: string; status: string; name: string; cases: number; delayed: number; averageDays: number; tatDays: number | null; within: number }
export interface TatOwnerBar { type: string; cases: number; delayed: number; averageLateDays: number | null; within: number }
export interface TatNamedOwner { type: string; id: string; name: string | null; cases: number; delayed: number; averageLateDays: number | null }
export interface TatAgeBar { bucket: string; cases: number }
export interface TatTrendPoint { month: string; closed: number; within: number; percent: number | null }

export interface TatDashboardResponse {
  generatedAt: string;
  summary: {
    modules: TatModuleTile[];
    statuses: TatStatusBar[];
    owners: TatOwnerBar[];
    namedOwners: TatNamedOwner[];
    ageing: TatAgeBar[];
    trend: TatTrendPoint[];
  };
  options: {
    modules: string[];
    levels: { code: string; name: string; module: string | null }[];
    states: { code: string; name: string }[];
    owners: string[];
    ageBuckets: string[];
    /** 2026-12-12: the owner types of each module, and the module / level / state combinations with cases (filters follow their parent). */
    ownersByModule?: Record<string, string[]>;
    combos?: { module: string; level: string; state: string }[];
  };
  /** The state names the user's dashboard covers; null = all India. */
  scopeStates: string[] | null;
  hideNames: boolean;
  unavailable: string[];
  /** 2026-12-05: areas of concern, completed-step performance, the stages to review and the agency ranking. */
  insights?: TatInsights;
}

/** One flagged area (TatDashboardInsights.Concern); what the numbers mean depends on its kind. */
export interface TatConcern {
  kind: 'late-stage' | 'agency-breach' | 'agencies-breach' | 'no-site' | 'no-site-all' | 'slow-state' | 'pending-state' | 'trend' | 'clear';
  tone: 'red' | 'amber' | 'green';
  module: string | null;
  subject: string | null;
  subjectId: string | null;
  count: number;
  total: number;
  percent: number | null;
  days: number | null;
  compare: number | null;
  stageKind: string | null;
}

export type TatVerdict = 'on-time' | 'some-delays' | 'mostly-late' | 'no-tat';

export interface TatStepRow {
  module: string;
  kind: 'status' | 'relation';
  key: string;
  name: string;
  steps: number;
  within: number;
  late: number;
  averageDays: number;
  tatDays: number | null;
  latePercent: number | null;
  verdict: TatVerdict;
}

export interface TatStageOption { module: string; kind: 'status' | 'relation'; key: string; name: string }

export type TatBand = 'within' | 'average' | 'breaching' | 'low-volume';

/** An agency's stage checks (id and name null when names are hidden). */
export interface TatAgencyRow {
  module: string;
  id: string | null;
  name: string | null;
  checks: number;
  within: number;
  breaching: number;
  breachPercent: number | null;
  band: TatBand;
  averageDays: number | null;
}

export interface TatBands { minChecks: number; withinBelow: number; breachingFrom: number }

export interface TatInsights {
  concerns: TatConcern[];
  steps: TatStepRow[];
  stages: TatStageOption[];
  agencies: TatAgencyRow[];
  bands: TatBands;
  limits: { lateShare: number; minSteps: number; noSiteDays: number; minCertified: number };
}

/** GET api/staff/tat-dashboard/stage. */
export interface TatStageDetail {
  module: string;
  kind: 'status' | 'relation';
  key: string;
  name: string;
  tatDays: number | null;
  tatMin: number | null;
  tatMax: number | null;
  completed: number;
  averageDays: number | null;
  longestDays: number | null;
  within: number;
  breaching: number;
  running: number;
  binWidth: number;
  histogram: { from: number; to: number | null; count: number; over: boolean }[];
  agencies: TatAgencyRow[];
}

export interface TatStageResponse { stage: TatStageDetail | null; hideNames: boolean }

/** The stage picked for review ("module|kind|key"). */
export function tatStageId(s: { module: string; kind: string; key: string }): string {
  return `${s.module}|${s.kind}|${s.key}`;
}

/** A verdict chip's words (Admin → Texts). */
export function tatVerdictName(v: TatVerdict): string {
  switch (v) {
    case 'on-time': return t('staff.tatDashboard.verdict.onTime', 'Mostly on time');
    case 'some-delays': return t('staff.tatDashboard.verdict.someDelays', 'Some delays');
    case 'mostly-late': return t('staff.tatDashboard.verdict.mostlyLate', 'Mostly late');
    default: return t('staff.tatDashboard.verdict.noTat', 'No TAT set');
  }
}

/** An agency band's words (Admin → Texts). */
export function tatBandName(b: TatBand): string {
  switch (b) {
    case 'within': return t('staff.tatDashboard.band.within', 'Within');
    case 'average': return t('staff.tatDashboard.band.average', 'Average');
    case 'breaching': return t('staff.tatDashboard.band.breaching', 'Breaching');
    default: return t('staff.tatDashboard.band.lowVolume', 'Low volume');
  }
}

/** "Status" or "Relation" (Admin → Texts). */
export function tatStageKindName(kind: string): string {
  return kind === 'relation' ? t('staff.tatDashboard.stageKind.relation', 'Relation') : t('staff.tatDashboard.stageKind.status', 'Status');
}

/** An agency's name, or "Agency {n}" when names are hidden. */
export function tatAgencyLabel(a: TatAgencyRow, index: number): string {
  return a.name ?? a.id ?? t('staff.tatDashboard.agencies.hiddenName', 'Agency {n}', { n: index + 1 });
}

/** GET api/staff/tat-dashboard/cases: the cases behind one number. */
export interface TatCaseRow {
  zedId: string;
  unit: string | null;
  module: string;
  level: string;
  levelName: string;
  status: string;
  statusName: string;
  ownerType: string;
  ownerName: string | null;
  days: number;
  tatDays: number | null;
  lateDays: number | null;
  closedOn: string | null;
  closedWithin: boolean | null;
}

export interface TatCasesResponse { rows: TatCaseRow[]; total: number; shown: number; hideNames: boolean }

/** What a number of the page stands for (the drill-down's query, besides the page's filters). */
export interface TatPick {
  kind?: 'open' | 'within' | 'delayed' | 'no-tat' | 'msme' | 'closed';
  pickModule?: string;
  status?: string;
  ownerType?: string;
  ownerId?: string;
  age?: string;
  month?: string;
}

/** The page's filters ('' = all). */
export interface TatFilter { module: string; level: string; state: string; owner: string; from: string; to: string }

export const NO_TAT_FILTER: TatFilter = { module: '', level: '', state: '', owner: '', from: '', to: '' };

/** The query of the page's filters and a pick (blank values left out). */
export function tatQuery(filter: TatFilter, pick: TatPick = {}): Record<string, string> {
  const all: Record<string, string | undefined> = { ...filter, ...pick };
  return Object.fromEntries(Object.entries(all).filter((e): e is [string, string] => !!e[1]));
}

/** A module's name as the page shows it (Admin → Texts). */
export function tatModuleName(module: string): string {
  switch (module) {
    case 'Assessment': return t('staff.tatDashboard.module.assessment', 'Assessment');
    case 'Handholding': return t('staff.tatDashboard.module.handholding', 'Handholding');
    case 'Surveillance': return t('staff.tatDashboard.module.surveillance', 'Surveillance');
    case 'Incentives': return t('staff.tatDashboard.module.incentives', 'Incentives');
    default: return module;
  }
}

/** Who holds a case, by type (TatDashboardOwners.Types). */
export function tatOwnerName(type: string): string {
  switch (type) {
    case 'agency': return t('staff.tatDashboard.owner.agency', 'Agency');
    case 'assessor': return t('staff.tatDashboard.owner.assessor', 'Assessor');
    case 'co': return t('staff.tatDashboard.owner.co', 'Consultant organisation');
    case 'consultant': return t('staff.tatDashboard.owner.consultant', 'Consultant');
    case 'incentive-agency': return t('staff.tatDashboard.owner.incentiveAgency', 'Incentive agency');
    case 'verification-officer': return t('staff.tatDashboard.owner.officer', 'Verification officer');
    case 'operation-admin': return t('staff.tatDashboard.owner.operationAdmin', 'Operation admin');
    case 'dfo': return t('staff.tatDashboard.owner.dfo', 'MSME DFO');
    case 'msme': return t('staff.tatDashboard.owner.msme', 'MSME');
    default: return type;
  }
}

/** "8.5" (one decimal at most; whole numbers without). */
export function tatDays(n: number | null | undefined): string {
  if (n === null || n === undefined || !Number.isFinite(n)) return '–';
  return (Math.round(n * 10) / 10).toLocaleString('en-IN');
}
