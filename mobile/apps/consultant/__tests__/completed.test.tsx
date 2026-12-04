// 2026-12-04 (approved): the Completed list of My cases comes from the server (SA/CompletedCases), 20 at a time with
// "Load 20 more", searched and filtered there, grouped by the completed month; a row opens read-only details; no PDF.
import React from 'react';
import ReactTestRenderer, { act } from 'react-test-renderer';
import NetInfo from '@react-native-community/netinfo';
import { APP_TOKEN_HEADER, StackNavigator, UiHost } from '@zed/shared';
import { SCREENS } from '../App';
import { SaAppProvider } from '../src/app/context';
import type { SaApp } from '../src/app/SaApp';
import { signIn } from '../src/flows/login';
import { byCompletedMonth, type AssessmentSummary, type CompletedCase } from '../src/portfolio';
import { SEARCH_DELAY_MS } from '../src/screens/CompletedCases';
import { FakeServer, makeApp, type SentRequest } from './helpers/harness';
import { SA_ID, ZED_ID } from './helpers/fixtures';

jest.setTimeout(60000);

type R = ReactTestRenderer.ReactTestRenderer;
const mounted: R[] = [];

afterEach(() => {
  for (const r of mounted.splice(0)) act(() => r.unmount());
});

const team = [
  { assessorId: SA_ID, name: 'RN Lead Consultant', role: 'Lead', userType: 1, email: 'lead@zed.test', mobile: '9810011122' },
  { assessorId: 'ZEDRNCC02', name: 'RN Co Consultant', role: 'Co', userType: 2, email: 'co@zed.test', mobile: '9850499001' },
];

/** Completed milestone n (1-based) of the server's newest-first list: 8 per month from November 2026 back. */
const completed = (n: number): CompletedCase => {
  const month = 10 - Math.floor((n - 1) / 8);
  const day = 28 - ((n - 1) % 8);
  return {
    zedId: `ZEDCMP${String(n).padStart(4, '0')}`,
    certificationType: n % 2 ? 'Silver' : 'Gold',
    levelName: n % 2 ? 'Silver' : 'Gold',
    enterpriseName: `Completed Unit ${n}`,
    milestone: 1 + (n % 3),
    milestoneLabel: 'Baseline Diagnostic & Action Plan',
    visitFromDate: '2026-09-01T00:00:00',
    visitToDate: '2026-09-03T00:00:00',
    completedDate: `2026-${String(month + 1).padStart(2, '0')}-${String(day).padStart(2, '0')}T10:00:00`,
    certificationStatus: 100,
    stage: 'completed',
    statusLabel: 'Accepted',
    role: 'Lead',
    userType: 1,
    team,
    milestones: [
      { no: 1, status: 'done', label: 'Baseline Diagnostic & Action Plan' },
      { no: 2, status: 'locked' },
      { no: 3, status: 'locked' },
    ],
  };
};

const active: AssessmentSummary = {
  zedId: ZED_ID,
  certificationType: 'Silver',
  enterpriseName: 'RN Consultancy Unit Pvt Ltd',
  assessmentDate: '2026-12-10T09:00:00',
  stage: 'scheduled',
  canOpen: true,
  userType: 1,
  milestone: 1,
  team,
};

type Completed = { total: number; years: number[]; fail?: boolean };

/** The fake server: SA/CompletedCases pages `total` rows by offset (the search and filters are the server's: recorded only). */
function server(state: Completed = { total: 45, years: [2026, 2025] }) {
  return new FakeServer((r: SentRequest) => {
    const name = r.url.split('/SA/')[1]?.split('?')[0] ?? '';
    if (name === 'SignIn') return { status: '1', appToken: 'tok-a', profile: { assessorId: SA_ID, name: 'RN Lead Consultant' }, assessments: [active] };
    if (name === 'CompletedCases') {
      if (state.fail) return { status: '0', errorMessage: 'The server is busy. Please try again.' };
      const offset = Number(r.json?.offset ?? 0);
      const rows = Array.from({ length: Math.max(0, Math.min(20, state.total - offset)) }, (_, i) => completed(offset + i + 1));
      return { status: '1', total: state.total, offset, pageSize: 20, hasMore: offset + rows.length < state.total, years: offset === 0 ? state.years : null, cases: rows };
    }
    return { status: '1' };
  });
}

