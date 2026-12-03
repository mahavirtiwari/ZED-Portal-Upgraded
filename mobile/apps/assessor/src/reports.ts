/**
 * 2026-12-03 (an assessor may have 100+ submitted assessments): the Reports tab in pages. SA/Reports is asked one page at a
 * time with the search, level and period (docs/MOBILE-API.md); the server answers the counts per level and per month too.
 * This file holds the request, the month grouping and the local filter used offline and with an older server that answers
 * the whole list. The state lives in SaApp (reportsView), the screen is screens/ReportsScreen.tsx.
 */
import { BUILT_IN_LEVEL_FILTERS, keyOf, parseDate, type ReportSummary } from './portfolio';

export const REPORTS_PAGE_SIZE = 20;

/** The period filter (server codes). */
export type ReportsPeriod = 'thisMonth' | 'last3Months' | 'last12Months' | 'all';
export const REPORT_PERIODS: ReportsPeriod[] = ['thisMonth', 'last3Months', 'last12Months', 'all'];

export type ReportsQuery = { search: string; level: string; period: ReportsPeriod };

/** The list as it opens (and the one kept for offline use): every level, every date, newest first. */
export const DEFAULT_REPORTS_QUERY: ReportsQuery = { search: '', level: 'All', period: 'all' };

export const isDefaultQuery = (q: ReportsQuery) => !q.search.trim() && q.level === 'All' && q.period === 'all';

export type LevelCount = { code: string; name?: string | null; count: number };
export type MonthCount = { month?: string | null; count: number };

/** What the Reports tab shows. */
export type ReportsView = {
  query: ReportsQuery;
  items: ReportSummary[];
  /** The assessments matching the query (all pages). */
  total: number;
  /** Every assessment the assessor submitted. */
  allTotal: number;
  levelCounts: LevelCount[];
  monthCounts: MonthCount[];
  /** Pages loaded. */
  page: number;
  pageSize: number;
  loading: boolean;
  /** No network at the last attempt: the list is the one kept on the phone. */
  offline: boolean;
  /** The last attempt failed with the network up. */
  failed: boolean;
};

export const emptyReportsView = (query: ReportsQuery = DEFAULT_REPORTS_QUERY): ReportsView => ({
  query,
  items: [],
  total: 0,
  allTotal: 0,
  levelCounts: [],
  monthCounts: [],
  page: 0,
  pageSize: REPORTS_PAGE_SIZE,
  loading: false,
  offline: false,
  failed: false,
});

/** More pages on the server. */
export const hasMoreReports = (v: ReportsView) => v.items.length < v.total;

/** The fields SA/Reports takes for one page (an empty search and "All" are left out). */
export function reportsRequest(saId: string, query: ReportsQuery, page: number, pageSize = REPORTS_PAGE_SIZE) {
  const search = query.search.trim();
  return {
    saId,
    page,
    pageSize,
    ...(search ? { search } : {}),
    ...(query.level !== 'All' ? { level: query.level } : {}),
    ...(query.period !== 'all' ? { period: query.period } : {}),
  };
}

/** The date a report is filed under (the server's order): the assessment date, else the status date. */
export const reportDate = (r: ReportSummary) => r.assessmentDate || r.statusDate || null;

const two = (n: number) => String(n).padStart(2, '0');

/** "2026-12" of a report; '' without a date. */
export function monthKeyOf(r: ReportSummary): string {
  const d = parseDate(reportDate(r));
  return d ? `${d.getFullYear()}-${two(d.getMonth() + 1)}` : '';
}

const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

/** "04 Dec" (the row's date; the month heading gives the year). */
export function dayMonth(text: string | null | undefined): string {
  const d = parseDate(text);
  return d ? `${two(d.getDate())} ${MONTH_NAMES[d.getMonth()]!.slice(0, 3)}` : '';
}

