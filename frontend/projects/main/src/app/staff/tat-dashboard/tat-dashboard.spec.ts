import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { EXPORT_XLSX_API } from '../table-export';
import { TatDashboardPage } from './tat-dashboard';
import { TAT_DASHBOARD_API, TatCasesResponse, TatDashboardResponse, tatQuery } from './tat-dashboard.api';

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
        { module: 'Assessment', status: '3', name: 'Desktop assessment', cases: 2, delayed: 2, averageDays: 10, tatDays: 5 },
        { module: 'Assessment', status: '1', name: 'Application submitted', cases: 3, delayed: 1, averageDays: 2, tatDays: null },
        { module: 'Incentives', status: 'WithAgency', name: 'With the agency', cases: 1, delayed: 1, averageDays: 20, tatDays: 7 },
      ],
      owners: [
        { type: 'assessor', cases: 2, delayed: 2, averageLateDays: 11.5 },
        { type: 'incentive-agency', cases: 1, delayed: 1, averageLateDays: 13 },
        { type: 'msme', cases: 1, delayed: 1, averageLateDays: 40 },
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
    // "Where cases get stuck": over the TAT in red, the TAT marked; a status without a TAT has no mark.
    const bar = (key: string) => el.querySelector(`[data-status="${key}"]`) as HTMLElement;
    expect(bar('Assessment:3').querySelector('.td-fill')!.classList).toContain('over');
    expect(bar('Assessment:3').querySelector('.td-mark')).not.toBeNull();
    expect(bar('Assessment:1').querySelector('.td-mark')).toBeNull();
    // Waiting on MSME apart, not among the owners.
    expect(el.querySelector('[data-owner="msme"]')).toBeNull();
    expect(el.querySelector('[data-msme] .td-big')!.textContent).toContain('1');
    // Named owners of the first type; the chips switch the type.
    expect(el.querySelector('[data-named="ASR1"]')!.textContent).toContain('Asha Rao');
    [...el.querySelectorAll<HTMLButtonElement>('.td-chip')].find((b) => b.textContent!.trim() === 'Incentive agency')!.click();
    await settle();
    expect(el.querySelector('[data-named="INC1"]')).not.toBeNull();
    expect(el.querySelector('[data-named="ASR1"]')).toBeNull();
    // Ageing and the trend.
    expect([...el.querySelectorAll('[data-age]')].map((b) => `${b.querySelector('.td-col-val')!.textContent!.trim()} ${b.querySelector('.td-col-label')!.textContent!.trim()}`))
      .toEqual(['1 1-7 days', '1 8-15 days', '1 16-30 days', '1 30+ days']);
    expect(el.querySelector('[data-month="2026-12"]')!.textContent).toContain('50%');
    expect((el.querySelector('[data-month="2026-11"]') as HTMLButtonElement).disabled).toBe(true);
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

  it('leaves blank filters out of the query', () => {
    expect(tatQuery({ module: 'Assessment', level: '', state: '9', owner: '', from: '', to: '' }, { kind: 'msme' })).toEqual({ module: 'Assessment', state: '9', kind: 'msme' });
  });
});