function render(app: SaApp, name: string, params?: Record<string, unknown>) {
  let r!: R;
  act(() => {
    r = ReactTestRenderer.create(
      <UiHost>
        <SaAppProvider app={app}>
          <StackNavigator screens={SCREENS} initial={{ name, params }} />
        </SaAppProvider>
      </UiHost>,
    );
  });
  mounted.push(r);
  return r;
}

const byTestId = (r: R, id: string) => r.root.findAll(n => n.props.testID === id && typeof n.type === 'string');
const byPrefix = (r: R, prefix: string) => r.root.findAll(n => typeof n.props.testID === 'string' && n.props.testID.startsWith(prefix) && typeof n.type === 'string');
const handler = (r: R, id: string, prop = 'onPress') => r.root.findAll(n => n.props.testID === id && typeof n.props[prop] === 'function')[0]!;
const texts = (r: R) => r.root.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().join(''));
const within = (node: ReactTestRenderer.ReactTestInstance) => node.findAll(n => (n.type as unknown) === 'Text').map(n => [n.props.children].flat().join(''));
const rows = (r: R) => byPrefix(r, 'completed-ZEDCMP').map(n => String(n.props.testID));
/** The search and filters a request sent (left out = none). */
const sent = (x: SentRequest) => ({ search: x.json?.search ?? null, year: x.json?.year ?? null, level: x.json?.level ?? null });
const calls = (s: FakeServer) => s.requests.filter(x => x.url.endsWith('/SA/CompletedCases'));
const settle = async () => {
  for (let i = 0; i < 4; i++) await act(async () => undefined);
};

/** Signs in and opens My cases → Completed. */
async function openCompleted(s: FakeServer) {
  const { app } = await makeApp(s);
  await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
  const r = render(app, 'Home', { tab: 'assessments' });
  await settle();
  await act(async () => handler(r, 'filter-completed').props.onPress());
  await settle();
  return { app, r };
}