/** "December 2026" of "2026-12"; null for '' or anything else. */
export function monthTitle(key: string): string | null {
  const m = /^(\d{4})-(\d{2})$/.exec(key);
  if (!m) return null;
  const month = Number(m[2]);
  return month >= 1 && month <= 12 ? `${MONTH_NAMES[month - 1]} ${m[1]}` : null;
}

export type ReportSection = { key: string; count: number; data: ReportSummary[] };

/**
 * The loaded reports by month, in the order they came (newest first). The count of a month is the server's for the whole
 * filter (more may be on later pages), else the loaded ones.
 */
export function groupByMonth(items: ReportSummary[], monthCounts: MonthCount[] = []): ReportSection[] {
  const counts = new Map(monthCounts.map(m => [m.month ?? '', m.count]));
  const sections: ReportSection[] = [];
  const byKey = new Map<string, ReportSection>();
  for (const r of items) {
    const key = monthKeyOf(r);
    let s = byKey.get(key);
    if (!s) {
      s = { key, count: 0, data: [] };
      byKey.set(key, s);
      sections.push(s);
    }
    s.data.push(r);
  }
  for (const s of sections) s.count = Math.max(counts.get(s.key) ?? 0, s.data.length);
  return sections;
}

/** The next page added to the loaded ones (a row already there is not repeated). */
export function mergeReports(loaded: ReportSummary[], next: ReportSummary[]): ReportSummary[] {
  const seen = new Set(loaded.map(keyOf));
  return [...loaded, ...next.filter(r => !seen.has(keyOf(r)))];
}

/** The first date of a period, as the server reckons it. */
export function periodStart(period: ReportsPeriod, today: Date = new Date()): Date | null {
  const d = new Date(today.getFullYear(), today.getMonth(), today.getDate());
  if (period === 'thisMonth') return new Date(today.getFullYear(), today.getMonth(), 1);
  if (period === 'last3Months') return new Date(d.getFullYear(), d.getMonth() - 3, d.getDate());
  if (period === 'last12Months') return new Date(d.getFullYear(), d.getMonth() - 12, d.getDate());
  return null;
}

const sameText = (a: string | null | undefined, b: string) => (a ?? '').trim().toLowerCase() === b.trim().toLowerCase();

function matchesQuery(r: ReportSummary, q: ReportsQuery, from: Date | null, level = true): boolean {
  if (level && q.level !== 'All' && !sameText(r.certificationType, q.level)) return false;
  if (from) {
    const d = parseDate(reportDate(r));
    if (!d || d < from) return false;
  }
  const s = q.search.trim().toLowerCase();
  return !s || [r.enterpriseName, r.zedId, r.baseZedId].some(v => (v ?? '').toLowerCase().includes(s));
}

/**
 * The view of a list held whole on the phone (offline: the kept first page; an older server: every report), filtered and
 * counted here as the server would.
 */
export function localView(all: ReportSummary[], query: ReportsQuery, today: Date = new Date()): Pick<ReportsView, 'items' | 'total' | 'allTotal' | 'levelCounts' | 'monthCounts'> {
  const from = periodStart(query.period, today);
  const items = all.filter(r => matchesQuery(r, query, from));
  const levelCounts: LevelCount[] = [];
  for (const r of all) {
    const code = r.certificationType?.trim();
    if (!code) continue;
    let c = levelCounts.find(l => sameText(l.code, code));
    if (!c) levelCounts.push((c = { code, name: r.levelName, count: 0 }));
    if (matchesQuery(r, query, from, false)) c.count++;
  }
  const rank = (code: string) => {
    const i = BUILT_IN_LEVEL_FILTERS.findIndex(l => sameText(l, code));
    return i < 0 ? BUILT_IN_LEVEL_FILTERS.length : i;
  };
  levelCounts.sort((a, b) => rank(a.code) - rank(b.code));
  const monthCounts: MonthCount[] = groupByMonth(items).map(s => ({ month: s.key, count: s.data.length }));
  return { items, total: items.length, allTotal: all.length, levelCounts, monthCounts };
}
