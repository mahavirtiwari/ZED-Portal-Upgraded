import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { EXPORT_XLSX_API } from '../table-export';
import { MisDashboardPage } from './mis-dashboard';
import { MisReportPage, MIS_PRINT } from './mis-report';
import { MIS_DASHBOARD_API, MIS_MEETINGS_API, MisDashboardResponse, MisScoreRow, misAmount, misFilterOf, misQuery, misYearOf, ragLimitsText, ragText, trendBars } from './mis.api';

/** 2026-12-03 (approved MIS module): the dashboard and its printable report. */
describe('MIS dashboard', () => {
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const row = (over: Partial<MisScoreRow>): MisScoreRow => ({
    indicatorId: 1, code: 'REG', name: 'Registrations', goalId: 1, goalName: 'Grow the base', kind: 'System', unit: 'Count', measure: 'registrations',
    targetScope: 'State', ownerId: 5, ownerName: 'Asha Rao', greenAt: 100, amberAt: 80, target: 1000, achieved: 1100, percent: 110, rag: 'green',
    trend: [{ month: '2026-04-01T00:00:00', achieved: 500, frozen: true }, { month: '2026-05-01T00:00:00', achieved: 600, frozen: false }, { month: '2026-06-01T00:00:00', achieved: null, frozen: false }],
    projected: 1500, projectedPercent: 150, projectedRag: 'green', frozen: false, unavailable: false, ...over,
  });

  const data = (over: Partial<MisDashboardResponse> = {}): MisDashboardResponse => ({
    generatedAt: '2026-12-03T10:30:00',
    period: { type: 'Year', fyStart: 2026, no: 0, label: 'FY 2026-27', from: '2026-04-01T00:00:00', to: '2027-04-01T00:00:00', months: ['2026-04-01T00:00:00', '2026-05-01T00:00:00', '2026-06-01T00:00:00'] },
    rows: [
      row({}),
      row({ indicatorId: 2, code: 'FEES', name: 'Fees', unit: 'INR', target: 200000, achieved: 150000, percent: 75, rag: 'red', projected: 160000, projectedPercent: 80, projectedRag: 'amber', ownerName: null }),
      row({ indicatorId: 3, code: 'EVENTS', name: 'Awareness events', goalId: 2, goalName: 'Reach', kind: 'Owner', unit: 'Count', target: null, achieved: 4, percent: null, rag: null, projected: 8, projectedRag: null, projectedPercent: null, targetScope: 'National' }),
    ],
    heat: {
      states: [{ code: '9', name: 'UTTAR PRADESH' }, { code: '27', name: 'MAHARASHTRA' }],
      indicators: [
        { indicatorId: 1, code: 'REG', name: 'Registrations', unit: 'Count', targetScope: 'State', goalId: 1 },
        { indicatorId: 3, code: 'EVENTS', name: 'Awareness events', unit: 'Count', targetScope: 'National', goalId: 2 },
      ],
      cells: [
        { indicatorId: 1, stateCode: '9', achieved: 90, target: 100, percent: 90, rag: 'amber' },
        { indicatorId: 1, stateCode: '27', achieved: 12, target: null, percent: null, rag: null },
        { indicatorId: 3, stateCode: '9', achieved: null, target: null, percent: null, rag: null },
      ],
    },
    notes: [{ noteId: 7, indicatorId: 2, monthStart: '2026-11-01T00:00:00', note: 'Slow month', action: 'Camps in Pune', enteredBy: 'ADMIN1', enteredByName: 'Admin', onBehalf: true, enteredOn: '2026-12-01T10:00:00' }],
    options: { fys: [2024, 2025, 2026, 2027], currentFy: 2026, goals: [{ code: '1', name: 'Grow the base' }], owners: [{ code: '5', name: 'Asha Rao' }], states: [{ code: '9', name: 'UTTAR PRADESH' }] },
    scopeStates: null, unavailable: [], frozenMonths: ['2026-04-01T00:00:00'], canEdit: true, isAdmin: true,
    ...over,
  });

  const dashboard = () => http.expectOne((r) => r.url === MIS_DASHBOARD_API);

  describe('the page', () => {
    let fixture: ComponentFixture<MisDashboardPage>;

    async function open(response = data()) {
      await TestBed.configureTestingModule({ imports: [MisDashboardPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
      fixture = TestBed.createComponent(MisDashboardPage);
      http = TestBed.inject(HttpTestingController);
      el = fixture.nativeElement;
      await settle(fixture);
      dashboard().flush(response);
      await settle(fixture);
    }

    afterEach(() => http.verify());

    it('shows the tiles, the scorecard by goal with RAG and projection, the heat-map and the latest notes', async () => {
      await open();
      expect(el.querySelector('[data-tile="green"]')!.textContent).toContain('1');
      expect(el.querySelector('[data-tile="red"]')!.textContent).toContain('1');
      expect(el.querySelector('[data-tile="none"]')!.textContent).toContain('1');
      expect([...el.querySelectorAll('tr.goal .gn')].map((r) => r.textContent!.trim())).toEqual(['Grow the base', 'Reach']);
      const reg = el.querySelector('[data-indicator="REG"]') as HTMLElement;
      expect(reg.textContent).toContain('1,100');
      expect(reg.textContent).toContain('110%');
      expect(reg.querySelector('.chip.green')!.textContent).toContain('On track');
      expect(reg.querySelectorAll('.spark .bar').length).toBe(3);
      expect(reg.querySelector('.spark .bar.frozen')).not.toBeNull();
      const fees = el.querySelector('[data-indicator="FEES"]') as HTMLElement;
      expect(fees.textContent).toContain('₹ 1,50,000');
      expect(fees.querySelector('.chip.red')!.textContent).toContain('Behind');
      expect(fees.querySelector('.chip.amber')!.textContent).toContain('Watch');
      expect(el.querySelector('[data-indicator="EVENTS"] .chip.none')!.textContent).toContain('No target');
      // Heat-map: % where the state has a target, else the figure; the indicator without any figure is left out.
      expect(el.querySelector('[data-state="9"] td.amber')!.textContent).toContain('90%');
      expect(el.querySelector('[data-state="27"]')!.textContent).toContain('12');
      expect([...el.querySelectorAll('.hm-table thead th')].map((h) => h.textContent!.trim())).toEqual(['State', 'Registrations']);
      expect(el.querySelector('[data-note="FEES"]')!.textContent).toContain('Camps in Pune');
      expect(el.querySelector('[data-note="FEES"]')!.textContent).toContain('for the owner');
      expect(el.textContent).toContain('All India');
    });

    it('shows a Master Admin its own part: achieved figures, no target, percent or status (2026-12-25)', async () => {
      const own = data({ part: true });
      own.rows = own.rows.map((r) => ({ ...r, target: null, percent: null, rag: null, projectedRag: null, projectedPercent: null }));
      await open(own);
      expect(el.querySelector('[data-part]')!.textContent).toContain('Achieved figures of your own part');
      expect(el.querySelector('[data-tile]')).toBeNull();
      expect([...el.querySelectorAll('.md-table thead th')].map((h) => h.textContent!.trim())).toEqual(['Indicator', 'Owner', 'Achieved', 'Trend', 'Projected', 'Notes']);
      expect(el.querySelector('[data-indicator="REG"]')!.querySelectorAll('td').length).toBe(6);
      expect(el.querySelector('[data-indicator="REG"]')!.textContent).toContain('1,100');
      expect(el.textContent).not.toContain('No target');
      expect(el.textContent).not.toContain('All India');
      expect(el.textContent).toContain('your own part');
    });

    it('counts under "No target" only the indicators without one (2026-12-24)', async () => {
      const d = data();
      d.rows.push({ ...d.rows[0], indicatorId: 9, code: 'NEW', name: 'New', target: 50, achieved: null, percent: null, rag: null, projectedRag: null });
      await open(d);
      expect(el.querySelector('[data-tile="none"]')!.textContent).toContain('1');
      expect(el.querySelector('[data-tile="none"]')!.textContent).not.toContain('2');
    });

    it('sends the period and filters, and opens an indicator\'s notes in the right panel', async () => {
      await open();
      (el.querySelector('[data-type="Quarter"]') as HTMLButtonElement).click();
      await settle(fixture);
      const req = dashboard();
      expect(req.request.params.get('type')).toBe('Quarter');
      expect(req.request.params.get('fy')).toBe('2026');
      expect(Number(req.request.params.get('no'))).toBeGreaterThan(0);
      req.flush(data());
      await settle(fixture);

      const state = el.querySelector('#md-state') as HTMLSelectElement;
      state.value = '9';
      state.dispatchEvent(new Event('change'));
      await settle(fixture);
      const byState = dashboard();
      expect(byState.request.params.get('state')).toBe('9');
      byState.flush(data({ scopeStates: ['UTTAR PRADESH'] }));
      await settle(fixture);

      (el.querySelector('[data-indicator="FEES"] .md-link') as HTMLButtonElement).click();
      await settle(fixture);
      const notes = http.expectOne((r) => r.url === `${MIS_DASHBOARD_API}/notes/2`);
      expect(notes.request.params.get('type')).toBe('Quarter');
      notes.flush({ indicatorId: 2, name: 'Fees', notes: [{ noteId: 7, indicatorId: 2, monthStart: '2026-11-01T00:00:00', note: 'Slow month', action: null, enteredBy: 'OWN1', enteredByName: null, onBehalf: false, enteredOn: '2026-12-01T10:00:00' }] });
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-notes"]') as HTMLElement;
      expect(drawer.querySelector('h3')!.textContent).toBe('Fees');
      expect(drawer.querySelector('[data-month="2026-11"]')!.textContent).toContain('by OWN1');
    });

    it('exports the scorecard, the states and the notes to Excel, and refreshes on demand', async () => {
      await open();
      [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Export to Excel')!.click();
      await settle(fixture);
      const post = http.expectOne(EXPORT_XLSX_API);
      const [score, heat, notes] = post.request.body.sheets;
      expect(score.columns.slice(0, 8)).toEqual(['Goal', 'Indicator', 'Owner', 'Unit', 'Target', 'Achieved', '%', 'RAG']);
      expect(score.columns.slice(-4)).toEqual(['Apr 2026', 'May 2026', 'Jun 2026', 'Better when']);
      expect(score.rows[0].slice(0, 8)).toEqual(['Grow the base', 'Registrations', 'Asha Rao', 'Number', 1000, 1100, 110, 'On track']);
      expect(heat.rows[0]).toEqual(['UTTAR PRADESH', '90%']);
      expect(notes.rows[0][0]).toBe('Fees');
      post.flush(new Blob());
      await settle(fixture);
      [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Refresh')!.click();
      await settle(fixture);
      const req = dashboard();
      expect(req.request.params.get('fresh')).toBe('true');
      req.flush(data());
      await settle(fixture);
    });

    it('heat map: an indicator picker, states with no activity hidden until switched on, the ramp for figures without a target', async () => {
      const states = [{ code: '9', name: 'UTTAR PRADESH' }, { code: '27', name: 'MAHARASHTRA' }, { code: '33', name: 'TAMIL NADU' }];
      await open(data({ heat: { ...data().heat, states } }));
      expect(el.querySelector('[data-state="33"]')).toBeNull();
      expect(el.textContent).toContain('1 states with no activity are hidden.');
      expect(el.querySelector('[data-state="27"] td.s5')!.textContent).toContain('12');   // the most of its states without a target
      (el.querySelector('[data-heat-hide]') as HTMLInputElement).click();
      await settle(fixture);
      expect(el.querySelector('[data-state="33"]')).not.toBeNull();
      const picker = el.querySelector('[data-heat-picker]') as HTMLElement;
      expect(picker.textContent).toContain('Indicators: 1 of 8');
      (picker.querySelector('input[type="checkbox"]') as HTMLInputElement).click();
      await settle(fixture);
      expect(el.querySelector('.hm-table')).toBeNull();
    });

    it('a lower-is-better row says so, and its open action items open in the right panel', async () => {
      const open1 = {
        item: { actionId: 21, meetingId: 1, sortOrder: 1, agenda: 'NC backlog', action: 'Close the old NCs', deadline: '2026-11-30T00:00:00', atr: null, status: 'Open' as const,
          overdue: true, closedOn: null, atrBy: null, atrByName: null, atrOn: null, owners: [{ ownerId: 5, name: 'Asha Rao' }], indicatorId: 2 },
        meetingDate: '2026-11-20T00:00:00', meetingTitle: 'November review',
      };
      await open(data({
        rows: [data().rows[0], { ...data().rows[1], direction: 'Lower', rag: 'green' }],
        openActions: [open1, { ...open1, item: { ...open1.item, actionId: 22, overdue: false, deadline: null } }],
      }));
      const fees = el.querySelector('[data-indicator="FEES"]') as HTMLElement;
      expect(fees.textContent).toContain('Lower is better');
      expect(el.querySelector('[data-open-actions="REG"]')).toBeNull();
      const link = el.querySelector('[data-open-actions="FEES"]') as HTMLButtonElement;
      expect(link.textContent).toContain('2 open actions');
      link.click();
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-open-actions"]') as HTMLElement;
      expect(drawer.querySelector('h3')!.textContent).toBe('Fees');
      expect(drawer.querySelector('[data-action="21"]')!.textContent).toContain('Overdue');
      expect(drawer.querySelector('[data-action="21"]')!.textContent).toContain('November review');
    });

    it('keeps Download PDF, Excel and Refresh on the other tabs, acting on that tab', async () => {
      await open();
      (el.querySelector('[data-tab="mom"]') as HTMLButtonElement).click();
      await settle(fixture);
      http.expectOne(MIS_MEETINGS_API).flush({ meetings: [], owners: [], canEdit: true, today: '2026-12-05T00:00:00' });
      await settle(fixture);
      expect(el.querySelector('[data-head="pdf"]')!.getAttribute('href')).toContain('view=mom');
      (el.querySelector('[data-head="refresh"]') as HTMLButtonElement).click();
      await settle(fixture);
      http.expectOne(MIS_MEETINGS_API).flush({ meetings: [], owners: [], canEdit: true, today: '2026-12-05T00:00:00' });
      await settle(fixture);
      (el.querySelector('[data-head="excel"]') as HTMLButtonElement).click();
      await settle(fixture);
      const post = http.expectOne(EXPORT_XLSX_API);
      expect(post.request.body.sheets[0].name).toBe('MoM ATR');
      post.flush(new Blob());
      await settle(fixture);
    });

    it('says which measures could not be counted', async () => {
      await open(data({ unavailable: ['handholding-enrolments'], canEdit: false }));
      expect(el.querySelector('[data-unavailable]')!.textContent).toContain('handholding-enrolments');
      expect([...el.querySelectorAll('a')].some((a) => a.textContent!.trim() === 'Targets')).toBe(false);
    });
  });

  describe('the printable report', () => {
    it('reads the dashboard with the address\'s filters and opens the print dialog to save a PDF', async () => {
      const print = vi.fn();
      await TestBed.configureTestingModule({
        imports: [MisReportPage],
        providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: MIS_PRINT, useValue: print },
          { provide: ActivatedRoute, useValue: { snapshot: { queryParams: { type: 'Month', fy: '2026', no: '8', state: '9' } } } }],
      }).compileComponents();
      const fixture = TestBed.createComponent(MisReportPage);
      http = TestBed.inject(HttpTestingController);
      el = fixture.nativeElement;
      await settle(fixture);
      const req = dashboard();
      expect(req.request.params.get('type')).toBe('Month');
      expect(req.request.params.get('no')).toBe('8');
      expect(req.request.params.get('state')).toBe('9');
      req.flush(data({ scopeStates: ['UTTAR PRADESH'] }));
      await settle(fixture);
      expect(el.querySelector('h1')!.textContent).toContain('FY 2026-27');
      expect(el.querySelector('[data-indicator="REG"]')!.textContent).toContain('On track');
      expect(el.textContent).toContain('UTTAR PRADESH');
      expect(el.textContent).toContain('Camps in Pune');
      [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Download PDF')!.click();
      expect(print).toHaveBeenCalledTimes(1);
      http.verify();
    });
  });

  it('builds the query, reads it back and formats the figures', () => {
    expect(misQuery({ type: 'Year', fy: 2026, no: 3, state: '', goal: '2', owner: '' })).toEqual({ type: 'Year', fy: '2026', goal: '2' });
    expect(misFilterOf({ type: 'Quarter', fy: '2025', no: '2' })).toEqual({ type: 'Quarter', fy: 2025, no: 2, state: '', goal: '', owner: '' });
    expect(misFilterOf({ type: 'Bad' }).type).toBe('Year');
    expect(misAmount(1234567.5, 'INR')).toBe('₹ 12,34,567.5');
    expect(misAmount(null, 'Count')).toBe('–');
    expect(misAmount(85.5, 'Percent')).toBe('85.5%');
    expect(misAmount(42, 'Days')).toBe('42 days');
    expect(misAmount(4.25, 'Rating')).toBe('4.25 / 5');
    expect(misYearOf('Sum', [10, 20, 30, 40])).toBe(100);
    expect(misYearOf('Ratio', [80, 85, 90, 95])).toBe(87.5);
    expect(misYearOf('Latest', [50, 40, 35, 30])).toBe(30);
    expect(ragLimitsText(100, 120, 'Lower')).toBe('Green up to 100% · amber up to 120%');
    expect(ragLimitsText(100, 80, 'Higher')).toBe('Green from 100% · amber from 80%');
    expect([ragText(null), ragText(null, 60), ragText('green', 60)]).toEqual(['No target', 'No figure yet', 'On track']);
    expect(trendBars([{ month: '2026-04-01', achieved: 0, frozen: false }, { month: '2026-05-01', achieved: 10, frozen: true }]).map((b) => b.height)).toEqual([6, 100]);
  });
});