describe('Completed cases (server-paged, read-only)', () => {
  it('loads 20 at a time from the server with Load 20 more until all are loaded', async () => {
    const s = server();
    const { r } = await openCompleted(s);
    expect(calls(s)).toHaveLength(1);
    expect(calls(s)[0]!.json).toMatchObject({ saId: SA_ID, offset: 0 });
    expect(sent(calls(s)[0]!)).toEqual({ search: null, year: null, level: null });
    expect(calls(s)[0]!.headers![APP_TOKEN_HEADER]).toBe('tok-a');
    expect(rows(r)).toHaveLength(20);
    expect(texts(r)).toEqual(expect.arrayContaining(['Showing 20 of 45 completed cases', 'Load 20 more']));

    await act(async () => handler(r, 'completed-load-more').props.onPress());
    await settle();
    expect(calls(s)[1]!.json).toMatchObject({ offset: 20 });
    expect(rows(r)).toHaveLength(40);
    // The last page has 5.
    expect(texts(r)).toEqual(expect.arrayContaining(['Showing 40 of 45 completed cases', 'Load 5 more']));
    await act(async () => handler(r, 'completed-load-more').props.onPress());
    await settle();
    expect(calls(s)[2]!.json).toMatchObject({ offset: 40 });
    expect(rows(r)).toHaveLength(45);
    expect(byTestId(r, 'completed-load-more')).toHaveLength(0);
    expect(texts(r)).toEqual(expect.arrayContaining(['All completed cases are shown.']));
    // The active list is not mixed in: its case card is not shown.
    expect(byTestId(r, 'assessment-' + ZED_ID)).toHaveLength(0);
  });

  it('groups the rows by completed month and shows each row in full', async () => {
    const s = server({ total: 12, years: [2026] });
    const { r } = await openCompleted(s);
    expect(byTestId(r, 'completed-month-2026-10')).toHaveLength(1);
    expect(byTestId(r, 'completed-month-2026-9')).toHaveLength(1);
    const all = texts(r);
    expect(all).toEqual(expect.arrayContaining(['NOVEMBER 2026', 'OCTOBER 2026']));
    expect(all.indexOf('NOVEMBER 2026')).toBeLessThan(all.indexOf('OCTOBER 2026'));
    // Unit name and ZED ID, level, milestone, visit range, completed date.
    expect(all).toEqual(
      expect.arrayContaining(['ZEDCMP0001', 'Completed Unit 1', 'ZED Silver', 'Milestone 2', 'Baseline Diagnostic & Action Plan', 'Visit 01 – 03 Sep 2026', 'Completed on 28 Nov 2026']),
    );
    expect(byTestId(r, 'completed-date-ZEDCMP0001-2')).toHaveLength(1);
    // The month function keeps the server's order.
    const groups = byCompletedMonth([completed(1), completed(9), completed(2), { ...completed(3), completedDate: null }]);
    expect(groups.map(g => [g.month, g.year, g.cases.length])).toEqual([
      ['November', 2026, 2],
      ['October', 2026, 1],
      [null, null, 1],
    ]);
  });

  it('opens the same team popup as the other cards from the team chip', async () => {
    const s = server({ total: 3, years: [2026] });
    const { r } = await openCompleted(s);
    expect(texts(r)).toEqual(expect.arrayContaining(['2 member team']));
    await act(async () => handler(r, 'team-ZEDCMP0001-2').props.onPress());
    expect(byTestId(r, 'team-popup')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['CONSULTANT TEAM', '2 members', 'RN Lead Consultant', 'RN Co Consultant', 'co@zed.test']));
  });

  it('searches on the server and filters by year and level with chips', async () => {
    const s = server();
    const { r } = await openCompleted(s);
    expect(byTestId(r, 'completed-year-2026')).toHaveLength(1);
    expect(byTestId(r, 'completed-year-2025')).toHaveLength(1);

    await act(async () => handler(r, 'completed-year-2025').props.onPress());
    await settle();
    expect(calls(s).at(-1)!.json).toMatchObject({ offset: 0, year: 2025 });
    expect(sent(calls(s).at(-1)!).level).toBeNull();

    await act(async () => handler(r, 'completed-level-zedx').props.onPress());
    await settle();
    expect(calls(s).at(-1)!.json).toMatchObject({ offset: 0, year: 2025, level: 'ZEDX' });

    // The search waits for the last key, then asks the server (the page starts again at 0).
    const before = calls(s).length;
    await act(async () => handler(r, 'completed-search', 'onChangeText').props.onChangeText(' ZEDCMP00 '));
    expect(calls(s)).toHaveLength(before);
    await act(async () => new Promise(done => setTimeout(done, SEARCH_DELAY_MS + 50)));
    await settle();
    expect(calls(s).at(-1)!.json).toMatchObject({ offset: 0, search: 'ZEDCMP00', year: 2025, level: 'ZEDX' });

    // Back to every year and level.
    await act(async () => handler(r, 'completed-year-all').props.onPress());
    await act(async () => handler(r, 'completed-level-all').props.onPress());
    await settle();
    expect(sent(calls(s).at(-1)!)).toEqual({ search: 'ZEDCMP00', year: null, level: null });
  });

  it('says when nothing matches, and when there are no completed cases', async () => {
    const s = server({ total: 0, years: [] });
    const { r } = await openCompleted(s);
    expect(byTestId(r, 'completed-empty')).toHaveLength(1);
    await act(async () => handler(r, 'completed-level-gold').props.onPress());
    await settle();
    expect(byTestId(r, 'completed-no-match')).toHaveLength(1);
  });

  it('offline or on an error says so with Retry and keeps the rows already loaded', async () => {
    const state: Completed = { total: 45, years: [2026] };
    const s = server(state);
    const { r } = await openCompleted(s);
    expect(rows(r)).toHaveLength(20);

    // The server unreachable on "Load 20 more": the message and Retry; the 20 rows stay.
    s.online = false;
    await act(async () => handler(r, 'completed-load-more').props.onPress());
    await settle();
    expect(byTestId(r, 'completed-error')).toHaveLength(1);
    expect(texts(r)).toEqual(expect.arrayContaining(['The completed cases could not be loaded. Please tap Retry.']));
    expect(rows(r)).toHaveLength(20);
    expect(byTestId(r, 'completed-load-more')).toHaveLength(0);

    // The phone offline: its own message; still the 20 rows.
    s.online = true;
    (NetInfo.fetch as jest.Mock).mockResolvedValueOnce({ isConnected: false });
    await act(async () => handler(r, 'completed-retry').props.onPress());
    await settle();
    expect(texts(r)).toEqual(expect.arrayContaining(['You are offline. Connect to the internet and tap Retry to load the completed cases.']));
    expect(rows(r)).toHaveLength(20);

    // A refusal of the server shows its message.
    state.fail = true;
    await act(async () => handler(r, 'completed-retry').props.onPress());
    await settle();
    expect(texts(r)).toEqual(expect.arrayContaining(['The server is busy. Please try again.']));
    expect(rows(r)).toHaveLength(20);

    // Retry loads the next page after the rows already shown.
    state.fail = false;
    await act(async () => handler(r, 'completed-retry').props.onPress());
    await settle();
    expect(calls(s).at(-1)!.json).toMatchObject({ offset: 20 });
    expect(byTestId(r, 'completed-error')).toHaveLength(0);
    expect(rows(r)).toHaveLength(40);
  });

  it('a row opens read-only details: no Open button, nothing to change, no report or PDF', async () => {
    const s = server({ total: 3, years: [2026] });
    const { r } = await openCompleted(s);
    const sent = s.requests.length;
    await act(async () => handler(r, 'completed-ZEDCMP0001-2').props.onPress());
    await settle();
    expect(byTestId(r, 'case-detail')).toHaveLength(1);
    const page = byTestId(r, 'case-detail')[0]!;
    const all = within(page);
    expect(all).toEqual(
      expect.arrayContaining([
        'Completed Unit 1',
        'This milestone is completed. Its details are view only.',
        'Completed on',
        '28 Nov 2026',
        'Milestone 2 · Baseline Diagnostic & Action Plan',
        '01 – 03 Sep 2026',
        'RN Co Consultant',
      ]),
    );
    expect(byTestId(r, 'open-milestone')).toHaveLength(0);
    expect(all.some(x => /^Open /.test(x))).toBe(false);
    // Nothing editable on the page, nothing read from the server or the phone's copy for it.
    expect(page.findAll(n => typeof n.props.onChangeText === 'function')).toHaveLength(0);
    expect(page.findAll(n => typeof n.props.testID === 'string' && /^(view|clean)-/.test(n.props.testID))).toHaveLength(0);
    // No report or PDF on the details page.
    expect(all.some(x => /report|pdf/i.test(x))).toBe(false);
    expect(s.requests.slice(sent)).toHaveLength(0);
  });

  it('no PDF or report anywhere in the completed list', async () => {
    const s = server({ total: 45, years: [2026] });
    const { r } = await openCompleted(s);
    await act(async () => handler(r, 'completed-load-more').props.onPress());
    await settle();
    const list = byTestId(r, 'completed-list')[0]!;
    expect(within(list).length).toBeGreaterThan(100);
    expect(within(list).some(x => /report|pdf/i.test(x))).toBe(false);
    expect(list.findAll(n => typeof n.props.testID === 'string' && /report|pdf/i.test(n.props.testID))).toHaveLength(0);
    expect(s.requests.filter(x => /AppReport/.test(x.url))).toHaveLength(0);
  });

  it('the Active and All lists work as before', async () => {
    const s = server();
    const { app } = await makeApp(s);
    await signIn(app, { assessorId: SA_ID, password: 'Secret1' }, true);
    const r = render(app, 'Home', { tab: 'assessments' });
    await settle();
    expect(byTestId(r, 'assessment-' + ZED_ID)).toHaveLength(1);
    expect(byTestId(r, 'view-' + ZED_ID)).toHaveLength(1);
    await act(async () => handler(r, 'filter-all').props.onPress());
    await settle();
    expect(byTestId(r, 'assessment-' + ZED_ID)).toHaveLength(1);
    // The completed list is asked for only when Completed is chosen.
    expect(calls(s)).toHaveLength(0);
  });
});
