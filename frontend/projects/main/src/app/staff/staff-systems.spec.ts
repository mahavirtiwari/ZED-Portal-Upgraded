import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { PortalSystem } from '../portal-system';
import { StaffDashboardPage } from './dashboard/staff-dashboard';
import { PaymentsReceivedPage } from './dashboard/payments-received';
import { NeftTransactionsPage } from './neft/neft-transactions';
import { STAFF_SYSTEM } from './staff-menu';
import { AgenciesPage } from './users/agencies';
import { AssessorListPage } from './users/assessor-list';
import { MyAssessorsPage } from './users/my-assessors';
import { verifyHttp } from './login-scope.testing';

/** The Consultancy and Surveillance variants of the shared staff pages (STAFF_SYSTEM), against their live templates. */
describe('staff pages per system', () => {
  let fixture: ComponentFixture<unknown>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create<T>(component: Type<T>, system: PortalSystem, data: Record<string, unknown> = {}) {
    await TestBed.configureTestingModule({
      imports: [component],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: STAFF_SYSTEM, useValue: system },
        { provide: ActivatedRoute, useValue: { snapshot: { data, paramMap: convertToParamMap({}), queryParamMap: convertToParamMap({}) } } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(component);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  const headers = () => [...el.querySelectorAll('thead th')].map((th) => th.textContent!.replace(/\s+/g, ' ').trim());

  afterEach(() => verifyHttp(http));

  // The figures (api/staff/dashboard/analytics) bring the status cards; their own tests are in staff-dashboard.spec.ts.
  const figures = (statusCards: Record<string, unknown>) => ({
    view: 'registered', totals: { registered: 0, certified: 0, bronze: 0, silver: 0, gold: 0 }, sizes: [], genders: [], socialCategories: [],
    months: [], years: [], states: [], districts: [], activities: [], districtOptions: [], boundState: null, generatedAt: '2026-10-27T10:00:00+05:30', statusCards,
  });

  it('shows Consultancy MasterAdmin the organisation and consultant tiles, without the TI card', async () => {
    await create(StaffDashboardPage, 'consultancy');
    http.expectOne('/api/staff/dashboard').flush({ AssessmentAgencies: 12, SiteAssessors: 340, SilverTotal: 5, FaTotal: 2 });
    http.expectOne((r) => r.url === '/api/staff/dashboard/analytics').flush(figures({ SilverTotal: 5, FaTotal: 2 }));
    await settle();

    const tiles = [...el.querySelectorAll('.dash-tile')].map((t) => `${t.querySelector('h5')!.textContent!.trim()}${t.querySelector('.dash-count')!.textContent!.trim()}`);
    expect(tiles).toEqual(['Empanelled Consultant Organisations12', 'Consultants340']);
    // Silver, Gold, ZED-X (2026-11-16); 2026-11-26: no Technology Intervention (moved to the incentive schemes).
    expect(el.querySelectorAll('.app-card').length).toBe(3);
    expect(el.textContent).not.toContain('Technology Intervention');
    expect(el.querySelector('.registered')).toBeNull();
  });

  it('leaves the tiles out when the API sends no organisation counts (not the master admin)', async () => {
    await create(StaffDashboardPage, 'consultancy');
    http.expectOne('/api/staff/dashboard').flush({ SilverTotal: 5 });
    http.expectOne((r) => r.url === '/api/staff/dashboard/analytics').flush(figures({ SilverTotal: 5 }));
    await settle();
    expect(el.querySelector('.dash-tile')).toBeNull();
  });

  it('labels the Surveillance cards as the live dashboard (Bronze without NC Raised)', async () => {
    await create(StaffDashboardPage, 'surveillance');
    http.expectOne((r) => r.url === '/api/staff/dashboard/analytics').flush(figures({ BronzeTotal: 4, BronzePending: 1, SaSilverNcRaised: 2 }));
    await settle();
    const bronze = [...el.querySelectorAll('.panel-bronze .app-stats li')].map((li) => `${li.querySelector('.app-label')!.textContent!.trim()}: ${li.querySelector('.app-value')!.textContent!.trim()}`);
    // 2026-11-18 (the user: staff pages 'not aligned with SVG files'): status names in sentence case, as staff-00.
    expect(bronze).toEqual(['Surveillance pending: 1', 'Surveillance completed: 0', 'Rejected: 0']);
    expect(el.querySelector('.panel-bronze .app-total-value')!.textContent).toBe('4');
    expect(el.querySelector('.panel-silver [data-field="SaSilverNcRaised"]')!.textContent).toBe('2');
  });

  it('lists Consultant Organisations with their ID, SPOC and consultants', async () => {
    await create(AgenciesPage, 'consultancy', { mode: 'all' });
    http.expectOne('/api/staff/users/agencies').flush([
      { UserId: 'ZEDCO0001', UserName: 'CO One', IdStatus: 'Active', IsActive: true, NoOfUsers: 7, DesktopVerfi: 'DA', SpocName: 'Spoc' },
    ]);
    await settle();
    expect(el.querySelector('h2')!.textContent).toBe('Consultant Organisations');
    // 2026-11-17 redesign: the ID under the organisation's name, the SPOC in its own column (contact in full since 2026-11-18).
    expect(headers()).toEqual(['Consultant Organisation', 'SPOC', 'No. of Consultant', 'Status', 'Actions']);
    const row = el.querySelector('tbody tr')!;
    expect(row.querySelectorAll('td').length).toBe(5);
    for (const value of ['ZEDCO0001', 'CO One', 'Spoc', '7', 'Active']) expect(row.textContent).toContain(value);
    expect(el.textContent).not.toContain('DA');
  });

  it('lists Consultants with the consultings completed per milestone', async () => {
    await create(AssessorListPage, 'consultancy');
    http.expectOne('/api/staff/users/assessors').flush([{ RowNumber: 1, IdStatus: 'Active', UserId: 'ZEDCC0001', UserName: 'Lead', AgencyUserName: 'CO One', AgencyUserId: 'ZEDCO0001', IsActive: true }]);
    await settle();
    // 2026-11-21 (Consultancy audit): the counts per consultant come from the milestone rows (they were always 0).
    http.expectOne('/api/staff/dashboard/consultant-milestones').flush([]);
    await settle();
    expect(el.querySelector('h2')!.textContent).toBe('Consultants');
    // V4 layout: the consultant's ID under the name, the status after the counts.
    expect(headers()).toEqual(['S.No', 'Consultant Details', 'Consultant Organisation Details', 'Consultancies Completed', 'Status', 'Action(s)']);
    const body = el.querySelector('tbody')!.textContent!;
    for (const value of ['ZEDCC0001', 'Lead', 'CO One', 'Milestone 1: 0', 'Active']) expect(body).toContain(value);
  });

  it("lists the CO's Consultants/Experts with their ID, type and contact", async () => {
    await create(MyAssessorsPage, 'consultancy');
    http.expectOne('/api/staff/users/assessors/mine').flush([{ UserId: 'ZEDCC0001', UserName: 'Lead', UserType: 'Consultant', IdStatus: 'Active', IsActive: true }]);
    await settle();
    // V4 layout: the ID under the name; the old page's always-empty Assignments and Reason for Block columns are left out.
    expect(headers()).toEqual(['Consultant/Expert Details', 'User Type', 'Contact Details', 'Status', 'Action(s)']);
    const row = el.querySelector('tbody tr')!;
    expect(row.querySelectorAll('td').length).toBe(5);
    for (const value of ['ZEDCC0001', 'Lead', 'Consultant', 'Active']) expect(row.textContent).toContain(value);
  });

  it('shows the milestone of a Consultancy payment', async () => {
    await create(PaymentsReceivedPage, 'consultancy');
    // 2026-12-10 (approved redesign): one page with the totals; the milestone under the level, the strip by milestone.
    http.expectOne((r) => r.url === '/api/staff/dashboard/payments-received').flush({
      total: 1, pageNo: 1, pageSize: 25,
      summary: { amount: 5900, count: 1, online: 1, neft: 0, zero: 0, other: 0, subsidy: 41300, stateShare: 11800, tds: 0, tdsCount: 0, rewardCount: 0, rewardAmount: 0,
        groups: [{ key: '2', amount: 5900, count: 1 }] },
      rows: [{ id: 1, zedId: 'ZEDMSME000001', unitName: 'Acme', certification: 'Silver', milestone: 2, paidOn: null, mode: 'PaymentGateway', reference: null,
        size: null, gender: null, category: null, stateName: null, district: null, fee: 59000, subsidy: 41300, subsidyPercentage: 70, stateShare: 11800, tds: 0,
        tdsLabel: null, reward: false, rewardAmount: 0, paid: 5900, gstinNumber: null, tanNumber: null }],
    });
    await settle();
    expect(headers()).toContain('Level / Milestone');
    expect(headers()).not.toContain('Joining reward');
    // 2026-11-21: shown as "Milestone 2".
    expect(el.querySelector('tbody tr')!.textContent).toContain('Milestone 2');
    expect(el.querySelector('.pr-strip')!.textContent).toContain('By milestone');
    expect(el.querySelector('#pr-reward')).toBeNull();
  });

  it('lists Consultancy NEFT transactions per technology with Approve, View Details and Visit Report', async () => {
    await create(NeftTransactionsPage, 'consultancy', { list: 'new' });
    http.expectOne((r) => r.url === '/api/staff/neft/transactions').flush({
      transactions: [{
        TransactionId: 9, ZedId: 'ZEDMSME000500', PUnitName: 'Acme', CertificationType: 'Silver', TechnologyName: 'Solar dryer', NameOfTheManufacturer: 'Maker',
        TotalPaidAfterQc: '125000', EligibleAmount: '100000', AccountNo: '1234', IfscCode: 'SBIN0001', VerificationStatus: 4,
      }],
    });
    await settle();
    expect(headers()).toEqual([
      'ZED ID', 'Plant Name', 'Technology', 'Name of the ManufacturerMake or ModelAgency or Supplier', 'Amount PaidEligible Amount',
      'Account No.IFSC Code', 'Branch Address', 'Actions',
    ]);
    const links = [...el.querySelectorAll('tbody a')].map((a) => [a.textContent!.trim(), a.getAttribute('href')]);
    expect(links).toEqual([['View details', '/staff/consultancy/technology/verification/ZEDMSME000500/Silver']]);
    expect([...el.querySelectorAll('tbody button.btn')].map((b) => b.textContent!.trim())).toEqual(['Approve']);
    // Visit report in the row menu (a new tab, as the old link).
    const opened = vi.spyOn(window, 'open').mockReturnValue(null);
    (el.querySelector('tbody .rm-btn') as HTMLButtonElement).click();
    await settle();
    expect([...el.querySelectorAll('.rm-item')].map((b) => b.textContent!.trim())).toEqual(['Visit report']);
    (el.querySelector('.rm-item') as HTMLButtonElement).click();
    expect(opened).toHaveBeenCalledWith('/api/staff/consultancy/tu/ZEDMSME000500/Silver/report', '_blank', 'noopener');
  });

  it('titles the Consultancy approved list as the live page', async () => {
    await create(NeftTransactionsPage, 'consultancy', { list: 'approved' });
    http.expectOne((r) => r.url === '/api/staff/neft/transactions').flush({ transactions: [] });
    await settle();
    expect(el.querySelector('h2')!.textContent).toBe('Approved Transaction');
    expect(headers()).toContain('Payment Receipt DateApprover Ref No.Approver Amount');
    expect(el.querySelector('.no-data')).toBeTruthy();
  });
});
