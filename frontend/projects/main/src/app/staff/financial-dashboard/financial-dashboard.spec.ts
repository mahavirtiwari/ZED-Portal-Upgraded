import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { EXPORT_XLSX_API } from '../table-export';
import { FinancialDashboardPage } from './financial-dashboard';
import { FIN_DASHBOARD_API, FinCasesResponse, FinDashboardResponse, NO_FIN_FILTER, finAmount, finFitted, finQuery } from './financial-dashboard.api';

/** 2026-12-09 (approved Financial dashboard). */
describe('FinancialDashboardPage', () => {
  let fixture: ComponentFixture<FinancialDashboardPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const PANELS = ['card-total', 'card-subsidies', 'card-reimbursements', 'card-incentives', 'card-pending', 'chart-modules', 'chart-months', 'chart-states', 'chart-ageing'];
  const months = Array.from({ length: 12 }, (_, i) => {
    const d = new Date(2026, 3 + i, 1);
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
  });

  const data = (over: Partial<FinDashboardResponse> = {}): FinDashboardResponse => ({
    generatedAt: '2026-12-09T10:30:00',
    fy: '2026-27',
    period: null,
    measure: 'paid',
    unit: 'lakh',
    panels: PANELS,
    kinds: ['subsidy', 'reimbursement', 'incentive', 'payout'],
    summary: {
      cards: { total: 105000, subsidies: 35000, reimbursements: 40000, incentives: 30000, payouts: 0, pending: 250000, pendingCases: 1 },
      modules: [
        { key: 'fee-assessment', label: 'ZED Certification fee subsidy', kind: 'subsidy', amount: 15000, cases: 1, pending: 0 },
        { key: 'fee-handholding', label: 'Handholding fee subsidy', kind: 'subsidy', amount: 20000, cases: 1, pending: 0 },
        { key: 'fa', label: 'Financial Assistance reimbursements', kind: 'reimbursement', amount: 40000, cases: 1, pending: 0 },
        { key: 'tu', label: 'Technology upgradation (TU) reimbursements', kind: 'reimbursement', amount: 0, cases: 0, pending: 250000 },
        { key: 'scheme:PLANTUP', label: 'Plant upgrade', kind: 'incentive', amount: 30000, cases: 1, pending: 0 },
      ],
      columns: months.map((key) => ({ key, subsidy: key === '2026-05' ? 15000 : 0, reimbursement: key === '2026-08' ? 40000 : 0, incentive: 0, payout: 0 })),
      states: [
        { code: '9', name: 'UTTAR PRADESH', subsidy: 15000, reimbursement: 40000, incentive: 30000, payout: 0, total: 85000, cases: 3 },
        { code: '27', name: 'MAHARASHTRA', subsidy: 20000, reimbursement: 0, incentive: 0, payout: 0, total: 20000, cases: 1 },
      ],
      ageing: [{ band: '0-30', amount: 0, cases: 0 }, { band: '31-60', amount: 0, cases: 0 }, { band: '60+', amount: 250000, cases: 1 }],
    },
    options: {
      years: [{ code: '2026-27', name: '2026-27' }, { code: '2025-26', name: '2025-26' }],
      modules: [
        { key: 'fee-assessment', label: 'ZED Certification fee subsidy', kind: 'subsidy' },
        { key: 'fee-handholding', label: 'Handholding fee subsidy', kind: 'subsidy' },
        { key: 'fa', label: 'Financial Assistance reimbursements', kind: 'reimbursement' },
        { key: 'tu', label: 'Technology upgradation (TU) reimbursements', kind: 'reimbursement' },
        { key: 'scheme:PLANTUP', label: 'Plant upgrade', kind: 'incentive' },
      ],
      states: [{ code: '27', name: 'MAHARASHTRA' }, { code: '9', name: 'UTTAR PRADESH' }],
      districts: ['KANPUR'], levels: ['Bronze', 'Silver'], sizes: ['Micro'], genders: ['Female'], categories: ['General'], schemes: [{ code: 'PLANTUP', name: 'Plant upgrade' }],
    },
    scopeStates: null,
    unavailable: [],
    hideNames: false,
    tabs: ['certification', 'handholding', 'surveillance', 'incentives'],
    tab: 'all',
    ...over,
  });

  const cases = (): FinCasesResponse => ({
    rows: [
      { zedId: 'ZEDF2', unit: 'MH Unit', module: 'Technology upgradation (TU) reimbursements', kind: 'reimbursement', level: 'Silver', scheme: 'TU_DIRECT', state: 'MAHARASHTRA',
        district: 'PUNE', date: '2026-05-11T00:00:00', amount: 250000, sanctioned: 250000, paid: 0, status: 'Sanctioned, payout pending', party: null, milestone: null },
    ],
    total: 1, shown: 1, sum: 250000, hideNames: false,
  });

  const dashboard = () => http.expectOne((r) => r.url === FIN_DASHBOARD_API);

  async function open(response = data()) {
    await TestBed.configureTestingModule({ imports: [FinancialDashboardPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(FinancialDashboardPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    dashboard().flush(response);
    await settle();
  }

  afterEach(() => http.verify());

  it('shows the cards, the module bars, the months, the states and the pending ages in the Admin\'s unit', async () => {
    await open();
    const card = (k: string) => el.querySelector(`[data-card="${k}"] .fd-kpi-val`)!.textContent!.trim();
    expect([card('total'), card('subsidy'), card('reimbursement'), card('incentive'), card('pending')]).toEqual(['1.05', '0.35', '0.40', '0.30', '2.50']);
    expect(el.textContent).toContain('Amounts in Rs. lakh');
    expect(el.textContent).toContain('All India');
    // Module wise: its kind's colour, the amount at the end, the pending apart.
    const row = (k: string) => el.querySelector(`[data-module="${k}"]`) as HTMLElement;
    expect(row('fa').querySelector('.fd-bar')!.classList).toContain('k-reimbursement');
    expect(row('tu').querySelector('.fd-bar')).toBeNull();
    expect(row('tu').textContent).toContain('2.50');
    // The legend names the kinds switched on (no payouts).
    expect([...el.querySelectorAll('.fd-legend-top li')].map((li) => li.textContent!.trim())).toEqual(['Fee subsidies', 'Reimbursements', 'Incentives']);
    // Twelve months, April first.
    const cols = el.querySelectorAll('[data-month]');
    expect(cols.length).toBe(12);
    expect(cols[0].getAttribute('data-month')).toBe('2026-04');
    expect((el.querySelector('[data-month="2026-04"]') as HTMLButtonElement).disabled).toBe(true);
    expect(el.querySelector('[data-month="2026-08"] .fill.k-reimbursement')).not.toBeNull();
    // States: bars and the table (teal heads).
    expect(el.querySelector('[data-state="9"]')!.textContent).toContain('0.85');
    expect(el.querySelector('.fd-table')!.classList).toContain('table-zed');
    expect(el.querySelectorAll('[data-state-row]').length).toBe(2);
    expect(el.querySelector('[data-age="60+"] b')!.textContent).toBe('2.50');
    expect((el.querySelector('[data-age="0-30"]') as HTMLButtonElement).disabled).toBe(true);
  });

  it('keeps to the panels and kinds of the login and says what could not be read', async () => {
    await open(data({
      panels: ['card-total', 'chart-modules'], kinds: ['reimbursement', 'incentive'], scopeStates: ['UTTAR PRADESH'], unavailable: ['Handholding'],
      options: { ...data().options, modules: data().options.modules.filter((m) => m.kind !== 'subsidy') },
    }));
    expect(el.querySelector('[data-card="total"]')).not.toBeNull();
    expect(el.querySelector('[data-card="subsidy"]')).toBeNull();
    expect(el.querySelector('[data-card="pending"]')).toBeNull();
    expect(el.querySelector('[data-month]')).toBeNull();
    expect(el.querySelector('[data-age]')).toBeNull();
    expect(el.querySelector('[data-unavailable]')!.textContent).toContain('Handholding');
    expect(el.textContent).toContain('UTTAR PRADESH');
  });

  it('sends the filters and the amount type, and a quarter belongs to the year', async () => {
    await open();
    (el.querySelector('[data-measure="sanctioned"]') as HTMLButtonElement).click();
    await settle();
    let req = dashboard();
    expect(req.request.params.get('measure')).toBe('sanctioned');
    req.flush(data({ measure: 'sanctioned' }));
    await settle();
    const select = (id: string, value: string) => {
      const s = el.querySelector(`#${id}`) as HTMLSelectElement;
      s.value = value;
      s.dispatchEvent(new Event('change'));
    };
    select('fd-period', 'Q2');
    await settle();
    req = dashboard();
    expect(req.request.params.get('period')).toBe('Q2');
    req.flush(data());
    await settle();
    select('fd-fy', '2025-26');
    await settle();
    req = dashboard();
    expect(req.request.params.get('fy')).toBe('2025-26');
    expect(req.request.params.has('period')).toBe(false);
    req.flush(data({ fy: '2025-26' }));
    await settle();
    expect(finQuery({ ...NO_FIN_FILTER, state: '9' }, { kind: 'pending' })).toEqual({ state: '9', kind: 'pending' });
  });

  it('opens the cases of a figure in the side panel and exports them in rupees', async () => {
    await open();
    (el.querySelector('[data-card="pending"]') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne((r) => r.url === `${FIN_DASHBOARD_API}/cases`);
    expect(req.request.params.get('kind')).toBe('pending');
    req.flush(cases());
    await settle();
    const drawer = el.querySelector('[data-drawer="fin-cases"]') as HTMLElement;
    expect(drawer.querySelector('h3')!.textContent).toBe('Pending payouts');
    expect(drawer.querySelector('[data-zed="ZEDF2"]')!.textContent).toContain('2.50');
    expect(drawer.textContent).toContain('1 cases · Rs. 2.50 lakh');
    [...drawer.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Export to Excel')!.click();
    await settle();
    const post = http.expectOne(EXPORT_XLSX_API);
    const sheet = post.request.body.sheets[0];
    expect(sheet.rows[0]).toEqual(['ZEDF2', 'MH Unit', 'Technology upgradation (TU) reimbursements', 'Reimbursements', 'Silver', 'MAHARASHTRA', 'PUNE', '2026-05-11',
      250000, 250000, 0, 'Sanctioned, payout pending']);
    post.flush(new Blob());
    await settle();
  });

  // 2026-12-11 (approved design; the user: "Split the dashboard as per the roles and modules").
  it('shows the login module tabs, opens one and keeps the cases to it', async () => {
    await open();
    const tabs = [...el.querySelectorAll('[data-fin-tabs] [role="tab"]')] as HTMLButtonElement[];
    expect(tabs.map((b) => b.textContent!.trim())).toEqual(['All modules', 'Certification fees and subsidy', 'Handholding fees and subsidy', 'Surveillance', 'Incentives and schemes']);
    expect(tabs[0].getAttribute('aria-selected')).toBe('true');
    // A module filter of the tab left is dropped.
    const s = el.querySelector('#fd-module') as HTMLSelectElement;
    s.value = 'fa';
    s.dispatchEvent(new Event('change'));
    await settle();
    dashboard().flush(data());
    await settle();
    tabs[4].click();
    await settle();
    const req = dashboard();
    expect(req.request.params.get('tab')).toBe('incentives');
    expect(req.request.params.has('module')).toBe(false);
    req.flush(data({ tab: 'incentives', kinds: ['reimbursement', 'incentive'] }));
    await settle();
    expect(el.querySelector('#fd-tab-incentives')!.getAttribute('aria-selected')).toBe('true');
    (el.querySelector('[data-card="pending"]') as HTMLButtonElement).click();
    await settle();
    const casesReq = http.expectOne((r) => r.url === `${FIN_DASHBOARD_API}/cases`);
    expect(casesReq.request.params.get('tab')).toBe('incentives');
    casesReq.flush({ rows: [], total: 0, shown: 0, sum: 0, hideNames: false });
    await settle();
  });

  it('shows no tab bar to a login with one tab, its name in the title', async () => {
    await open(data({ tabs: ['handholding'], tab: 'handholding' }));
    expect(el.querySelector('[data-fin-tabs]')).toBeNull();
    expect(el.querySelector('h1')!.textContent).toContain('Financial Dashboard · Handholding fees and subsidy');
  });

  it('clears a chosen value the filters above it no longer list', () => {
    const options: FinDashboardResponse['options'] = {
      years: [], modules: [{ key: 'fee-handholding', label: 'Handholding fees', kind: 'subsidy' }], states: [{ code: '27', name: 'Maharashtra' }],
      districts: ['Pune'], levels: ['Silver'], sizes: ['Micro'], genders: [], categories: [], schemes: [],
    };
    expect(finFitted({ ...NO_FIN_FILTER, module: 'fee-handholding', state: '27', level: 'silver' }, options)).toBeNull();
    expect(finFitted({ ...NO_FIN_FILTER, module: 'fee-handholding', state: '9', district: 'Pune', level: 'Bronze', scheme: 'PLANTUP' }, options))
      .toEqual({ ...NO_FIN_FILTER, module: 'fee-handholding', state: '', district: 'Pune', level: '', scheme: '' });
  });

  it('formats the amounts in each unit', () => {
    expect(finAmount(105000, 'lakh')).toBe('1.05');
    expect(finAmount(25000000, 'crore')).toBe('2.50');
    expect(finAmount(1234567, 'rupees')).toBe('12,34,567');
    expect(finAmount(0, 'lakh')).toBe('0');
  });
});
