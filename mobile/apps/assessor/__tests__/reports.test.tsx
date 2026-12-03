import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import { SectionList } from 'react-native';
import NetInfo from '@react-native-community/netinfo';
import { StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { signIn } from '../src/flows/login';
import type { ReportSummary } from '../src/portfolio';
import {
  dayMonth,
  DEFAULT_REPORTS_QUERY,
  groupByMonth,
  localView,
  mergeReports,
  monthKeyOf,
  monthTitle,
  periodStart,
  reportsRequest,
} from '../src/reports';
import { SEARCH_DEBOUNCE_MS } from '../src/screens/ReportsScreen';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { loginAnswer, SA_ID } from './helpers/fixtures';

jest.setTimeout(60000);

/** 2026-12-03: the Reports tab in pages (SA/Reports with page, search, level, period; docs/MOBILE-API.md). */

const two = (n: number) => String(n).padStart(2, '0');

/** Report i: newest first, three a month from December 2026 back; Gold, Silver and ZEDX in turn. */
function report(i: number, over: Partial<ReportSummary> = {}): ReportSummary {
  const month = 12 - Math.floor(i / 3);
  const year = month > 0 ? 2026 : 2025;
  const m = month > 0 ? month : month + 12;
  const level = ['Gold', 'Silver', 'ZEDX'][i % 3]!;
  return {
    zedId: `ZEDMSME${String(1000 + i)}`,
    baseZedId: `ZEDMSME${String(1000 + i)}`,
    certificationType: level,
    levelName: level === 'ZEDX' ? 'ZED-X' : level,
    enterpriseName: `Unit ${i}`,
    district: 'Pune',
    state: 'Maharashtra',
    assessmentDate: `${year}-${two(m)}-${two(20 - (i % 3))}T10:00:00`,
    statusDate: `${year}-${two(m)}-25T10:00:00`,
    stage: 'certified',
    statusLabel: 'Certified',
    role: i % 2 === 0 ? 'Lead' : 'Co',
    team: [
      { assessorId: SA_ID, name: 'RN Lead Assessor', role: 'Lead', userType: 1, email: 'lead@zed.test' },
      { assessorId: 'ZEDRNCA01', name: `Co Person ${i}`, role: 'Co', userType: 2 },
    ],
    ...over,
  };
}

const ALL = Array.from({ length: 45 }, (_, i) => report(i));

/** The server's paging: filters, counts per level (no level filter) and per month, one page. */
function pagedAnswer(req: SentRequest, all: ReportSummary[] = ALL) {
  const b = (req.json ?? {}) as { page?: number; pageSize?: number; search?: string; level?: string };
  if (b.page == null) return { status: '1', reports: all.slice(0, 200) };
  const s = (b.search ?? '').toLowerCase();
  const searched = all.filter(r => !s || [r.enterpriseName, r.zedId].some(v => (v ?? '').toLowerCase().includes(s)));
  const matching = searched.filter(r => !b.level || r.certificationType === b.level);
  const size = b.pageSize ?? 20;
  const levels = ['Silver', 'Gold', 'ZEDX'].map(code => ({ code, name: code === 'ZEDX' ? 'ZED-X' : code, count: searched.filter(r => r.certificationType === code).length }));
  const months = new Map<string, number>();
  for (const r of matching) months.set(monthKeyOf(r), (months.get(monthKeyOf(r)) ?? 0) + 1);
  return {
    status: '1',
    reports: matching.slice((b.page - 1) * size, b.page * size),
    total: matching.length,
    allTotal: all.length,
    page: b.page,
    pageSize: size,
    levelCounts: levels,
    monthCounts: [...months].map(([month, count]) => ({ month, count })),
  };
}

function server(all: ReportSummary[] = ALL) {
  return new FakeServer(r => {
    const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
    if (name === 'Reports') return pagedAnswer(r, all);
    if (name === 'SignIn')
      return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID, name: 'RN Lead Assessor', levels: [] }, assessments: [] };
    if (name === 'Assessment') return { ...loginAnswer(), appToken: 'tok-u' };
    return { status: '1' };
  });
}

