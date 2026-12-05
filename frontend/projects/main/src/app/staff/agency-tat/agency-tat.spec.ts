import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AgencyTatPage, AgencyTatResponse } from './agency-tat';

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
