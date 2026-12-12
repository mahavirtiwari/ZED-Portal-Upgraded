import { t } from '../../content/page-text';

/** GET api/staff/financial-dashboard (Zed.Portal FinancialDashboardController). */
export const FIN_DASHBOARD_API = '/api/staff/financial-dashboard';
export const FIN_DASHBOARD_ROUTE = '/staff/financial-dashboard';
export const FIN_SETTINGS_ROUTE = '/staff/settings/financial-dashboard';

/** subsidy / reimbursement / incentive / payout. */
export type FinKind = 'subsidy' | 'reimbursement' | 'incentive' | 'payout';
export const FIN_KINDS: FinKind[] = ['subsidy', 'reimbursement', 'incentive', 'payout'];
export type FinMeasure = 'paid' | 'sanctioned' | 'pending';

/**
 * 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules"): the module tabs (FinancialDashboardTabs).
 * The API sends only the tabs the login may see; 'all' is the combined view of a login with two or more.
 */
export type FinTab = 'all' | 'certification' | 'handholding' | 'surveillance' | 'incentives';

/** A tab's name (Admin → Texts). */
export function finTabName(tab: string): string {
  switch (tab) {
    case 'all': return t('staff.finDashboard.tab.all', 'All modules');
    case 'certification': return t('staff.finDashboard.tab.certification', 'Certification fees and subsidy');
    case 'handholding': return t('staff.finDashboard.tab.handholding', 'Handholding fees and subsidy');
    case 'surveillance': return t('staff.finDashboard.tab.surveillance', 'Surveillance');
    case 'incentives': return t('staff.finDashboard.tab.incentives', 'Incentives and schemes');
    default: return tab;
  }
}

export interface FinModuleBar { key: string; label: string; kind: FinKind; amount: number; cases: number; pending: number }
export interface FinCards { total: number; subsidies: number; reimbursements: number; incentives: number; payouts: number; pending: number; pendingCases: number }
export interface FinColumn { key: string; subsidy: number; reimbursement: number; incentive: number; payout: number }
export interface FinStateRow { code: string; name: string; subsidy: number; reimbursement: number; incentive: number; payout: number; total: number; cases: number }
export interface FinAgeBar { band: string; amount: number; cases: number }
export interface FinOption { code: string; name: string }

export interface FinDashboardResponse {
  generatedAt: string;
  /** "2026-27" or "all". */
  fy: string;
  period: string | null;
  measure: FinMeasure;
  /** lakh / crore / rupees: the Admin's unit (the amounts are in rupees). */
  unit: string;
  panels: string[];
  kinds: FinKind[];
  summary: { cards: FinCards; modules: FinModuleBar[]; columns: FinColumn[]; states: FinStateRow[]; ageing: FinAgeBar[] };
  options: {
    years: FinOption[];
    modules: { key: string; label: string; kind: FinKind }[];
    states: FinOption[];
    districts: string[];
    levels: string[];
    sizes: string[];
    genders: string[];
    categories: string[];
    schemes: FinOption[];
  };
  scopeStates: string[] | null;
  unavailable: string[];
  hideNames: boolean;
  /** 2026-12-11: the login's module tabs, in order. */
  tabs: string[];
  /** The tab shown: one of tabs, or 'all'. */
  tab: string;
}

export interface FinCaseRow {
  zedId: string; unit: string | null; module: string; kind: FinKind; level: string | null; scheme: string | null; state: string; district: string | null;
  date: string | null; amount: number; sanctioned: number; paid: number; status: string; party: string | null; milestone: number | null;
}
export interface FinCasesResponse { rows: FinCaseRow[]; total: number; shown: number; sum: number; hideNames: boolean }

/** The page's filters (FinancialDashboardController.Get); '' = not set (fy '' = the Admin's default period). */
export interface FinFilter {
  fy: string; period: string; measure: FinMeasure; module: string; state: string; district: string; level: string; size: string; gender: string; category: string; scheme: string;
}
export const NO_FIN_FILTER: FinFilter = { fy: '', period: '', measure: 'paid', module: '', state: '', district: '', level: '', size: '', gender: '', category: '', scheme: '' };

/** A figure clicked (FinancialDashboardController.Cases). */
export interface FinPick { pickModule?: string; kind?: FinKind | 'total' | 'pending'; month?: string; pickState?: string; age?: string }

/**
 * 2026-12-12 (the user: "Only the respective fields should be visible from the above one"): the server lists each drop-down's choices
 * for the filters above it; a chosen value no longer listed (its parent changed) is cleared. Null when every value fits.
 */
export function finFitted(f: FinFilter, o: FinDashboardResponse['options']): FinFilter | null {
  const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();
  const lists: [keyof FinFilter, string[]][] = [
    ['module', o.modules.map((m) => m.key)], ['state', o.states.map((s) => s.code)], ['district', o.districts], ['level', o.levels],
    ['size', o.sizes], ['gender', o.genders], ['category', o.categories], ['scheme', o.schemes.map((s) => s.code)],
  ];
  let next: FinFilter | null = null;
  for (const [key, list] of lists) {
    const value = f[key] as string;
    if (value && !list.some((x) => same(x, value))) next = { ...(next ?? f), [key]: '' } as FinFilter;
  }
  return next;
}

export function finQuery(f: FinFilter, pick: FinPick = {}): Record<string, string> {
  const q: Record<string, string> = {};
  for (const [k, v] of Object.entries(f)) if (v && !(k === 'measure' && v === 'paid')) q[k] = v;
  for (const [k, v] of Object.entries(pick)) if (v) q[k] = v;
  return q;
}

/** The words of a kind (Admin → Texts). */
export function finKindName(kind: string): string {
  switch (kind) {
    case 'subsidy': return t('staff.finDashboard.kind.subsidy', 'Fee subsidies');
    case 'reimbursement': return t('staff.finDashboard.kind.reimbursement', 'Reimbursements');
    case 'incentive': return t('staff.finDashboard.kind.incentive', 'Incentives');
    case 'payout': return t('staff.finDashboard.kind.payout', 'Agency and consultant payouts');
    default: return kind;
  }
}

export function finUnitName(unit: string): string {
  switch (unit) {
    case 'crore': return t('staff.finDashboard.unit.crore', 'Rs. crore');
    case 'rupees': return t('staff.finDashboard.unit.rupees', 'Rs.');
    default: return t('staff.finDashboard.unit.lakh', 'Rs. lakh');
  }
}

/** An amount in the Admin's unit: 1,05,000 → "1.05" (lakh), "0.01" (crore), "1,05,000" (rupees). */
export function finAmount(rupees: number, unit: string): string {
  if (unit === 'rupees') return Math.round(rupees).toLocaleString('en-IN');
  const v = rupees / (unit === 'crore' ? 1e7 : 1e5);
  return v.toLocaleString('en-IN', { minimumFractionDigits: v === 0 ? 0 : 2, maximumFractionDigits: 2 });
}

/** An amount with its unit, for tooltips and the cases panel: "Rs. 1.05 lakh". */
export function finAmountText(rupees: number, unit: string): string {
  if (unit === 'rupees') return t('staff.finDashboard.amount.rupees', 'Rs. {amount}', { amount: finAmount(rupees, unit) });
  return unit === 'crore'
    ? t('staff.finDashboard.amount.crore', 'Rs. {amount} crore', { amount: finAmount(rupees, unit) })
    : t('staff.finDashboard.amount.lakh', 'Rs. {amount} lakh', { amount: finAmount(rupees, unit) });
}