const reportCalls = (s: FakeServer) => s.requests.filter(r => r.url.endsWith('/SA/Reports')).map(r => r.json as Record<string, unknown>);
const lastCall = (s: FakeServer) => reportCalls(s).at(-1);

async function signedIn(s: FakeServer) {
  const { app, db, mediaDb } = await makeApp(s);
  await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
  return { app, db, mediaDb };
}

function render(app: SaApp) {
  let r!: ReactTestRenderer.ReactTestRenderer;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name: 'Home', params: { tab: 'reports' } }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  return r;
}

const byTestId = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const pressable = (r: ReactTestRenderer.ReactTestRenderer, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0]!;
const texts = (r: ReactTestRenderer.ReactTestRenderer) =>
  r.root.findAll(n => (n.type as unknown) === 'Text').map(n => (Array.isArray(n.props.children) ? n.props.children.join('') : String(n.props.children ?? '')));
const settle = () => act(async () => new Promise<void>(res => setTimeout(res, 0)));

describe('reports.ts', () => {
  it('groups the loaded reports by month with the server count of each month', () => {
    const items = ALL.slice(0, 7);
    const sections = groupByMonth(items, [{ month: '2026-12', count: 3 }, { month: '2026-11', count: 3 }, { month: '2026-10', count: 3 }]);
    expect(sections.map(s => [s.key, s.count, s.data.length])).toEqual([
      ['2026-12', 3, 3],
      ['2026-11', 3, 3],
      // Only one of October's three is loaded yet: the heading still says 3.
      ['2026-10', 3, 1],
    ]);
    expect(monthTitle('2026-12')).toBe('December 2026');
    expect(monthTitle('')).toBeNull();
    // Without a date: one section of its own, its count the loaded rows.
    expect(groupByMonth([report(0, { assessmentDate: null, statusDate: null })]).map(s => [s.key, s.count])).toEqual([['', 1]]);
    expect(dayMonth('2026-12-04T10:00:00')).toBe('04 Dec');
  });

  it('asks a page with only the filters that are set, and adds a page without repeating rows', () => {
    expect(reportsRequest(SA_ID, DEFAULT_REPORTS_QUERY, 1)).toEqual({ saId: SA_ID, page: 1, pageSize: 20 });
    expect(reportsRequest(SA_ID, { search: '  acme ', level: 'Gold', period: 'last3Months' }, 3)).toEqual({
      saId: SA_ID, page: 3, pageSize: 20, search: 'acme', level: 'Gold', period: 'last3Months',
    });
    expect(mergeReports(ALL.slice(0, 3), ALL.slice(2, 5)).map(r => r.zedId)).toEqual(ALL.slice(0, 5).map(r => r.zedId));
  });

  it('filters and counts a list held on the phone as the server does', () => {
    const v = localView(ALL, { search: 'unit 1', level: 'Gold', period: 'all' });
    // "Unit 1", "Unit 10".."Unit 19": Gold every third.
    expect(v.items.map(r => r.enterpriseName)).toEqual(['Unit 12', 'Unit 15', 'Unit 18']);
    expect(v.total).toBe(3);
    expect(v.allTotal).toBe(45);
    expect(v.levelCounts).toEqual([
      { code: 'Silver', name: 'Silver', count: 5 },
      { code: 'Gold', name: 'Gold', count: 3 },
      { code: 'ZEDX', name: 'ZED-X', count: 3 },
    ]);
    expect(periodStart('thisMonth', new Date(2026, 11, 3))).toEqual(new Date(2026, 11, 1));
    expect(localView(ALL, { ...DEFAULT_REPORTS_QUERY, period: 'thisMonth' }, new Date(2026, 11, 3)).items).toHaveLength(3);
  });
});

