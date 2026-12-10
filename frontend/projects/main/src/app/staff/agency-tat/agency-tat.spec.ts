import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AgencyTatPage, AgencyTatResponse } from './agency-tat';
import { STAFF_SYSTEM } from '../staff-menu';

describe('AgencyTatPage (2026-12-05)', () => {
  let fixture: ComponentFixture<AgencyTatPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const response: AgencyTatResponse = {
    generatedAt: '2026-12-05T10:00:00', dueSoonDays: 2, total: 2,
    counts: { open: 3, late: 1, dueSoon: 1, within: 0, noTat: 0, unit: 1 },
    rows: [
      { zedId: 'ZEDM1', unit: 'Acme Unit', state: 'UTTAR PRADESH', level: 'Silver', levelName: 'Silver', status: '3', statusName: 'Desktop assessment in progress',
        ownerType: 'assessor', ownerName: 'A Assessor', days: 12, tatDays: 5, lateDays: 7, band: 'late', ncCount: 0, desktopAssessor: 'A Assessor', siteAssessor: null },
      { zedId: 'ZEDM2', unit: null, state: null, level: 'Silver', levelName: 'Silver', status: '14', statusName: 'NC raised',
        ownerType: 'msme', ownerName: null, days: 3, tatDays: 30, lateDays: -27, band: 'unit', ncCount: 1, desktopAssessor: null, siteAssessor: 'B Assessor' },
    ],
  };

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AgencyTatPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(AgencyTatPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/agency-tat');
    expect(req.request.params.has('band')).toBe(false);
    req.flush(response);
    await settle();
  });

  afterEach(() => http.verify());

  it('shows the counts and the cases most late first with who holds them', () => {
    // No milestone filter off the Consultancy portal.
    expect(el.querySelector('#atMilestone')).toBeNull();
    expect(el.querySelector('.lc')!.textContent).toContain('Past TAT');
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[0].getAttribute('data-band')).toBe('late');
    expect(rows[0].textContent).toContain('7 days past TAT');
    expect(rows[0].textContent).toContain('A Assessor');
    expect(rows[1].textContent).toContain('Waiting on unit');
    expect(rows[1].textContent).toContain('Unit (MSME)');
  });

  it('filters by a count and refreshes the kept figures', async () => {
    const late = [...el.querySelectorAll<HTMLButtonElement>('.lc-btn')].find((b) => b.textContent!.includes('Past TAT'))!;
    late.click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/agency-tat');
    expect(req.request.params.get('band')).toBe('late');
    req.flush({ ...response, rows: [response.rows[0]], total: 1 });
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);

    (el.querySelector('zed-page-head .refresh-link') as HTMLButtonElement).click();
    await settle();
    const again = http.expectOne((r) => r.url === '/api/staff/agency-tat');
    expect(again.request.params.get('fresh')).toBe('true');
    expect(again.request.params.get('band')).toBe('late');
    again.flush(response);
    await settle();
  });
});

describe('AgencyTatPage on Consultancy (2026-12-06)', () => {
  it("shows the consultant organisation's milestones with the milestone, not the NC rounds", async () => {
    await TestBed.configureTestingModule({
      imports: [AgencyTatPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: STAFF_SYSTEM, useValue: 'consultancy' }],
    }).compileComponents();
    const fixture = TestBed.createComponent(AgencyTatPage);
    const http = TestBed.inject(HttpTestingController);
    const el: HTMLElement = fixture.nativeElement;
    const settle = async () => {
      fixture.detectChanges();
      await new Promise((r) => setTimeout(r));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    await settle();
    http.expectOne((r) => r.url === '/api/staff/agency-tat').flush({
      generatedAt: '2026-12-06T10:00:00', dueSoonDays: 2, total: 2,
      counts: { open: 2, late: 1, dueSoon: 0, within: 0, noTat: 0, unit: 1 },
      rows: [
        { zedId: 'ZEDM22', unit: 'Dipak Textile', state: 'GUJARAT', level: 'Gold', levelName: 'Gold', status: '13', statusName: 'Submitted by the consultant (closing meeting done)',
          ownerType: 'consultant', ownerName: 'harsha', days: 9, tatDays: 7, lateDays: 2, band: 'late', ncCount: 0, desktopAssessor: null, siteAssessor: 'harsha', milestone: 1 },
        { zedId: 'ZEDM5', unit: 'Pump Enterprise', state: null, level: 'Silver', levelName: 'Silver', status: '8', statusName: 'Allotted to the consulting organisation',
          ownerType: 'co', ownerName: 'abc1', days: 1, tatDays: 7, lateDays: -6, band: 'within', ncCount: 0, desktopAssessor: null, siteAssessor: null, milestone: 2 },
      ],
    } satisfies AgencyTatResponse);
    await settle();
    const heads = [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
    expect(heads).toContain('Milestone');
    expect(heads).not.toContain('NC rounds');
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].textContent).toContain('Consultant');
    expect(rows[0].lastElementChild!.textContent!.trim()).toBe('1');
    expect(rows[1].textContent).toContain('Consultant Organisation');
    expect(rows[1].lastElementChild!.textContent!.trim()).toBe('2');
    expect(el.textContent).toContain("the unit has to accept the deliverables of the milestone");

    // 2026-12-10 (the user: "milestone-wise filters"): the server filters, with the chosen count band kept.
    const select = el.querySelector<HTMLSelectElement>('#atMilestone')!;
    expect([...select.options].map((o) => o.textContent!.trim())).toEqual(['Show all', 'Milestone 1', 'Milestone 2', 'Milestone 3']);
    select.value = '2';
    select.dispatchEvent(new Event('change'));
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/agency-tat');
    expect(req.request.params.get('milestone')).toBe('2');
    req.flush({ generatedAt: '2026-12-06T10:00:00', dueSoonDays: 2, total: 0, counts: { open: 0, late: 0, dueSoon: 0, within: 0, noTat: 0, unit: 0 }, rows: [] });
    await settle();
    http.verify();
  });
});
