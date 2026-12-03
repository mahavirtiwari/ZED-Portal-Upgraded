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

export interface TatStatusBar { module: string; status: string; name: string; cases: number; delayed: number; averageDays: number; tatDays: number | null }
export interface TatOwnerBar { type: string; cases: number; delayed: number; averageLateDays: number | null }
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
  };
  /** The state names the user's dashboard covers; null = all India. */
  scopeStates: string[] | null;
  hideNames: boolean;
  unavailable: string[];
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