describe('Reports tab (2026-12-03, in pages)', () => {
  it('opens on the first 20 with tiles, months and "Showing 20 of 45"; Load more and the end of the list ask the next page', async () => {
    const s = server();
    const { app } = await signedIn(s);
    await app.refreshReports();
    expect(reportCalls(s)).toEqual([expect.objectContaining({ saId: SA_ID, page: 1, pageSize: 20 })]);
    const r = render(app);
    await settle();
    // Home's refresh on opening: page 1 again.
    expect(lastCall(s)).toEqual(expect.objectContaining({ page: 1 }));
    const opened = reportCalls(s).length;

    expect(texts(r)).toEqual(expect.arrayContaining(['45 assessments submitted', 'Showing 20 of 45', 'December 2026', 'Load 20 more']));
    // Tiles from the server's counts (not from the 20 loaded).
    const tile = (code: string) => byTestId(r, `reports-tile-${code}`)[0]!.findAll(n => (n.type as unknown) === 'Text').map(n => String(n.props.children));
    expect(tile('all')).toEqual(['45', 'All']);
    expect(tile('gold')).toEqual(['15', 'Gold']);
    expect(tile('zedx')).toEqual(['15', 'ZED-X']);
    // Compact rows, months with their counts.
    expect(texts(r)).toContain('ZEDMSME1000 · 20 Dec · Lead Assessor');
    expect(byTestId(r, 'reports-month-2026-12')).toHaveLength(1);
    expect(byTestId(r, 'report-ZEDMSME1010')).toHaveLength(1);
    expect(byTestId(r, 'report-ZEDMSME1020')).toHaveLength(0);
    expect(app.reportsView.items).toHaveLength(20);

    await act(async () => pressable(r, 'reports-load-more').props.onPress());
    await settle();
    expect(lastCall(s)).toEqual(expect.objectContaining({ page: 2, pageSize: 20 }));
    expect(app.reportsView.items).toHaveLength(40);
    expect(texts(r)).toEqual(expect.arrayContaining(['Showing 40 of 45', 'Load 5 more']));

    // The end of the list asks the last page; then nothing more.
    await act(async () => r.root.findByType(SectionList).props.onEndReached());
    await settle();
    expect(lastCall(s)).toEqual(expect.objectContaining({ page: 3 }));
    expect(texts(r)).toContain('Showing 45 of 45');
    expect(byTestId(r, 'reports-load-more')).toHaveLength(0);
    await act(async () => r.root.findByType(SectionList).props.onEndReached());
    await act(async () => app.loadMoreReports());
    expect(reportCalls(s)).toHaveLength(opened + 2);

    // Pull to refresh: page 1 again.
    await act(async () => app.refreshReports());
    expect(lastCall(s)).toEqual(expect.objectContaining({ page: 1 }));
    expect(app.reportsView.items).toHaveLength(20);
  });

  it('searches on the server once typing stops, and a tile or chip filters by level', async () => {
    const s = server();
    const { app } = await signedIn(s);
    await app.refreshReports();
    const r = render(app);
    await settle();

    const opened = reportCalls(s).length;
    await act(async () => byTestId(r, 'reports-search')[0]!.props.onChangeText('unit 1'));
    // Not yet: the search waits for the typing to stop.
    expect(reportCalls(s)).toHaveLength(opened);
    await act(async () => new Promise<void>(res => setTimeout(res, SEARCH_DEBOUNCE_MS + 100)));
    await settle();
    expect(reportCalls(s)).toHaveLength(opened + 1);
    expect(lastCall(s)).toEqual(expect.objectContaining({ page: 1, search: 'unit 1' }));
    expect(app.reportsView.total).toBe(11);
    expect(texts(r)).toContain('Showing 11 of 11');

    await act(async () => pressable(r, 'reports-tile-gold').props.onPress());
    await settle();
    expect(lastCall(s)).toEqual(expect.objectContaining({ page: 1, search: 'unit 1', level: 'Gold' }));
    expect(app.reportsView.items.map(x => x.enterpriseName)).toEqual(['Unit 12', 'Unit 15', 'Unit 18']);

    await act(async () => pressable(r, 'reports-period-last3Months').props.onPress());
    expect(lastCall(s)).toEqual(expect.objectContaining({ level: 'Gold', period: 'last3Months' }));
    await act(async () => pressable(r, 'reports-level-all').props.onPress());
    expect(lastCall(s)).not.toHaveProperty('level');
    expect(lastCall(s)).toEqual(expect.objectContaining({ search: 'unit 1', period: 'last3Months' }));

    // Nothing matches: said so.
    await act(async () => app.loadReports({ search: 'nothing like it' }));
    await settle();
    expect(byTestId(r, 'reports-no-match')).toHaveLength(1);
  });

  it('a row opens in place with its status, location and team; one open at a time', async () => {
    const s = server();
    const { app } = await signedIn(s);
    await app.refreshReports();
    const r = render(app);
    await settle();

    expect(byTestId(r, 'report-details-ZEDMSME1000')).toHaveLength(0);
    await act(async () => pressable(r, 'report-toggle-ZEDMSME1000').props.onPress());
    expect(byTestId(r, 'report-details-ZEDMSME1000')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['Certified', 'Updated 25 Dec 2026', 'Pune, Maharashtra', 'Co Person 0', 'ASSESSMENT TEAM']));

    await act(async () => pressable(r, 'report-toggle-ZEDMSME1001').props.onPress());
    expect(byTestId(r, 'report-details-ZEDMSME1000')).toHaveLength(0);
    expect(byTestId(r, 'report-details-ZEDMSME1001')).toHaveLength(1);
    await act(async () => pressable(r, 'report-toggle-ZEDMSME1001').props.onPress());
    expect(byTestId(r, 'report-details-ZEDMSME1001')).toHaveLength(0);
  });

  it('keeps the first page and the counts per assessor; offline it shows them, says so and loads no more', async () => {
    const s = server();
    const { app } = await signedIn(s);
    await app.refreshReports();
    const kept = await app.cache.get<{ items: ReportSummary[]; total: number; levelCounts: unknown[] }>('sa.reports.' + SA_ID);
    expect(kept?.items).toHaveLength(20);
    expect(kept?.total).toBe(45);
    // A filtered list is not kept.
    await app.loadReports({ level: 'Gold' });
    expect((await app.cache.get<{ items: ReportSummary[] }>('sa.reports.' + SA_ID))?.items[0]?.zedId).toBe('ZEDMSME1000');
    expect((await app.cache.get<{ total: number }>('sa.reports.' + SA_ID))?.total).toBe(45);

    // The next start without a network: the kept page.
    const profile = app.assessor!;
    app.signOut();
    await app.signedInAs(profile, null);
    expect(app.reportsView.items).toHaveLength(20);
    expect(app.reportsView.allTotal).toBe(45);

    s.online = false;
    const fetchState = jest.mocked(NetInfo.fetch);
    fetchState.mockResolvedValue({ isConnected: false } as never);
    try {
      const calls = reportCalls(s).length;
      const r = render(app);
      await settle();
      await settle();
      expect(app.reportsView.offline).toBe(true);
      expect(texts(r).some(x => x.startsWith('You are offline.'))).toBe(true);
      expect(texts(r)).toEqual(expect.arrayContaining(['45 assessments submitted', 'Showing 20 of 45']));
      expect(byTestId(r, 'reports-load-more')).toHaveLength(0);
      await act(async () => app.loadMoreReports());
      // Offline, the level filter works on the kept page.
      await act(async () => pressable(r, 'reports-tile-silver').props.onPress());
      expect(app.reportsView.items.every(x => x.certificationType === 'Silver')).toBe(true);
      expect(app.reportsView.items).toHaveLength(7);
      expect(reportCalls(s)).toHaveLength(calls);
    } finally {
      fetchState.mockResolvedValue({ isConnected: true } as never);
    }
  });

  it('an older server that answers the whole list: everything shown, filtered on the phone, no paging', async () => {
    const whole = ALL.slice(0, 25);
    const s = new FakeServer(r => {
      const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
      if (name === 'Reports') return { status: '1', reports: whole };
      if (name === 'SignIn') return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID, levels: [] }, assessments: [] };
      return { status: '1' };
    });
    const { app } = await signedIn(s);
    await app.refreshReports();
    expect(app.reportsView.items).toHaveLength(25);
    expect(app.reportsView.total).toBe(25);
    await act(async () => app.loadMoreReports());
    expect(reportCalls(s)).toHaveLength(1);
    await app.loadReports({ level: 'ZEDX' });
    expect(app.reportsView.items).toHaveLength(8);
    expect(app.reportsView.levelCounts.find(l => l.code === 'Gold')?.count).toBe(9);
  });
});
