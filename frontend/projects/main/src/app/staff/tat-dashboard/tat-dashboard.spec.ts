import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { EXPORT_XLSX_API } from '../table-export';
import { TatDashboardPage } from './tat-dashboard';
import { TAT_DASHBOARD_API, TatCasesResponse, TatDashboardResponse, TatInsights, TatStageResponse, tatQuery } from './tat-dashboard.api';
import { quarterLabel } from './tat-concerns';

/** 2026-12-03 (approved TAT dashboard). */
describe('TatDashboardPage', () => {
  let fixture: ComponentFixture<TatDashboardPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const data = (over: Partial<TatDashboardResponse> = {}): TatDashboardResponse => ({
    generatedAt: '2026-12-03T10:30:00',
    summary: {
      modules: [
        { module: 'Assessment', open: 5, within: 1, delayed: 3, noTat: 1, waitingOnMsme: 1, onTimePercent: 25, averageDays: 12.46, available: true },
        { module: 'Handholding', open: 0, within: 0, delayed: 0, noTat: 0, waitingOnMsme: 0, onTimePercent: null, averageDays: null, available: true },
        { module: 'Surveillance', open: 0, within: 0, delayed: 0, noTat: 0, waitingOnMsme: 0, onTimePercent: null, averageDays: null, available: false },
        { module: 'Incentives', open: 1, within: 0, delayed: 1, noTat: 0, waitingOnMsme: 0, onTimePercent: 0, averageDays: 20, available: true },
      ],
      statuses: [
        { module: 'Assessment', status: '3', name: 'Desktop assessment', cases: 2, delayed: 2, averageDays: 10, tatDays: 5, within: 0 },
        { module: 'Assessment', status: '1', name: 'Application submitted', cases: 3, delayed: 1, averageDays: 2, tatDays: null, within: 0 },
        { module: 'Incentives', status: 'WithAgency', name: 'With the agency', cases: 1, delayed: 1, averageDays: 20, tatDays: 7, within: 0 },
      ],
      owners: [
        { type: 'assessor', cases: 2, delayed: 2, averageLateDays: 11.5, within: 0 },
        { type: 'incentive-agency', cases: 1, delayed: 1, averageLateDays: 13, within: 0 },
        { type: 'msme', cases: 1, delayed: 1, averageLateDays: 40, within: 0 },
      ],
      namedOwners: [
        { type: 'assessor', id: 'ASR1', name: 'Asha Rao', cases: 2, delayed: 2, averageLateDays: 11.5 },
        { type: 'incentive-agency', id: 'INC1', name: 'Incentive Agency One', cases: 1, delayed: 1, averageLateDays: 13 },
      ],
      ageing: [{ bucket: '1-7', cases: 1 }, { bucket: '8-15', cases: 1 }, { bucket: '16-30', cases: 1 }, { bucket: '30+', cases: 1 }],
      trend: [
        { month: '2026-11', closed: 0, within: 0, percent: null },
        { month: '2026-12', closed: 2, within: 1, percent: 50 },
      ],
    },
    options: {
      modules: ['Assessment', 'Handholding', 'Surveillance', 'Incentives'],
      levels: [{ code: 'Silver', name: 'Silver', module: 'Assessment' }, { code: 'SCH1', name: 'Solar Scheme', module: 'Incentives' }],
      states: [{ code: '9', name: 'UTTAR PRADESH' }, { code: '27', name: 'MAHARASHTRA' }],
      owners: ['agency', 'assessor', 'msme'],
      ageBuckets: ['1-7', '8-15', '16-30', '30+'],
    },
    scopeStates: ['UTTAR PRADESH'],
    hideNames: false,
    unavailable: ['Surveillance'],
    ...over,
  });

  const cases = (): TatCasesResponse => ({
    rows: [
      { zedId: 'ZED2', unit: 'Unit Two', module: 'Assessment', level: 'Silver', levelName: 'Silver', status: '3', statusName: 'Desktop assessment', ownerType: 'assessor',
        ownerName: 'Asha Rao', days: 25.04, tatDays: 5, lateDays: 20.04, closedOn: null, closedWithin: null },
      { zedId: 'ZED1', unit: null, module: 'Assessment', level: 'Silver', levelName: 'Silver', status: '3', statusName: 'Desktop assessment', ownerType: 'assessor',
        ownerName: null, days: 8, tatDays: 5, lateDays: 3, closedOn: null, closedWithin: null },
    ],
    total: 2, shown: 2, hideNames: false,
  });

  const dashboard = () => http.expectOne((r) => r.url === TAT_DASHBOARD_API);

  async function open(response = data()) {
    await TestBed.configureTestingModule({ imports: [TatDashboardPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(TatDashboardPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    dashboard().flush(response);
    await settle();
  }

  afterEach(() => http.verify());

  it('shows a tile per module, the user\'s states and the modules not available now', async () => {
    await open();
    const tile = (m: string) => el.querySelector(`[data-module="${m}"]`) as HTMLElement;
    expect(tile('Assessment').querySelector('.td-big')!.textContent).toContain('5');
    expect(tile('Assessment').querySelector('[data-fig="delayed"]')!.textContent).toContain('3');
    expect(tile('Assessment').querySelector('[data-fig="percent"]')!.textContent).toBe('25%');
    expect(tile('Assessment').textContent).toContain('12.5');
    expect(tile('Surveillance').textContent).toContain('Not available now');
    expect(el.querySelector('[data-unavailable]')!.textContent).toContain('Surveillance');
    expect(el.textContent).toContain('UTTAR PRADESH');
    // 2026-12-09: the headline cards add up the modules that could be read.
    const kpi = (k: string) => el.querySelector(`[data-kpi="${k}"] .td-kpi-val`)!.textContent!.trim();
    expect([kpi('open'), kpi('delayed'), kpi('within'), kpi('percent'), kpi('msme')]).toEqual(['6', '4', '1', '20%', '1']);
    expect(el.querySelectorAll('[data-module="Assessment"] .td-donut .arc').length).toBe(3);
    expect(el.querySelectorAll('[data-kpi="percent"] .td-ring .arc').length).toBe(2);
    // "Where cases get stuck": within / delayed / no TAT stacked; the days in red when over the TAT.
    const bar = (key: string) => el.querySelector(`[data-status="${key}"]`) as HTMLElement;
    expect(bar('Assessment:3').querySelector('.td-bar-val')!.classList).toContain('over');
    expect(bar('Assessment:3').querySelectorAll('.seg').length).toBe(1);
    expect(bar('Assessment:3').querySelector('.seg.bad')).not.toBeNull();
    expect(bar('Assessment:1').querySelector('.td-bar-val')!.classList).not.toContain('over');
    expect((bar('Assessment:1').querySelector('.seg.none') as HTMLElement).style.flexGrow).toBe('2');
    expect(bar('Assessment:1').getAttribute('data-status')).toBe('Assessment:1');
    expect(bar('Assessment:1').querySelector('.td-stack')!.getAttribute('aria-label')).toBe('0 within TAT, 1 delayed, 2 with no TAT set');
    // Waiting on MSME apart, not among the owners.
    expect(el.querySelector('[data-owner="msme"]')).toBeNull();
    expect(el.querySelector('[data-msme] .td-big')!.textContent).toContain('1');
    // Named owners of the first type; the chips switch the type.
    expect(el.querySelector('[data-named="ASR1"]')!.textContent).toContain('Asha Rao');
    (el.querySelector('[data-tab="incentive-agency"]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('[data-named="INC1"]')).not.toBeNull();
    expect(el.querySelector('[data-named="ASR1"]')).toBeNull();
    // Ageing and the trend.
    expect([...el.querySelectorAll('[data-age]')].map((b) => `${b.querySelector('.td-col-val')!.textContent!.trim()} ${b.querySelector('.td-col-label')!.textContent!.trim()}`))
      .toEqual(['1 1-7 days', '1 8-15 days', '1 16-30 days', '1 30+ days']);
    expect(el.querySelector('[data-month="2026-12"]')!.textContent).toContain('50%');
    expect((el.querySelector('[data-month="2026-11"]') as HTMLButtonElement).disabled).toBe(true);
    expect(el.querySelector('[data-trend-empty]')).toBeNull();
  });

  it('opens the delayed cases of every module from the headline card and of one status from its row', async () => {
    await open();
    (el.querySelector('[data-kpi="delayed"]') as HTMLButtonElement).click();
    await settle();
    let req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect(req.request.params.get('kind')).toBe('delayed');
    expect(req.request.params.has('pickModule')).toBe(false);
    req.flush(cases());
    await settle();
    expect(el.querySelector('[data-drawer="tat-cases"] h3')!.textContent).toBe('Delayed');
    (el.querySelector('[data-drawer="tat-cases"] .sd-x') as HTMLButtonElement).click();
    await settle();
    (el.querySelectorAll('[data-status="Assessment:3"] .td-count')[1] as HTMLButtonElement).click();
    await settle();
    req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect([req.request.params.get('kind'), req.request.params.get('pickModule'), req.request.params.get('status')]).toEqual(['delayed', 'Assessment', '3']);
    req.flush(cases());
    await settle();
    expect(el.querySelector('[data-drawer="tat-cases"] h3')!.textContent).toBe('Assessment · Desktop assessment · Delayed');
  });

  it('says so when no case closed in the 12 months', async () => {
    await open(data({ summary: { ...data().summary, trend: [{ month: '2026-12', closed: 0, within: 0, percent: null }] } }));
    expect(el.querySelector('[data-trend-empty]')!.textContent).toContain('No cases closed in these 12 months');
  });

  it('opens the cases behind a number in the side panel and exports them to Excel', async () => {
    await open();
    (el.querySelector('[data-module="Assessment"] [data-fig="delayed"]') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect(req.request.params.get('kind')).toBe('delayed');
    expect(req.request.params.get('pickModule')).toBe('Assessment');
    req.flush(cases());
    await settle();
    const drawer = el.querySelector('[data-drawer="tat-cases"]') as HTMLElement;
    expect(drawer.querySelector('h3')!.textContent).toBe('Assessment · Delayed');
    expect(drawer.querySelector('[data-zed="ZED2"]')!.textContent!.replace(/\s+/g, ' ')).toContain('Asha Rao (Assessor)');
    expect(drawer.querySelector('[data-zed="ZED2"] td.late')!.textContent).toBe('20');
    expect(drawer.querySelector('[data-zed="ZED1"]')!.textContent).toContain('Assessor');
    expect(drawer.textContent).toContain('2 cases');

    [...drawer.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Export to Excel')!.click();
    await settle();
    const post = http.expectOne(EXPORT_XLSX_API);
    const sheet = post.request.body.sheets[0];
    expect(sheet.columns).toEqual(['ZED ID', 'Unit', 'Module', 'Level / scheme', 'Status', 'Owner', 'Days', 'TAT', 'Days late']);
    expect(sheet.rows[0]).toEqual(['ZED2', 'Unit Two', 'Assessment', 'Silver', 'Desktop assessment', 'Asha Rao (Assessor)', 25, 5, 20]);
    post.flush(new Blob());
    await settle();

    (drawer.querySelector('.sd-x') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('[data-drawer="tat-cases"]')).toBeNull();
  });

  it('offers only the states and owners that go with the chosen module and level (2026-12-12)', async () => {
    const d = data();
    d.options = { ...d.options, owners: ['agency', 'assessor', 'co', 'consultant', 'incentive-agency', 'msme'],
      ownersByModule: { Assessment: ['agency', 'assessor', 'msme'], Handholding: ['co', 'consultant', 'msme'], Surveillance: ['agency', 'assessor', 'msme'], Incentives: ['incentive-agency', 'msme'] },
      combos: [{ module: 'Assessment', level: 'Silver', state: '9' }, { module: 'Incentives', level: 'SCH1', state: '27' }] };
    await open(d);
    const opts = (id: string) => [...(el.querySelector(id) as HTMLSelectElement).options].map((o) => o.value);
    expect(opts('#td-state')).toEqual(['', '9', '27']);
    const module = el.querySelector('#td-module') as HTMLSelectElement;
    module.value = 'Surveillance';
    module.dispatchEvent(new Event('change'));
    await settle();
    dashboard().flush(d);
    await settle();
    // Surveillance: no consultant or incentive owners, and no state without a surveillance case.
    expect(opts('#td-owner')).toEqual(['', 'agency', 'assessor', 'msme']);
    expect(opts('#td-state')).toEqual(['']);
    module.value = 'Incentives';
    module.dispatchEvent(new Event('change'));
    await settle();
    dashboard().flush(d);
    await settle();
    expect(opts('#td-owner')).toEqual(['', 'incentive-agency', 'msme']);
    expect(opts('#td-state')).toEqual(['', '27']);
  });

  it('sends the filters with every call, narrows the levels to the module and opens a named owner\'s cases', async () => {
    await open();
    const module = el.querySelector('#td-module') as HTMLSelectElement;
    module.value = 'Incentives';
    module.dispatchEvent(new Event('change'));
    await settle();
    const req = dashboard();
    expect(req.request.params.get('module')).toBe('Incentives');
    req.flush(data());
    await settle();
    expect([...(el.querySelector('#td-level') as HTMLSelectElement).options].map((o) => o.textContent!.trim())).toEqual(['All', 'Solar Scheme']);

    (el.querySelector('[data-named="ASR1"] .td-link.bad') as HTMLButtonElement).click();
    await settle();
    const c = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect(c.request.params.get('module')).toBe('Incentives');
    expect(c.request.params.get('ownerType')).toBe('assessor');
    expect(c.request.params.get('ownerId')).toBe('ASR1');
    expect(c.request.params.get('kind')).toBe('delayed');
    c.flush({ rows: [], total: 0, shown: 0, hideNames: false });
    await settle();
    expect(el.querySelector('[data-drawer="tat-cases"]')!.textContent).toContain('No cases');
  });

  it('By name: tabs with counts, most delayed first, the share and days-late tags, search and Show all (2026-12-12)', async () => {
    const d = data();
    const agencies = Array.from({ length: 12 }, (_, i) => ({ type: 'agency', id: `AG${i + 1}`, name: `Agency ${i + 1}`, cases: 4, delayed: 0, averageLateDays: null as number | null }));
    agencies[5] = { ...agencies[5], delayed: 3, averageLateDays: 12 };
    agencies[8] = { ...agencies[8], delayed: 1, averageLateDays: 2 };
    d.summary.namedOwners = [...agencies, ...d.summary.namedOwners];
    await open(d);
    const tab = el.querySelector('[data-tab="agency"]')!;
    expect([...tab.querySelectorAll('span')].map((x) => x.textContent!.trim())).toEqual(['Agencies', '12', '2 delayed']);
    const rows = () => [...el.querySelectorAll<HTMLElement>('[data-named]')];
    // Most delayed first, 10 rows, then Show all.
    expect(rows().map((r) => r.getAttribute('data-named')).slice(0, 2)).toEqual(['AG6', 'AG9']);
    expect(rows().length).toBe(10);
    expect(rows()[0].querySelector('[data-share]')!.textContent).toBe('75%');
    expect(rows()[0].querySelector('[data-late]')!.classList).toContain('l2');
    expect(rows()[0].querySelector('[data-late]')!.textContent!.trim()).toBe('12 days');
    expect(rows()[1].querySelector('[data-late]')!.classList).toContain('l1');
    expect(rows()[2].querySelector('[data-late]')!.textContent!.trim()).toBe('On time');
    expect(el.querySelector('[data-named-foot]')!.textContent).toContain('12 agencies · 48 open cases · 4 delayed');
    (el.querySelector('[data-show-all]') as HTMLButtonElement).click();
    await settle();
    expect(rows().length).toBe(12);
    expect(el.querySelector('[data-show-all]')).toBeNull();
    // Search by name or ID.
    const q = el.querySelector('[data-named-search]') as HTMLInputElement;
    q.value = 'ag1';
    q.dispatchEvent(new Event('input'));
    await settle();
    expect(rows().map((r) => r.getAttribute('data-named'))).toEqual(['AG1', 'AG10', 'AG11', 'AG12']);
    expect(el.querySelector('[data-named-foot]')!.textContent).toContain('4 of 12 match');
    // Sort by name; another tab clears the search.
    const sort = el.querySelector('[data-named-sort]') as HTMLSelectElement;
    sort.value = 'name';
    sort.dispatchEvent(new Event('change'));
    await settle();
    expect(rows()[0].getAttribute('data-named')).toBe('AG1');
    (el.querySelector('[data-tab="assessor"]') as HTMLButtonElement).click();
    await settle();
    expect(rows().map((r) => r.getAttribute('data-named'))).toEqual(['ASR1']);
    expect((el.querySelector('[data-named-search]') as HTMLInputElement).value).toBe('');
  });

  it('refreshes on demand and shows no names when they are hidden for the login', async () => {
    await open(data({ hideNames: true, scopeStates: null }));
    expect(el.querySelector('[data-hidden-names]')!.textContent).toContain('Names are hidden for your login.');
    expect(el.querySelector('[data-named]')).toBeNull();
    expect(el.textContent).toContain('All India');
    [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Refresh')!.click();
    await settle();
    const req = dashboard();
    expect(req.request.params.get('fresh')).toBe('true');
    req.flush(data());
    await settle();
  });

  // ------------------------------------------------------------------ 2026-12-05: the TAT console views

  const insights = (over: Partial<TatInsights> = {}): TatInsights => ({
    concerns: [
      { kind: 'late-stage', tone: 'red', module: 'Assessment', subject: 'Site assessment scheduled', subjectId: '8', count: 4, total: 6, percent: 66.7, days: 7.7, compare: 7, stageKind: 'status' },
      { kind: 'agency-breach', tone: 'red', module: 'Assessment', subject: 'Acme Agency', subjectId: 'AGY1', count: 4, total: 6, percent: 66.7, days: null, compare: 50, stageKind: null },
      { kind: 'no-site', tone: 'amber', module: 'Assessment', subject: 'Beta Agency', subjectId: 'AGY2', count: 3, total: 3, percent: null, days: 90, compare: null, stageKind: null },
      { kind: 'slow-state', tone: 'amber', module: 'Assessment', subject: 'UTTAR PRADESH', subjectId: '9', count: 12, total: 12, percent: null, days: 90, compare: 62, stageKind: null },
      { kind: 'trend', tone: 'red', module: null, subject: '2026-10', subjectId: '2026-07', count: 2, total: 6, percent: 33.3, days: -36.7, compare: 70, stageKind: null },
      { kind: 'pending-state', tone: 'green', module: null, subject: 'MAHARASHTRA', subjectId: '27', count: 0, total: 1, percent: 0, days: null, compare: null, stageKind: null },
    ],
    steps: [
      { module: 'Assessment', kind: 'status', key: '8', name: 'Site assessment scheduled', steps: 6, within: 2, late: 4, averageDays: 7.7, tatDays: 7, latePercent: 66.7, verdict: 'mostly-late' },
      { module: 'Assessment', kind: 'status', key: '9', name: 'Parameters distributed', steps: 10, within: 7, late: 3, averageDays: 2.2, tatDays: 3, latePercent: 30, verdict: 'some-delays' },
      { module: 'Assessment', kind: 'relation', key: 'Registration to certification', name: 'Registration to certification', steps: 4, within: 4, late: 0, averageDays: 40, tatDays: 90, latePercent: 0, verdict: 'on-time' },
      { module: 'Handholding', kind: 'status', key: '1', name: 'Milestone payment done', steps: 2, within: 0, late: 0, averageDays: 3, tatDays: null, latePercent: null, verdict: 'no-tat' },
    ],
    stages: [
      { module: 'Assessment', kind: 'status', key: '8', name: 'Site assessment scheduled' },
      { module: 'Assessment', kind: 'relation', key: 'Registration to certification', name: 'Registration to certification' },
      { module: 'Handholding', kind: 'status', key: '1', name: 'Milestone payment done' },
    ],
    agencies: [
      { module: 'Assessment', id: 'AGY1', name: 'Acme Agency', checks: 12, within: 4, breaching: 8, breachPercent: 66.7, band: 'breaching', averageDays: 9 },
      { module: 'Assessment', id: 'AGY2', name: 'Beta Agency', checks: 11, within: 8, breaching: 3, breachPercent: 27.3, band: 'average', averageDays: 4 },
      { module: 'Handholding', id: 'CO1', name: 'Gamma Consultants', checks: 3, within: 3, breaching: 0, breachPercent: 0, band: 'low-volume', averageDays: 2 },
    ],
    bands: { minChecks: 10, withinBelow: 20, breachingFrom: 50 },
    limits: { lateShare: 25, minSteps: 5, noSiteDays: 90, minCertified: 10 },
    ...over,
  });

  const stage = (): TatStageResponse => ({
    hideNames: false,
    stage: {
      module: 'Assessment', kind: 'status', key: '8', name: 'Site assessment scheduled', tatDays: 7, tatMin: 7, tatMax: 7, completed: 6, averageDays: 7.7, longestDays: 10,
      within: 2, breaching: 5, running: 1, binWidth: 2,
      histogram: [0, 2, 4, 6, 8, 10, 12, 14, 16, 18].map((from, i) => ({ from, to: i === 9 ? null : from + 2, count: from === 2 ? 2 : from === 10 ? 4 : 0, over: from >= 7 })),
      agencies: [{ module: 'Assessment', id: 'AGY1', name: 'Acme Agency', checks: 6, within: 2, breaching: 4, breachPercent: 66.7, band: 'breaching', averageDays: 7.7 }],
    },
  });

  const tab = (label: string) => [...el.querySelectorAll<HTMLButtonElement>('[role="tab"]')].find((b) => b.textContent!.trim() === label)!;

  it('flags the areas of concern red, amber and green and opens a stage or a state from them', async () => {
    await open(data({ insights: insights() }));
    // 2026-12-10: the areas of concern are their own tab, after the stage review (not on the open cases).
    expect(el.querySelector('[data-concern]')).toBeNull();
    expect([...el.querySelectorAll('[role="tab"]')].map((b) => b.textContent!.trim()))
      .toEqual(['Open cases', 'Completed steps', 'Stage review and agencies', 'Areas of concern']);
    tab('Areas of concern').click();
    await settle();
    const rows = [...el.querySelectorAll<HTMLElement>('[data-concern]')];
    // 2026-12-10: grouped by tone (act, watch, on track), the server's order within each.
    expect(rows.map((r) => r.dataset['concern'])).toEqual(['late-stage', 'agency-breach', 'trend', 'no-site', 'slow-state', 'pending-state']);
    const kpi = (k: string) => el.querySelector(`[data-concern-kpis] [data-kpi="${k}"]`)!.textContent!.replace(/\s+/g, ' ');
    expect(['red', 'amber', 'green'].map((k) => el.querySelector(`[data-concern-kpis] [data-kpi="${k}"] b`)!.textContent!.trim())).toEqual(['3', '2', '1']);
    expect(kpi('trend')).toContain('33.3%');
    expect(kpi('trend')).toContain('Last quarter 70%');
    expect(el.querySelector('[data-concern="late-stage"] .tc-meter')!.textContent).toContain('66.7% late · limit 25%');
    expect((el.querySelector('[data-concern="late-stage"] .tc-meter em') as HTMLElement).style.left).toBe('25%');
    // Only the concerns to act on.
    (el.querySelector('.tc-chip[data-tone="red"]') as HTMLButtonElement).click();
    await settle();
    expect([...el.querySelectorAll<HTMLElement>('[data-concern]')].map((r) => r.dataset['tone'])).toEqual(['red', 'red', 'red']);
    (el.querySelector('[data-concerns] .tv-chip') as HTMLButtonElement).click();
    await settle();
    const text = (kind: string) => el.querySelector(`[data-concern="${kind}"]`)!.textContent!.replace(/\s+/g, ' ');
    expect(text('late-stage')).toContain('Site assessment scheduled (Assessment): 4 of 6 finished late (66.7%)');
    expect(text('late-stage')).toContain('7.7 days on average against a TAT of 7 days');
    expect(text('agency-breach')).toContain('Acme Agency (Assessment): 4 of 6 stage checks past the TAT (66.7%)');
    expect(text('no-site')).toContain('3 open cases allotted over 90 days ago, no site assessment yet');
    expect(text('slow-state')).toContain('All India 62 days');
    expect(text('trend')).toContain('On-time share falling: 33.3% this quarter against 70% last quarter');
    expect(text('trend')).toContain('Oct–Dec 2026 so far against Jul–Sep 2026');
    expect(quarterLabel('2026-01')).toBe('Jan–Mar 2026');

    // A state narrows the page.
    (el.querySelector('[data-concern="pending-state"] .tv-link') as HTMLButtonElement).click();
    await settle();
    const req = dashboard();
    expect(req.request.params.get('state')).toBe('27');
    req.flush(data({ insights: insights() }));
    await settle();
    expect(el.querySelector('[data-concern="pending-state"] .tv-link')).toBeNull();   // already narrowed to it

    // A stage opens the stage review.
    (el.querySelector('[data-concern="late-stage"] .tv-link') as HTMLButtonElement).click();
    await settle();
    expect(tab('Stage review and agencies').getAttribute('aria-selected')).toBe('true');
    const s = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage`);
    expect([s.request.params.get('stageModule'), s.request.params.get('stageKind'), s.request.params.get('stage'), s.request.params.get('state')])
      .toEqual(['Assessment', 'status', '8', '27']);
    s.flush(stage());
    await settle();
  });

  it('lists the completed steps against their TAT, sortable, with a verdict and a bar', async () => {
    await open(data({ insights: insights() }));
    tab('Completed steps').click();
    await settle();
    const keys = () => [...el.querySelectorAll<HTMLElement>('[data-step]')].map((r) => r.dataset['step']);
    // Worst share late first within each module.
    expect(keys()).toEqual(['Assessment:status:8', 'Assessment:status:9', 'Assessment:relation:Registration to certification', 'Handholding:status:1']);
    const row = el.querySelector('[data-step="Assessment:status:8"]') as HTMLElement;
    expect(row.querySelector('.tv-tag')!.textContent!.trim()).toBe('Mostly late');
    expect(row.querySelector('.tv-fill')!.classList).toContain('over');
    expect(row.querySelector('.tv-mark')).not.toBeNull();
    expect(el.querySelector('[data-step="Handholding:status:1"] .tv-tag')!.textContent!.trim()).toBe('No TAT set');
    expect(el.querySelector('[data-step="Handholding:status:1"] .tv-mark')).toBeNull();

    // The headline cards: finished, in time (share of the steps with a TAT), late, and the stage slowest against its TAT.
    const card = (k: string) => el.querySelector(`[data-steps-kpis] [data-kpi="${k}"]`) as HTMLElement;
    expect(['finished', 'within', 'late'].map((k) => card(k).querySelector('b')!.textContent!.trim())).toEqual(['22', '13', '7']);
    expect(card('within').textContent).toContain('65% of the steps with a TAT');
    expect(card('finished').querySelectorAll('.tv-split > span').length).toBe(3);
    expect(card('slowest').textContent).toContain('7.7 days');
    expect(card('slowest').textContent).toContain('Site assessment scheduled · TAT 7 days');
    expect(card('slowest').classList).toContain('bad');

    // Sort by average days (longest first), then the other way.
    const header = (label: string) => [...el.querySelectorAll<HTMLButtonElement>('.ts-sort')].find((b) => b.textContent!.includes(label))!;
    header('Average days').click();
    await settle();
    expect(keys().slice(0, 3)).toEqual(['Assessment:relation:Registration to certification', 'Assessment:status:8', 'Assessment:status:9']);
    expect(header('Average days').closest('th')!.getAttribute('aria-sort')).toBe('descending');
    header('Average days').click();
    await settle();
    expect(keys().slice(0, 3)).toEqual(['Assessment:status:9', 'Assessment:status:8', 'Assessment:relation:Registration to certification']);

    // Relations only.
    [...el.querySelectorAll<HTMLButtonElement>('[data-steps] .tv-chip')].find((b) => b.textContent!.trim() === 'Relations')!.click();
    await settle();
    expect(keys()).toEqual(['Assessment:relation:Registration to certification']);
    expect(card('finished').querySelector('b')!.textContent!.trim()).toBe('4');

    // A stage's name opens its review.
    (el.querySelector('[data-step="Assessment:relation:Registration to certification"] .tv-link') as HTMLButtonElement).click();
    await settle();
    const s = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage`);
    expect(s.request.params.get('stage')).toBe('Registration to certification');
    expect(s.request.params.get('stageKind')).toBe('relation');
    s.flush({ hideNames: false, stage: null });
    await settle();
  });

  it('reviews a stage with its histogram and TAT line, and ranks the agencies in the bands', async () => {
    await open(data({ insights: insights() }));
    tab('Stage review and agencies').click();
    await settle();
    http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage` && r.params.get('stage') === '8').flush(stage());
    await settle();
    const kpi = (k: string) => el.querySelector(`[data-kpi="${k}"] b`)!.textContent!.trim();
    expect([kpi('tat'), kpi('average'), kpi('longest'), kpi('within'), kpi('breaching'), kpi('running')]).toEqual(['7', '7.7', '10', '2', '5', '1']);
    const bins = [...el.querySelectorAll<HTMLElement>('[data-bin]')];
    expect(bins.length).toBe(10);
    expect(bins[5].querySelector('.sr-bin-bar span')!.classList).toContain('over');
    expect(bins[1].querySelector('.sr-bin-bar span')!.classList).not.toContain('over');
    expect(bins[9].querySelector('.sr-bin-label')!.textContent!.trim()).toBe('18+');
    expect((el.querySelector('.sr-tat') as HTMLElement).style.left).toBe('35%');   // 7 of 20 days
    expect(el.querySelector('[data-stage-agency="AGY1"]')!.textContent).toContain('Acme Agency');
    expect(el.querySelector('[data-kpi="breaching"]')!.classList).toContain('bad');
    expect(el.querySelector('[data-stand] .tv-keys')!.textContent).toContain('Breaching · 5');

    // Another stage.
    const pick = el.querySelector('.sr-pick') as HTMLSelectElement;
    pick.value = 'Handholding|status|1';
    pick.dispatchEvent(new Event('change'));
    await settle();
    http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage` && r.params.get('stageModule') === 'Handholding').flush({ hideNames: false, stage: null });
    await settle();

    // The ranking, its band chips and the Admin's limits.
    const ranking = el.querySelector('[data-agency-ranking]') as HTMLElement;
    expect([...ranking.querySelectorAll<HTMLElement>('tr[data-rank]')].map((r) => r.dataset['band'])).toEqual(['breaching', 'average', 'low-volume']);
    expect(ranking.textContent).toContain('Breaching: 50% or more');
    expect(ranking.textContent).toContain('fewer than 10 checks');
    (ranking.querySelector('[data-band="breaching"]') as HTMLButtonElement).click();
    await settle();
    expect([...ranking.querySelectorAll<HTMLElement>('tr[data-agency]')].map((r) => r.dataset['agency'])).toEqual(['AGY1']);
  });

  it('labels the agencies by rank when names are hidden and says the owner filter is for open cases', async () => {
    const hidden = insights({ agencies: insights().agencies.map((a) => ({ ...a, id: null, name: null })) });
    await open(data({ hideNames: true, insights: hidden }));
    const owner = el.querySelector('#td-owner') as HTMLSelectElement;
    owner.value = 'agency';
    owner.dispatchEvent(new Event('change'));
    await settle();
    dashboard().flush(data({ hideNames: true, insights: hidden }));
    await settle();
    expect(el.querySelector('[data-owner-note]')).toBeNull();   // the open cases view
    tab('Stage review and agencies').click();
    await settle();
    http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage`).flush({ hideNames: true, stage: null });
    await settle();
    expect(el.querySelector('[data-owner-note]')!.textContent).toContain('The owner filter applies to the open cases only');
    const names = [...el.querySelectorAll<HTMLElement>('tr[data-rank] td:nth-child(2)')].map((c) => c.textContent!.trim());
    expect(names).toEqual(['Agency 1', 'Agency 2', 'Agency 3']);
  });

  it('leaves blank filters out of the query', () => {
    expect(tatQuery({ module: 'Assessment', level: '', state: '9', owner: '', from: '', to: '' }, { kind: 'msme' })).toEqual({ module: 'Assessment', state: '9', kind: 'msme' });
  });
});
