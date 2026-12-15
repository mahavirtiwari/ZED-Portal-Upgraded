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

/** 2026-12-15 (approved TAT dashboard v3): the open cases at a stage for one milestone (0 = every milestone). */
export interface TatStageCount { milestone: number; cases: number; within: number; delayed: number; averageDays: number | null; averageLateDays: number | null; tatDays: number | null; withUnit?: number }
/** A timed status of a module in journey order, with who holds it. */
export interface TatJourneyStage {
  module: string; status: string; name: string; order: number; owner: string; unitHeld: boolean; counts: TatStageCount[];
  /** Assessment and Surveillance: 'allotment', 'desktop' or 'site'. A status split by owner (main's status 1). A non-conformance: the unit, then the review. */
  phase?: string | null; part?: string | null; shared?: boolean;
}
export interface TatStageDays { status: string; name: string; order: number; unitHeld: boolean; days: number; tatDays: number | null }
export interface TatMilestoneRow {
  milestone: number; open: number; late: number; within: number; onTimePercent: number | null; completed: number; completedWithin: number;
  openDays: number | null; completedDays: number | null; endTatDays: number | null; openStages: TatStageDays[]; completedStages: TatStageDays[];
}
/** 2026-12-15 (approved Assessment mock-up): one certification level, open now and certified in the 13 months read. */
export interface TatLevelRow {
  level: string; name: string; desktopOnly: boolean; open: number; late: number; within: number; onTimePercent: number | null; certified: number;
  certifiedWithin: number; openDays: number | null; certifiedDays: number | null; endTatDays: number | null; openStages: TatStageDays[]; certifiedStages: TatStageDays[];
}
export interface TatLateCase {
  zedId: string; unit: string | null; module: string; levelName: string; status: string; statusName: string; ownerType: string;
  ownerName: string | null; agencyName: string | null; lateDays: number; milestone: number | null;
}
export interface TatOrgStage { key: string; name: string; order: number; owner: string; steps: number; late: number; averageDays: number; tatDays: number | null }
export interface TatOrgCard {
  module: string; id: string | null; name: string | null; open: number; lateNow: number; checks: number; within: number; breaching: number;
  onTimePercent: number | null; averageDays: number | null; band: TatBand; stages: TatOrgStage[]; people: string[]; peopleCount: number;
}
export interface TatPersonRow {
  module: string; type: string; id: string; name: string | null; agencyId: string | null; agencyName: string | null; open: number; lateNow: number;
  finished: number; checks: number; within: number; onTimePercent: number | null; milestones: number[]; averageLateDays: number | null; band: TatBand;
  /** Assessment and Surveillance: the stages the person is judged on. */
  role?: 'desktop' | 'site' | 'both' | null;
}

export interface TatDashboardResponse {
  generatedAt: string;
  summary: {
    modules: TatModuleTile[];
    statuses: TatStatusBar[];
    owners: TatOwnerBar[];
    namedOwners: TatNamedOwner[];
    ageing: TatAgeBar[];
    trend: TatTrendPoint[];
    /** 2026-12-15 (approved TAT dashboard v3). */
    journey?: TatJourneyStage[];
    milestones?: TatMilestoneRow[];
    levels?: TatLevelRow[];
    lateCases?: TatLateCase[];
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
  /** 2026-12-15 (approved TAT dashboard v3): organisation scorecards and the people on the cases (none when names are hidden). */
  organisations?: TatOrgCard[];
  people?: TatPersonRow[];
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
  /** 2026-12-15: a handholding milestone ('1'-'3'), over the page's own; an agency's cases; the cases naming a person. */
  milestone?: string;
  agency?: string;
  person?: string;
  /** 2026-12-15: a certification level's cases. */
  pickLevel?: string;
}

/** The page's filters ('' = all); milestone: 2026-12-15, a handholding milestone '1'-'3'. */
export interface TatFilter { module: string; level: string; state: string; owner: string; from: string; to: string; milestone: string }

export const NO_TAT_FILTER: TatFilter = { module: '', level: '', state: '', owner: '', from: '', to: '', milestone: '' };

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

/** 2026-12-15: a band's chip tone. */
export function tatBandTone(b: TatBand): 'good' | 'warn' | 'bad' | 'grey' {
  return b === 'within' ? 'good' : b === 'average' ? 'warn' : b === 'breaching' ? 'bad' : 'grey';
}

/** 2026-12-15: an average against its TAT as a bar: the fill (% of the scale) and the TAT mark (% of the scale), never past the bar. */
export function tatMeter(days: number | null, tat: number | null): { fill: number; mark: number | null; over: boolean } {
  const d = days ?? 0;
  if (tat === null || tat <= 0) return { fill: d > 0 ? 100 : 0, mark: null, over: false };
  const scale = Math.max(d, tat);
  // The TAT mark stays inside its bar (1-99%): never a line sticking out at either end.
  return { fill: (100 * d) / scale, mark: Math.min(99, Math.max(1, (100 * tat) / scale)), over: d > tat };
}

/** "8.5" (one decimal at most; whole numbers without). */
export function tatDays(n: number | null | undefined): string {
  if (n === null || n === undefined || !Number.isFinite(n)) return '–';
  return (Math.round(n * 10) / 10).toLocaleString('en-IN');
}
