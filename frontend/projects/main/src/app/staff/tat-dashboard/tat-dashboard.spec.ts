import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { DASHBOARD_REACH_API, DashboardReach } from '../show-all-tick';
import { EXPORT_XLSX_API } from '../table-export';
import { TatDashboardPage } from './tat-dashboard';
import { TAT_DASHBOARD_API, TatCasesResponse, TatDashboardResponse, TatInsights, TatOrgCard, TatPersonRow, TatStageResponse, tatQuery } from './tat-dashboard.api';
import { quarterLabel } from './tat-concerns';

/** 2026-12-03 (approved TAT dashboard); 2026-12-15 (approved v3: five views, the journey, milestones, organisations and people). */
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
      // 2026-12-15 (v3): each module's journey, the handholding's milestones and the late cases.
      journey: [
        { module: 'Assessment', status: '1', name: 'Application submitted', order: 1, owner: 'msme', unitHeld: true,
          counts: [{ milestone: 0, cases: 3, within: 0, delayed: 1, averageDays: 2, averageLateDays: 40, tatDays: null }] },
        { module: 'Assessment', status: '3', name: 'Desktop assessment', order: 2, owner: 'assessor', unitHeld: false,
          counts: [{ milestone: 0, cases: 2, within: 0, delayed: 2, averageDays: 10, averageLateDays: 5, tatDays: 5 }] },
        { module: 'Handholding', status: '1', name: 'Milestone payment done', order: 1, owner: 'operation-admin', unitHeld: false,
          counts: [
            { milestone: 0, cases: 2, within: 1, delayed: 1, averageDays: 3, averageLateDays: 1, tatDays: 3 },
            { milestone: 1, cases: 1, within: 0, delayed: 1, averageDays: 4, averageLateDays: 1, tatDays: 3 },
            { milestone: 2, cases: 1, within: 1, delayed: 0, averageDays: 2, averageLateDays: null, tatDays: 3 },
            { milestone: 3, cases: 0, within: 0, delayed: 0, averageDays: null, averageLateDays: null, tatDays: 3 },
          ] },
        { module: 'Handholding', status: '9', name: 'Site visit', order: 2, owner: 'consultant', unitHeld: false,
          counts: [0, 1, 2, 3].map((milestone) => ({ milestone, cases: 0, within: 0, delayed: 0, averageDays: null, averageLateDays: null, tatDays: 15 })) },
      ],
      milestones: [
        { milestone: 1, open: 1, late: 1, within: 0, onTimePercent: 0, completed: 2, completedWithin: 1, openDays: 4, completedDays: 40, endTatDays: 45,
          openStages: [{ status: '1', name: 'Milestone payment done', order: 1, unitHeld: false, days: 4, tatDays: 3 }],
          completedStages: [{ status: '1', name: 'Milestone payment done', order: 1, unitHeld: false, days: 3, tatDays: 3 }, { status: '9', name: 'Site visit', order: 2, unitHeld: false, days: 20, tatDays: 15 }] },
        { milestone: 2, open: 1, late: 0, within: 1, onTimePercent: 100, completed: 0, completedWithin: 0, openDays: 2, completedDays: null, endTatDays: 45,
          openStages: [{ status: '1', name: 'Milestone payment done', order: 1, unitHeld: false, days: 2, tatDays: 3 }], completedStages: [] },
        { milestone: 3, open: 0, late: 0, within: 0, onTimePercent: null, completed: 0, completedWithin: 0, openDays: null, completedDays: null, endTatDays: 45,
          openStages: [], completedStages: [] },
      ],
      lateCases: [
        { zedId: 'ZED2', unit: 'Unit Two', module: 'Assessment', levelName: 'Silver', status: '3', statusName: 'Desktop assessment', ownerType: 'assessor',
          ownerName: 'Asha Rao', agencyName: 'Acme Agency', lateDays: 5, milestone: null },
      ],
      // 2026-12-25 (approved role dashboards): the holders of the open cases, and the steps finished per month.
      holders: [{ holder: 'desktop', cases: 2, late: 2 }, { holder: 'admin', cases: 2, late: 1 }, { holder: 'unit', cases: 3, late: 0 }],
      dueSoon: 1,
      stepMonths: [{ month: '2026-11', finished: 4, within: 2, late: 2 }, { month: '2026-12', finished: 5, within: 4, late: 1 }],
      openCases: [
        { zedId: 'ZED2', unit: 'Unit Two', module: 'Assessment', levelName: 'Silver', status: '3', statusName: 'Desktop assessment', ownerName: 'Asha Rao', days: 8.2, tatDays: 5, left: -3.2 },
        { zedId: 'ZED7', unit: 'Unit Seven', module: 'Assessment', levelName: 'Gold', status: '3', statusName: 'Desktop assessment', ownerName: 'Asha Rao', days: 1.5, tatDays: 5, left: 3.5 },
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

  /** user: the signed-in login; reach: what the server says of its "Show all" (asked for a Master Admin and an agency only). */
  async function open(response = data(), user?: { userId: string; roleId: number }, reach?: DashboardReach) {
    await TestBed.configureTestingModule({ imports: [TatDashboardPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
      ...(user ? [{ provide: AuthService, useValue: { currentUser: () => user } }] : [])] }).compileComponents();
    fixture = TestBed.createComponent(TatDashboardPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    if (reach) http.expectOne(DASHBOARD_REACH_API).flush(reach);
    dashboard().flush(response);
    await settle();
  }

  afterEach(() => http.verify());

  it('opens on the open cases: four figures, each module\'s journey and the late cases (v3, 2026-12-15)', async () => {
    await open();
    // The band: 7 open, 3 late, who has them; 80% of the month's steps in time against 50% last month.
    const hero = el.querySelector('[data-hero]') as HTMLElement;
    expect(hero.textContent).toContain('80%');
    expect(hero.querySelector('[data-hero-sentence]')!.textContent).toBe('4 of 5 steps finished in time this month');
    expect(hero.querySelector('[data-hero-chip]')!.textContent).toBe('30 points better than November');
    expect(hero.textContent).toContain('Who has the 7 open cases');
    expect([...hero.querySelectorAll<HTMLElement>('[data-holder]')].map((h) => [h.dataset['holder'], h.textContent!.trim()])).toEqual([['desktop', '2'], ['admin', '2'], ['unit', '3']]);
    expect(hero.querySelector('[data-fig="late"] b')!.textContent!.trim()).toBe('3');
    // Under it the other figures of the page: 25% on time, 3 with the unit.
    const fig = (k: string) => el.querySelector(`[data-open-strip] [data-fig="${k}"]`) as HTMLElement;
    expect(['percent', 'unit'].map((k) => fig(k).querySelector('b')!.textContent!.trim())).toEqual(['25%', '3']);
    expect(el.querySelector('[data-unavailable]')!.textContent).toContain('Surveillance');
    expect(el.textContent).toContain('UTTAR PRADESH');
    // The views, the late count on the first.
    expect([...el.querySelectorAll<HTMLElement>('[role="tab"]')].map((b) => b.dataset['view'])).toEqual(['open', 'steps', 'stage', 'people', 'concerns']);
    expect(tab('Open cases').querySelector('.td-badge')!.textContent).toBe('3 late');
    expect(tab('Agencies and assessors')).toBeTruthy();

    // The journey: the unit's stage dashed and not counted; a late stage tinted; the bar under its text, the TAT mark inside it.
    const stage = (m: string, s: string) => el.querySelector(`[data-journey="${m}"] [data-stage="${s}"]`) as HTMLButtonElement;
    expect(stage('Assessment', '1').classList).toContain('unit');
    expect(stage('Assessment', '1').textContent).toContain('Not counted against any team');
    expect(stage('Assessment', '3').classList).toContain('late');
    expect(stage('Assessment', '3').textContent).toContain('avg 10 of 5 days');
    expect(stage('Assessment', '3').querySelector('.meter')!.nextElementSibling!.classList).toContain('mbar');
    expect((stage('Assessment', '3').querySelector('.mbar em') as HTMLElement).style.left).toBe('50%');
    expect(stage('Handholding', '9').disabled).toBe(true);
    expect(stage('Handholding', '9').classList).toContain('empty');
    // The milestone switch on the handholding journey.
    expect(stage('Handholding', '1').querySelector('.cnt')!.textContent).toContain('2');
    [...el.querySelectorAll<HTMLButtonElement>('[data-ms-switch] button')].find((b) => b.textContent!.trim() === 'Milestone 2')!.click();
    await settle();
    expect(stage('Handholding', '1').querySelector('.cnt')!.textContent).toContain('1');
    expect(stage('Handholding', '1').classList).not.toContain('late');
    stage('Handholding', '1').click();
    await settle();
    const req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect([req.request.params.get('kind'), req.request.params.get('pickModule'), req.request.params.get('status'), req.request.params.get('milestone')])
      .toEqual(['open', 'Handholding', '1', '2']);
    req.flush(cases());
    await settle();
    expect(el.querySelector('[data-drawer="tat-cases"] h3')!.textContent).toBe('Milestone payment done · Milestone 2');
    (el.querySelector('[data-drawer="tat-cases"] .sd-x') as HTMLButtonElement).click();
    await settle();

    // Milestone-wise TAT: M1 late, M3 with no cases yet; completed mode.
    const ms = (n: number) => el.querySelector(`[data-milestones] [data-milestone="${n}"]`) as HTMLElement;
    expect(ms(1).textContent).toContain('1 late');
    expect(ms(3).classList).toContain('off');
    (el.querySelector('[data-ms-done]') as HTMLButtonElement).click();
    await settle();
    expect(ms(1).textContent).toContain('2');

    // Late cases, ageing and the trend.
    expect(el.querySelector('[data-late-case="ZED2"]')!.textContent).toContain('Asha Rao');
    expect(el.querySelectorAll('[data-age]').length).toBe(4);
    // Every column of the closed cases carries its number; the rest is in its name.
    const month = el.querySelector('[data-trend] [data-month="2026-12"]') as HTMLElement;
    expect(month.querySelector('b')!.textContent).toBe('2');
    expect(month.title).toContain('1 of 2 closed within TAT');
    expect(el.querySelector('[data-trend] [data-columns-empty]')).toBeNull();
    expect(el.querySelector('[data-step-months] [data-month="2026-11"] b')!.textContent).toBe('4');
  });

  it('opens the cases behind a number in the side panel and exports them to Excel', async () => {
    await open();
    (el.querySelector('[data-hero] [data-fig="late"]') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect(req.request.params.get('kind')).toBe('delayed');
    expect(req.request.params.has('pickModule')).toBe(false);
    req.flush(cases());
    await settle();
    const drawer = el.querySelector('[data-drawer="tat-cases"]') as HTMLElement;
    expect(drawer.querySelector('h3')!.textContent).toBe('Late cases');
    expect(drawer.querySelector('[data-zed="ZED2"]')!.textContent!.replace(/\s+/g, ' ')).toContain('Asha Rao (Assessor)');
    expect(drawer.querySelector('[data-zed="ZED2"] td.late')!.textContent).toBe('20');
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

  it('says so when no case closed in the 12 months', async () => {
    await open(data({ summary: { ...data().summary, trend: [{ month: '2026-12', closed: 0, within: 0, percent: null }] } }));
    expect(el.querySelector('[data-trend] [data-columns-empty]')!.textContent).toContain('No case with an end-to-end TAT closed in these 12 months');
  });

  it('sends the filters with every call; the milestone filter is the handholding\'s (2026-12-15)', async () => {
    await open();
    const select = (id: string, value: string) => {
      const s = el.querySelector(id) as HTMLSelectElement;
      s.value = value;
      s.dispatchEvent(new Event('change'));
    };
    // A milestone with every module shown picks the handholding.
    select('#td-milestone', '2');
    await settle();
    let req = dashboard();
    expect([req.request.params.get('milestone'), req.request.params.get('module')]).toEqual(['2', 'Handholding']);
    req.flush(data());
    await settle();
    // Another module clears it, and the milestone filter goes.
    select('#td-module', 'Incentives');
    await settle();
    req = dashboard();
    expect(req.request.params.get('module')).toBe('Incentives');
    expect(req.request.params.has('milestone')).toBe(false);
    req.flush(data());
    await settle();
    expect(el.querySelector('#td-milestone')).toBeNull();
    expect([...(el.querySelector('#td-level') as HTMLSelectElement).options].map((o) => o.textContent!.trim())).toEqual(['All', 'Solar Scheme']);
  });

  it('refreshes on demand and shows no names when they are hidden for the login', async () => {
    await open(data({ hideNames: true, scopeStates: null, insights: insights({ people: [] }) }));
    expect(el.textContent).toContain('Updated 3 Dec 2026');
    tab('Agencies and assessors').click();
    await settle();
    expect(el.querySelector('[data-hidden-names]')!.textContent).toContain('Names are hidden for your login');
    expect(el.querySelector('[data-person]')).toBeNull();
    [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Refresh')!.click();
    await settle();
    const req = dashboard();
    expect(req.request.params.get('fresh')).toBe('true');
    req.flush(data());
    await settle();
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
    organisations: [],
    people: [],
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

  const tab = (label: string) => [...el.querySelectorAll<HTMLButtonElement>('[role="tab"]')].find((b) => b.textContent!.trim().startsWith(label))!;

  const org = (id: string, lateNow: number): TatOrgCard => ({
    module: 'Handholding', id, name: `Gamma ${id}`, open: 3, lateNow, checks: 4, within: 3, breaching: 1, onTimePercent: 75, averageDays: 6, band: 'average',
    stages: [{ key: '9', name: 'Site visit', order: 2, owner: 'consultant', steps: 4, late: 1, averageDays: 6, tatDays: 5 }], people: ['Asha', 'Ravi'], peopleCount: 2,
  });
  const person = (id: string, lateNow: number): TatPersonRow => ({
    module: 'Handholding', type: 'consultant', id, name: `Consultant ${id}`, agencyId: 'CO1', agencyName: 'Gamma CO1', open: 2, lateNow, finished: 3, checks: 4,
    within: 3, onTimePercent: 75, milestones: lateNow ? [2, 0, 1] : [1, 1, 0], averageLateDays: lateNow ? 3 : null, band: 'average',
  });

  it('flags the areas of concern red, amber and green and opens a stage or a state from them', async () => {
    await open(data({ insights: insights() }));
    expect(el.querySelector('[data-concern]')).toBeNull();
    expect(tab('Areas of concern').querySelector('.td-badge')!.textContent).toBe('3');
    tab('Areas of concern').click();
    await settle();
    const rows = [...el.querySelectorAll<HTMLElement>('[data-concern]')];
    expect(rows.map((r) => r.dataset['concern'])).toEqual(['late-stage', 'agency-breach', 'trend', 'no-site', 'slow-state', 'pending-state']);
    // Tinted rows, no stripe.
    expect(['', '0px']).toContain(getComputedStyle(rows[0]).borderLeftWidth);
    const kpi = (k: string) => el.querySelector(`[data-concern-kpis] [data-kpi="${k}"]`)!.textContent!.replace(/\s+/g, ' ');
    expect(['red', 'amber', 'green'].map((k) => el.querySelector(`[data-concern-kpis] [data-kpi="${k}"] b`)!.textContent!.trim())).toEqual(['3', '2', '1']);
    expect(kpi('trend')).toContain('33.3%');
    expect(kpi('trend')).toContain('Last quarter 70%');
    expect(el.querySelector('[data-concern="late-stage"] .cmeter')!.textContent).toContain('66.7% late · limit 25%');
    expect((el.querySelector('[data-concern="late-stage"] .cmeter em') as HTMLElement).style.left).toBe('25%');
    (el.querySelector('[data-concerns] .seg button[data-tone="red"]') as HTMLButtonElement).click();
    await settle();
    expect([...el.querySelectorAll<HTMLElement>('[data-concern]')].map((r) => r.dataset['tone'])).toEqual(['red', 'red', 'red']);
    (el.querySelector('[data-concerns] .seg button') as HTMLButtonElement).click();
    await settle();
    const text = (kind: string) => el.querySelector(`[data-concern="${kind}"]`)!.textContent!.replace(/\s+/g, ' ');
    expect(text('late-stage')).toContain('Site assessment scheduled (Assessment): 4 of 6 finished late (66.7%)');
    expect(text('agency-breach')).toContain('Acme Agency (Assessment): 4 of 6 stage checks past the TAT (66.7%)');
    expect(text('trend')).toContain('Oct–Dec 2026 so far against Jul–Sep 2026');
    expect(quarterLabel('2026-01')).toBe('Jan–Mar 2026');

    // A state narrows the page.
    (el.querySelector('[data-concern="pending-state"] .cbtn') as HTMLButtonElement).click();
    await settle();
    const req = dashboard();
    expect(req.request.params.get('state')).toBe('27');
    req.flush(data({ insights: insights() }));
    await settle();
    expect(el.querySelector('[data-concern="pending-state"] .cbtn')).toBeNull();

    // A stage opens the stage review.
    (el.querySelector('[data-concern="late-stage"] .cbtn') as HTMLButtonElement).click();
    await settle();
    expect(tab('Stage review').getAttribute('aria-selected')).toBe('true');
    const s = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage`);
    expect([s.request.params.get('stageModule'), s.request.params.get('stageKind'), s.request.params.get('stage'), s.request.params.get('state')])
      .toEqual(['Assessment', 'status', '8', '27']);
    s.flush(stage());
    await settle();
  });

  it('lists the completed steps in journey order against their TAT, with a verdict and a bar', async () => {
    await open(data({ insights: insights() }));
    tab('Completed steps').click();
    await settle();
    const keys = () => [...el.querySelectorAll<HTMLElement>('[data-step]')].map((r) => r.dataset['step']);
    // The journey's stages first (finished or not), then the module's other statuses, then its relations.
    expect(keys()).toEqual(['Assessment:status:1', 'Assessment:status:3', 'Assessment:status:8', 'Assessment:status:9',
      'Assessment:relation:Registration to certification', 'Handholding:status:1', 'Handholding:status:9']);
    expect(el.querySelector('[data-step="Assessment:status:3"]')!.textContent).toContain('none finished yet');
    const row = el.querySelector('[data-step="Assessment:status:8"]') as HTMLElement;
    expect(row.querySelector('.pill')!.textContent!.trim()).toBe('Mostly late');
    expect(row.querySelector('.pill')!.classList).toContain('p-bad');
    expect(row.querySelector('.mbar > span')!.classList).toContain('over');
    expect(row.querySelector('.mbar em')).not.toBeNull();
    expect(el.querySelector('[data-step="Handholding:status:1"] .pill')!.textContent!.trim()).toBe('No TAT set');
    expect(el.querySelector('[data-step="Handholding:status:1"] .mbar em')).toBeNull();

    const card = (k: string) => el.querySelector(`[data-steps-kpis] [data-kpi="${k}"]`) as HTMLElement;
    expect(['finished', 'within', 'late'].map((k) => card(k).querySelector('b')!.textContent!.trim())).toEqual(['22', '65%', '7']);
    expect(card('slowest').textContent).toContain('Site assessment scheduled · TAT 7 days');

    // Relations only.
    [...el.querySelectorAll<HTMLButtonElement>('[data-steps] .seg button')].find((b) => b.textContent!.trim() === 'Relations')!.click();
    await settle();
    expect(keys()).toEqual(['Assessment:relation:Registration to certification']);
    expect(card('finished').querySelector('b')!.textContent!.trim()).toBe('4');

    // A stage's name opens its review.
    (el.querySelector('[data-step="Assessment:relation:Registration to certification"] .link') as HTMLButtonElement).click();
    await settle();
    const s = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage`);
    expect([s.request.params.get('stage'), s.request.params.get('stageKind')]).toEqual(['Registration to certification', 'relation']);
    s.flush({ hideNames: false, stage: null });
    await settle();
  });

  it('reviews a stage picked by its button: four figures, the histogram with the TAT line, the slowest agencies', async () => {
    await open(data({ insights: insights() }));
    tab('Stage review').click();
    await settle();
    http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage` && r.params.get('stage') === '8').flush(stage());
    await settle();
    expect(el.querySelector('[data-stage-review] select')).toBeNull();
    expect((el.querySelector('[data-stage="Assessment|status|8"]') as HTMLElement).classList).toContain('on');
    const kpi = (k: string) => el.querySelector(`[data-kpi="${k}"] b`)!.textContent!.trim();
    expect([kpi('average'), kpi('within'), kpi('breaching'), kpi('running')]).toEqual(['7.7 / 7 d', '2', '5', '1']);
    expect(el.querySelector('[data-kpi="breaching"]')!.classList).toContain('hot');
    const bins = [...el.querySelectorAll<HTMLElement>('[data-bin]')];
    expect(bins.length).toBe(10);
    expect(bins[5].querySelector('.sr-bin-bar span')!.classList).toContain('over');
    expect(bins[9].querySelector('.sr-bin-label')!.textContent!.trim()).toBe('18+');
    expect((el.querySelector('.sr-tat') as HTMLElement).style.left).toBe('35%');
    expect(el.querySelector('[data-stage-agency="AGY1"]')!.textContent).toContain('Acme Agency');
    (el.querySelector('[data-stage="Handholding|status|1"]') as HTMLButtonElement).click();
    await settle();
    http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/stage` && r.params.get('stageModule') === 'Handholding').flush({ hideNames: false, stage: null });
    await settle();
  });

  it('scores the organisations and their people, opens their cases and lists all in the side panel (v3, 2026-12-15)', async () => {
    const orgs = Array.from({ length: 8 }, (_, i) => org(`CO${i + 1}`, i === 3 ? 2 : 0));
    const people = Array.from({ length: 30 }, (_, i) => person(`C${i + 1}`, i < 4 ? 1 : 0));
    await open(data({ insights: insights({ organisations: orgs, people }) }));
    tab('Agencies and assessors').click();
    await settle();
    const fig = (k: string) => el.querySelector(`[data-people-strip] [data-fig="${k}"] b`)!.textContent!.trim();
    expect([fig('orgs'), fig('people'), fig('checks'), fig('attention')]).toEqual(['8', '30', '75%', '5']);
    // A table, the late one first; a row opens the scorecard in the side panel, and from there its cases.
    expect([...el.querySelectorAll<HTMLElement>('[data-org-row]')].map((x) => x.dataset['orgRow'])).toEqual(['CO4', 'CO1', 'CO2', 'CO3', 'CO5', 'CO6', 'CO7', 'CO8']);
    (el.querySelector('[data-org-row="CO4"]') as HTMLElement).click();
    await settle();
    const card = el.querySelector('[data-drawer="tat-org"] [data-org="CO4"]') as HTMLElement;
    expect(el.querySelector('[data-drawer="tat-org"] h3')!.textContent).toBe('Gamma CO4');
    expect(card.querySelector('[data-org-stage="9"] .mbar em')).not.toBeNull();
    expect(card.textContent).toContain('Asha, Ravi');
    (card.querySelector('[data-org-cases]') as HTMLButtonElement).click();
    await settle();
    let req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect([req.request.params.get('kind'), req.request.params.get('agency'), req.request.params.get('pickModule')]).toEqual(['open', 'CO4', 'Handholding']);
    req.flush(cases());
    await settle();
    (el.querySelector('[data-drawer="tat-cases"] .sd-x') as HTMLButtonElement).click();
    await settle();

    // People: 25 a page, the late filter, search, a row opens the person's cases.
    const rows = () => [...el.querySelectorAll<HTMLElement>('[data-person]')].map((r) => r.dataset['person']);
    expect(rows().length).toBe(25);
    expect(el.querySelector('[data-people] [data-pager]')!.textContent).toContain('1 to 25 of 30');
    (el.querySelector('[data-who="late"]') as HTMLButtonElement).click();
    await settle();
    expect(rows()).toEqual(['C1', 'C2', 'C3', 'C4']);
    expect(el.querySelector('[data-person="C1"]')!.textContent).toContain('M1 2, M3 1');
    const q = el.querySelector('[data-people-search]') as HTMLInputElement;
    q.value = 'c3';
    q.dispatchEvent(new Event('input'));
    await settle();
    expect(rows()).toEqual(['C3']);
    (el.querySelector('[data-person="C3"]') as HTMLElement).click();
    await settle();
    req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect([req.request.params.get('person'), req.request.params.get('pickModule')]).toEqual(['C3', 'Handholding']);
    req.flush(cases());
    await settle();
  });

  it('shows the assessment journey by phase, the non-conformance split, the level-wise TAT and the assessors\' roles (2026-12-15)', async () => {
    const c = (cases: number, within: number, delayed: number, withUnit = 0) =>
      [{ milestone: 0, cases, within, delayed, averageDays: 4, averageLateDays: delayed ? 2 : null, tatDays: 5, withUnit }];
    const base = data();
    const journey = [
      { module: 'Assessment', status: '1', name: 'Payment done, documents pending', order: 10, owner: 'msme', unitHeld: true, counts: c(4, 0, 0), phase: 'allotment', part: 'msme' },
      { module: 'Assessment', status: '1', name: 'Payment done, documents pending', order: 10, owner: 'operation-admin', unitHeld: false, counts: c(2, 1, 1), phase: 'allotment', part: 'operation-admin' },
      { module: 'Assessment', status: '1', name: 'Payment done, documents pending', order: 10, owner: 'agency', unitHeld: false, counts: c(0, 0, 0), phase: 'allotment', part: 'agency' },
      { module: 'Assessment', status: '3', name: 'Desktop in progress', order: 30, owner: 'assessor', unitHeld: false, counts: c(10, 9, 1), phase: 'desktop' },
      { module: 'Assessment', status: '4', name: 'Desktop non-conformance', order: 40, owner: 'assessor', unitHeld: false, counts: c(6, 1, 1, 4), phase: 'desktop', shared: true },
      { module: 'Assessment', status: '9', name: 'Site in progress', order: 90, owner: 'assessor', unitHeld: false, counts: c(1, 1, 0), phase: 'site' },
    ];
    const levels = [
      { level: 'BRONZE', name: 'Bronze', desktopOnly: true, open: 3, late: 0, within: 3, onTimePercent: 100, certified: 5, certifiedWithin: 4, openDays: 12, certifiedDays: 30,
        endTatDays: 45, openStages: [{ status: '3', name: 'Desktop in progress', order: 30, unitHeld: false, days: 6, tatDays: 5 }], certifiedStages: [] },
      { level: 'SILVER', name: 'Silver', desktopOnly: false, open: 7, late: 2, within: 5, onTimePercent: 71.4, certified: 2, certifiedWithin: 1, openDays: 50, certifiedDays: 96,
        endTatDays: 90, openStages: [{ status: '1', name: 'Payment done', order: 10, unitHeld: true, days: 8, tatDays: null }, { status: '9', name: 'Site in progress', order: 90, unitHeld: false, days: 12, tatDays: 10 }],
        certifiedStages: [{ status: '9', name: 'Site in progress', order: 90, unitHeld: false, days: 30, tatDays: 10 }] },
    ];
    const assessor = (id: string, role: 'desktop' | 'site' | 'both'): TatPersonRow => ({ ...person(id, 0), module: 'Assessment', type: 'assessor', milestones: [], role });
    await open(data({ summary: { ...base.summary, journey, levels, milestones: [] },
      insights: insights({ people: [assessor('DA1', 'desktop'), assessor('SA1', 'site'), assessor('AB1', 'both')] }) }));

    const j = el.querySelector('[data-journey="Assessment"]') as HTMLElement;
    expect([...j.querySelectorAll<HTMLElement>('[data-phase]')].map((p) => p.textContent!.trim()))
      .toEqual(['Application and allotment', 'Desktop assessment', 'Site assessment']);
    const parts = [...j.querySelectorAll<HTMLElement>('[data-stage="1"]')];
    expect(parts.map((b) => b.querySelector('.nm')!.textContent!.trim())).toEqual(['Payment done, documents pending', 'Agency to be allotted', 'Agency to accept']);
    expect(parts.map((b) => b.querySelector('.n')!.textContent!.trim())).toEqual(['Step 1', 'Step 2', 'Step 3']);
    expect(parts[0].classList).toContain('unit');
    // Tinted only with a quarter or more late: 1 of 2 yes, 1 of 10 no (its late count alone is red).
    expect(parts[1].classList).toContain('late');
    const desk = j.querySelector('[data-stage="3"]') as HTMLElement;
    expect(desk.classList).not.toContain('late');
    expect(desk.querySelector('.cnt small')!.classList).toContain('r');
    // The non-conformance: the unit's time and the assessor's review apart; judged on the review.
    const nc = j.querySelector('[data-stage="4"]') as HTMLElement;
    expect(nc.querySelector('.own')!.textContent!.trim()).toBe('Unit / Assessor');
    expect(nc.querySelector('[data-duo]')!.textContent!.replace(/\s+/g, ' ')).toContain('With the unit4');
    expect(nc.textContent).toContain('review avg 4 of 5 days');
    expect(nc.classList).toContain('late');   // 1 of the 2 in review
    // The unit's part of the non-conformance is not late: 4 + 4 with the unit.
    expect(el.querySelector('[data-open-strip] [data-fig="unit"] b')!.textContent!.trim()).toBe('8');

    // A part opens its owner's cases at the status.
    parts[1].click();
    await settle();
    let req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect([req.request.params.get('status'), req.request.params.get('ownerType')]).toEqual(['1', 'operation-admin']);
    req.flush(cases());
    await settle();
    (el.querySelector('[data-drawer="tat-cases"] .sd-x') as HTMLButtonElement).click();
    await settle();

    // Level-wise TAT.
    const lv = el.querySelector('[data-levels]') as HTMLElement;
    expect([...lv.querySelectorAll<HTMLElement>('[data-level]')].map((x) => x.dataset['level'])).toEqual(['BRONZE', 'SILVER']);
    const silver = lv.querySelector('[data-level="SILVER"]') as HTMLElement;
    expect(silver.textContent).toContain('Desktop + site');
    expect(lv.querySelector('[data-level="BRONZE"]')!.textContent).toContain('Desktop only');
    expect(silver.textContent).toContain('avg 50 of 90 days');
    expect(silver.querySelector('.p-bad')!.textContent).toContain('2 late');
    expect(silver.querySelectorAll('.stack > span').length).toBe(2);
    expect(silver.querySelector('.mbar em')).not.toBeNull();
    (lv.querySelector('[data-lv-done]') as HTMLButtonElement).click();
    await settle();
    expect(silver.textContent).toContain('avg 96 of 90 days');
    expect(silver.textContent).toContain('Slowest stage: Site in progress');
    silver.querySelector('button')!.click();
    await settle();
    req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect([req.request.params.get('pickModule'), req.request.params.get('pickLevel')]).toEqual(['Assessment', 'SILVER']);
    req.flush(cases());
    await settle();
    (el.querySelector('[data-drawer="tat-cases"] .sd-x') as HTMLButtonElement).click();
    await settle();

    // Assessors: their role, and the Desktop / Site switch (desktop + site counts in both).
    tab('Agencies and assessors').click();
    await settle();
    const roles = () => [...el.querySelectorAll<HTMLElement>('[data-person-role]')].map((r) => r.dataset['personRole']);
    expect(roles()).toEqual(['desktop', 'site', 'both']);
    expect(el.querySelector('[data-role="site"]')!.textContent!.trim()).toBe('Site 2');
    (el.querySelector('[data-role="site"]') as HTMLButtonElement).click();
    await settle();
    expect(roles()).toEqual(['site', 'both']);
  });

  // ------------------------------------------------------------------ 2026-12-25 (approved role dashboards)

  it('shows an assessor its own steps and cases only: no people view, no owner filter, no tick', async () => {
    const d = data({ view: 'person', insights: insights({ people: [] }) });
    d.summary.holders = [{ holder: 'desktop', cases: 2, late: 1 }];
    d.summary.journey = d.summary.journey!.filter((x) => x.module === 'Assessment' && x.status === '3');
    await open(d, { userId: 'DA1', roleId: 3 });
    expect(el.querySelector('h1')!.textContent).toContain('My TAT');
    expect(el.textContent).toContain('Your own steps on your own cases');
    expect([...el.querySelectorAll<HTMLElement>('[role="tab"]')].map((b) => b.dataset['view'])).toEqual(['open', 'steps', 'stage', 'concerns']);
    expect(el.querySelector('#td-owner')).toBeNull();
    expect(el.querySelector('[data-show-all]')).toBeNull();
    expect(el.querySelector('[data-orgs], [data-people]')).toBeNull();
    const fig = (k: string) => el.querySelector(`[data-hero] [data-fig="${k}"] b`)!.textContent!.trim();
    expect(['open', 'due', 'late'].map(fig)).toEqual(['2', '1', '1']);
    // One box a day: 5 used and 4 over the TAT; 2 used of 5.
    const boxes = (id: string) => [...el.querySelectorAll<HTMLElement>(`[data-case="${id}"] .days i`)].map((b) => (b.classList.contains('over') ? 'over' : b.classList.contains('use') ? 'use' : 'left'));
    expect(boxes('ZED2')).toEqual(['use', 'use', 'use', 'use', 'use', 'over', 'over', 'over', 'over']);
    expect(boxes('ZED7')).toEqual(['use', 'use', 'left', 'left', 'left']);
    expect(el.querySelector('[data-case="ZED2"] .left')!.textContent).toBe('4 days late');
    (el.querySelector('[data-hero] [data-fig="due"]') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect(req.request.params.get('kind')).toBe('due');
    req.flush(cases());
    await settle();
  });

  it('shows an agency its people, and every step of its cases only when the Admin allowed "Show all steps" and it is ticked', async () => {
    const people = [person('A1', 1), person('A2', 0)];
    const d = data({ view: 'agency', insights: insights({ organisations: [org('AGY1', 1)], people }) });
    await open(d, { userId: 'AGY1', roleId: 2 }, { kind: 'steps', canShowAll: true, ownAgencies: 0, notLinked: 0 });
    expect(tab('Our assessors')).toBeTruthy();
    expect([...el.querySelectorAll<HTMLElement>('[data-person]')].map((x) => x.dataset['person'])).toEqual(['A1', 'A2']);
    expect(el.querySelector('[data-org-row]')).toBeNull();
    const tick = el.querySelector('[data-show-all]') as HTMLElement;
    expect(tick.textContent!.trim()).toBe('Show all steps');
    (tick.querySelector('input') as HTMLInputElement).click();
    await settle();
    const req = dashboard();
    expect(req.request.params.get('all')).toBe('true');
    req.flush({ ...d, showingAll: true });
    await settle();
    expect(el.textContent).toContain('Every step of your own cases');
    // The cases behind a number are asked with the same tick.
    (el.querySelector('[data-hero] [data-fig="late"]') as HTMLButtonElement).click();
    await settle();
    const list = http.expectOne((r) => r.url === `${TAT_DASHBOARD_API}/cases`);
    expect(list.request.params.get('all')).toBe('true');
    list.flush(cases());
    await settle();
  });

  it('shows a Master Admin its own agencies and says how many are not linked; no tick until the Admin allows it', async () => {
    await open(data({ view: 'admin', insights: insights() }), { userId: 'MA1', roleId: 7 }, { kind: 'agencies', canShowAll: false, ownAgencies: 3, notLinked: 2 });
    expect(el.querySelector('[data-show-all]')).toBeNull();
    expect(el.textContent).toContain('The agencies you created');
    expect(el.querySelector('[data-own-note]')!.textContent).toBe('These are the agencies you created. 2 others were created by another login.');
  });

  it('pages and searches 132 agencies (2026-12-25)', async () => {
    const many = Array.from({ length: 132 }, (_, i) => org(`AG${String(i + 1).padStart(3, '0')}`, i === 131 ? 3 : 0));
    await open(data({ view: 'admin', insights: insights({ organisations: many }) }));
    const rows = () => [...el.querySelectorAll<HTMLElement>('[data-org-row]')].map((r) => r.dataset['orgRow']);
    expect(rows().length).toBe(8);
    expect(rows()[0]).toBe('AG132');
    expect(el.querySelector('[data-orgs] [data-pager]')!.textContent).toContain('1 to 8 of 132');
    (el.querySelector('[data-orgs] [data-next]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('[data-orgs] [data-pager]')!.textContent).toContain('9 to 16 of 132');
    const q = el.querySelector('[data-org-search]') as HTMLInputElement;
    q.value = 'ag077';
    q.dispatchEvent(new Event('input'));
    await settle();
    expect(rows()).toEqual(['AG077']);
  });

  it('leaves blank filters out of the query', () => {
    expect(tatQuery({ module: 'Assessment', level: '', milestone: '', state: '9', owner: '', from: '', to: '' }, { kind: 'msme' }))
      .toEqual({ module: 'Assessment', state: '9', kind: 'msme' });
    expect(tatQuery({ module: '', level: '', milestone: '2', state: '', owner: '', from: '', to: '' }, { kind: 'open', person: 'C1' }))
      .toEqual({ milestone: '2', kind: 'open', person: 'C1' });
  });
});
