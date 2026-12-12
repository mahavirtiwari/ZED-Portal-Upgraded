import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { PortalSystem } from '../../portal-system';
import { AllotPage } from './allot';
import { AssessmentResultsPage } from './assessment-results';
import { ASSESSMENT_SYSTEM } from './assessment-shared';
import { DaAllotmentPage } from './da-allotment';
import { TableExport } from '../table-export';
import { verifyHttp } from '../login-scope.testing';

/** The consultancy and surveillance variants of the assessment pages (ASSESSMENT_SYSTEM). */
describe('assessment pages per system', () => {
  let http: HttpTestingController;

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function flushConfig() {
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
  }

  async function setup(system: PortalSystem) {
    await TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: system }],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  }

  async function create<T>(type: Type<T>, kind?: 'completed' | 'rejected') {
    const fixture = TestBed.createComponent(type);
    if (kind) fixture.componentRef.setInput('kind', kind);
    await settle(fixture);
    flushConfig();
    return fixture;
  }

  afterEach(() => {
    // 2026-11-18: main's Completed / Rejected also read their count cards.
    for (const r of http.match((r) => r.url.endsWith('/counts'))) {
      r.flush({ total: 0, certifiedThisMonth: 0, surveillanceDue90: 0, duplicates: 0, waitingReallot: null, reallotted: null });
    }
    verifyHttp(http);
  });

  const reallotTab = (el: HTMLElement) => [...el.querySelectorAll<HTMLButtonElement>('.cf-chip')].find((b) => b.textContent!.includes('To re-allot'))!;

  it('consultancy Allot: milestone column, CO wording, no assessment details link', async () => {
    await setup('consultancy');
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 2, CertificationStatus: 6, CertificationBodyUserId: 'CO1', AgencyName: 'CO One' }],
    });
    await settle(fixture);
    expect(el.textContent).toContain('Allot Consultancy');
    reallotTab(el).click();
    await settle(fixture);
    expect(el.textContent).toContain('Milestone 2');
    expect(el.textContent).toContain('Waiting for the CO to accept');
    expect(el.querySelector('a[href^="/staff/assessment/"]')).toBeNull();
    const levels = [...el.querySelectorAll<HTMLOptionElement>('#allotLevel option')].map((o) => o.value);
    expect(levels).toEqual(['', 'Silver', 'Gold', 'ZEDX']);
  });

  it('main Allot: an Onsite only unit still with its agency is a re-allotment, the site assessor to be allotted (2026-11-26)', async () => {
    await setup('main');
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [{ ZedId: 'ZEDM000016', Certification: 'Bronze', CertificationStatus: 6, CertificationBodyUserId: 'ZEDV4AG01', AgencyName: 'Assessment Agency', DesktopSkipped: 'Onsite' }],
    });
    await settle(fixture);
    reallotTab(el).click();
    await settle(fixture);
    const row = el.querySelector('tbody tr')!;
    expect(row.textContent).toContain('Site assessor to be allotted');
    // 2026-12-10 (approved): a sentence-case chip in the stage's tone, the name as a plain link, the ID beside it.
    expect(row.querySelector('[data-stage]')!.getAttribute('data-tone')).toBe('info');
    expect(row.querySelector('.al-aid')!.textContent!.trim()).toBe('ZEDV4AG01');
    expect(row.querySelector('.al-act.re-allot')!.textContent!.trim()).toBe('Re-allot');
  });

  it('surveillance Allot: Surveillance No and auto-allotment date', async () => {
    await setup('surveillance');
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [{ ZedId: 'ZEDMSME000001', Certification: 'Bronze', CertificationStatus: 1, SurveillanceNo: '1st Surveillance', CertificationBodyUserId: 'AG1', AutoAllocationDate: 'May 1, 2026' }],
    });
    await settle(fixture);
    expect(el.textContent).toContain('Allot Surveillance');
    reallotTab(el).click();
    await settle(fixture);
    expect(el.textContent).toContain('1st Surveillance');
    expect(el.textContent).toContain('Auto Alloted on:');
    expect(el.textContent).toContain('May 1, 2026');
  });

  it('surveillance DA allotment: re-allot until the app work starts, one assessor list', async () => {
    await setup('surveillance');
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-allotment').flush({
      rows: [{ ZedId: 'ZEDMSME000001', Certification: 'Bronze', CertificationStatus: 1, DesktopAssessorId: 'AS1', DesktopAccepted: true, LeadInCertification: 'LEAD1' }],
      assessors: [{ userId: 'AS1', userName: 'One' }],
      bronzeAssessors: [{ userId: 'AS1', userName: 'One' }],
    });
    await settle(fixture);
    expect(el.textContent).toContain('Allot Surveillance Assessments');
    expect(el.textContent).toContain('Re-allot');
    // The old page showed only the assessor's name and ID (no original-certification line).
    expect(el.textContent).not.toContain('Original certification');
    expect(el.textContent).not.toContain('LEAD1');
  });

  it('surveillance DA allotment: "Enter ZED ID" search and RE-ALLOT with the current assessor', async () => {
    await setup('surveillance');
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-allotment').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Bronze', CertificationStatus: 1, DesktopAssessorId: 'AS1' },
        { ZedId: 'ZEDMSME000002', Certification: 'Bronze', CertificationStatus: 0 },
      ],
      assessors: [],
      bronzeAssessors: [{ userId: 'AS1', userName: 'One' }, { userId: 'AS2', userName: 'Two' }],
    });
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
    const input = el.querySelector('input[placeholder="Enter ZED ID"]') as HTMLInputElement;
    input.value = '000002';
    input.dispatchEvent(new Event('input'));
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(2); // applied on Search, as the old page
    (el.querySelector('button.search-zed') as HTMLButtonElement).click();
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.querySelector('tbody')!.textContent).toContain('ZEDMSME000002');

    input.value = '';
    input.dispatchEvent(new Event('input'));
    (el.querySelector('button.search-zed') as HTMLButtonElement).click();
    await settle(fixture);
    ([...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Re-allot') as HTMLButtonElement).click();
    await settle(fixture);
    expect((el.querySelector('#daAssessor') as HTMLSelectElement).value).toBe('AS1');
  });

  it('main DA allotment: no ZED ID search box', async () => {
    await setup('main');
    const fixture = await create(DaAllotmentPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne('/api/staff/assessment/da-allotment').flush({ rows: [], assessors: [], bronzeAssessors: [] });
    await settle(fixture);
    expect(el.querySelector('input[placeholder="Enter ZED ID"]')).toBeNull();
  });

  it('surveillance Allot: rejected rows marked, no duplicate-Udyam mark, Re-allot on the row', async () => {
    await setup('surveillance');
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [{ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationBodyUserId: 'AG1', ReasonForRejection: 'No capacity', TimeDuration: 1, UdyamStatus: 'Duplicate' }],
    });
    await settle(fixture);
    reallotTab(el).click();
    await settle(fixture);
    const row = el.querySelector('tbody tr')!;
    expect(row.classList).toContain('al-flag');
    expect(row.textContent).not.toContain('Duplicate Udyam');
    // 2026-12-11 (the user): no "No answer in 72 hours" chip (the legacy rule needs a rejection, already shown).
    expect(row.textContent).not.toContain('No answer in 72 hours');
    expect(row.querySelector('.al-act.re-allot')!.textContent!.trim()).toBe('Re-allot');
  });

  it('consultancy Allot: RE-ALLOT also once a consultant was allotted', async () => {
    await setup('consultancy');
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 1, DesktopAssessorId: 'C1' },
        { ZedId: 'ZEDMSME000002', Certification: 'Gold', NcCount: 1 },
      ],
    });
    await settle(fixture);
    const rows = el.querySelectorAll('tbody tr');
    const reAllot = rows[0].querySelector('.al-act.re-allot') as HTMLElement;
    expect(reAllot.textContent!.trim()).toBe('Re-allot');
    expect(rows[1].querySelector('.re-allot')).toBeNull();
    expect(rows[1].querySelector('.al-act')!.textContent!.trim()).toBe('Allot');
  });

  it('consultancy Allot: how milestone 1 was allotted, or why it waits', async () => {
    await setup('consultancy');
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 1, CoAllotType: 'NoEligible' },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', NcCount: 1, CertificationBodyUserId: 'CO1', AgencyName: 'CO One', CoAllotType: 'Chosen' },
        { ZedId: 'ZEDMSME000003', Certification: 'Gold', NcCount: 1, CertificationBodyUserId: 'CO2', AgencyName: 'CO Two', CoAllotType: 'RoundRobin' },
        { ZedId: 'ZEDMSME000004', Certification: 'Gold', NcCount: 1, CertificationBodyUserId: 'CO2', AgencyName: 'CO Two', CoAllotType: 'Manual' },
      ],
    });
    await settle(fixture);
    const chips = () => [...el.querySelectorAll('[data-testid="co-allot"]')].map((c) => c.textContent!.trim());
    expect(chips()).toEqual(['No eligible organisation']);
    reallotTab(el).click();
    await settle(fixture);
    expect(chips()).toEqual(['Chosen by the unit', 'Round robin']);
  });

  // 2026-12-10 (the user: "milestone-wise filters"): the list is read whole, so the milestone filters it here, both tabs and their counts.
  it('consultancy Allot: the milestone drop-down filters both tabs and their counts', async () => {
    await setup('consultancy');
    const fixture = await create(AllotPage);
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({
      rows: [
        { ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 1 },
        { ZedId: 'ZEDMSME000002', Certification: 'Silver', NcCount: 2 },
        { ZedId: 'ZEDMSME000003', Certification: 'Gold', NcCount: 2, CertificationBodyUserId: 'CO2', AgencyName: 'CO Two' },
        { ZedId: 'ZEDMSME000004', Certification: 'Gold', NcCount: 3, CertificationBodyUserId: 'CO2', AgencyName: 'CO Two' },
      ],
    });
    await settle(fixture);
    const select = el.querySelector<HTMLSelectElement>('#allotMilestone')!;
    expect([...select.options].map((o) => o.textContent!.trim())).toEqual(['All milestones', 'Milestone 1', 'Milestone 2', 'Milestone 3']);
    const ids = () => [...el.querySelectorAll('tbody .al-id')].map((c) => c.textContent!.trim());
    const counts = () => [...el.querySelectorAll('.al-tabs .cf-n')].map((c) => c.textContent!.trim());
    expect(ids()).toEqual(['ZEDMSME000001', 'ZEDMSME000002']);
    select.value = '2';
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    expect(ids()).toEqual(['ZEDMSME000002']);
    expect(counts()).toEqual(['1', '1']);
    reallotTab(el).click();
    await settle(fixture);
    expect(ids()).toEqual(['ZEDMSME000003']);
    // Still one request: the filter does not read the list again.
    http.expectNone((r) => r.url === '/api/staff/assessment/allot');
  });

  it('main Allot: no milestone drop-down', async () => {
    await setup('main');
    const fixture = await create(AllotPage);
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [] });
    await settle(fixture);
    expect((fixture.nativeElement as HTMLElement).querySelector('#allotMilestone')).toBeNull();
  });

  it('consultancy Completed: the milestone filter is sent to the server', async () => {
    await setup('consultancy');
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    const first = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(first.request.params.has('milestone')).toBe(false);
    first.flush({ rows: [], totalCount: 0, pageNo: 1, pageSize: 10 });
    await settle(fixture);
    const select = el.querySelector<HTMLSelectElement>('#resMilestone')!;
    expect(el.querySelector('label[for="resMilestone"]')!.textContent).toContain('Milestone');
    select.value = select.options[3].value;
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(req.request.params.get('milestone')).toBe('3');
    req.flush({ rows: [], totalCount: 0, pageNo: 1, pageSize: 10 });
  });

  it('consultancy Completed, CO login: the milestone filter is there, after Level, and the Export follows it', async () => {
    await setup('consultancy');
    const xlsx = vi.spyOn(TestBed.inject(TableExport), 'xlsx').mockResolvedValue(undefined);
    TestBed.inject(AuthService).setUser({ userId: 'HCOX', userName: 'CO', roleId: 2, role: 'CB', subRoles: [] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ rows: [], totalCount: 0, pageNo: 1, pageSize: 10 });
    await settle(fixture);
    const labels = [...el.querySelectorAll('.filter .form-label')].map((l) => l.textContent!.trim());
    expect(labels.indexOf('Milestone')).toBe(labels.indexOf('Level') + 1);
    const select = el.querySelector<HTMLSelectElement>('#resMilestone')!;
    expect([...select.options].map((o) => o.textContent!.trim())).toEqual(['Show all', 'Milestone 1', 'Milestone 2', 'Milestone 3']);
    select.value = select.options[2].value;
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    const one = { RowNumber: 1, ZedId: 'ZEDMSME000002', Certification: 'Silver', NcCount: 2 };
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ rows: [one], totalCount: 1, pageNo: 1, pageSize: 10 });
    await settle(fixture);
    [...el.querySelectorAll<HTMLButtonElement>('button')].find((b) => b.textContent!.includes('Export'))!.click();
    await settle(fixture);
    const exp = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(exp.request.params.get('milestone')).toBe('2');
    expect(exp.request.params.get('pageSize')).toBe('200');
    exp.flush({ rows: [one], totalCount: 1, pageNo: 1, pageSize: 200 });
    await settle(fixture);
    expect(xlsx).toHaveBeenCalledTimes(1);
  });

  it('consultancy Completed: milestone reports and recommended technologies', async () => {
    await setup('consultancy');
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({
      rows: [
        { RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 3, DisplayRecTech: 1, TuStatus: 1, CertificationStatus: 100 },
        { RowNumber: 2, ZedId: 'ZEDMSME000002', Certification: 'Gold', NcCount: 1, DisplayRecTech: 1, TuStatus: 0, CertificationStatus: 16 },
      ],
      totalCount: 2, pageNo: 1, pageSize: 20,
    });
    await settle(fixture);
    expect(el.textContent).toContain('Consultancy Completed');
    const rows = el.querySelectorAll('tbody tr');
    const page = fixture.componentInstance as unknown as { menu(s: object): { key: string }[]; href(s: object, k: string): string };
    const data = [
      { ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 3 },
      { ZedId: 'ZEDMSME000002', Certification: 'Gold', NcCount: 1 },
    ];
    const links = (i: number) => page.menu(data[i]).map((m) => page.href(data[i], m.key));
    // 2026-11-15: the report pages (an earlier milestone stored as a PDF opens from there).
    expect(links(0)).toContain('/staff/report/milestone/Silver/ZEDMSME000001?milestone=3');
    expect(links(0)).toContain('/staff/consultancy/milestones/ZEDMSME000001/Silver');
    expect([...rows[0].querySelectorAll('a')].map((a) => a.getAttribute('href'))).toContain('/staff/consultancy/technology/ZEDMSME000001/Silver');
    expect(links(1)).toContain('/staff/report/milestone/Gold/ZEDMSME000002?milestone=1');
    expect(links(1).filter((h) => h?.includes('/staff/report/milestone/')).length).toBe(1);
    expect(rows[1].textContent).not.toContain('Recommended Technologies');
  });

  it('consultancy Completed: no new technology recommendation (moved to the incentive schemes)', async () => {
    await setup('consultancy');
    TestBed.inject(AuthService).setUser({ userId: 'C1', userName: 'C', roleId: 3, role: 'DesktopAssessor', subRoles: ['SiteVerification'] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({
      rows: [{ RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 3, DisplayRecTech: 1, TuStatus: 0, CertificationStatus: 100 }],
      totalCount: 1, pageNo: 1, pageSize: 20,
    });
    await settle(fixture);
    // 2026-11-26: technology upgradation moved to the incentive schemes: no new recommendation.
    expect(el.textContent).not.toContain('Recommend Technologies');
    expect(el.textContent).not.toContain('Milestone 1 Report');
  });

  it('surveillance Rejected: heading and Surveillance No in the completed list', async () => {
    await setup('surveillance');
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({
      rows: [{ RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Bronze', SurveillanceNo: '2nd Surveillance', ModeOfAssessment: 'Onsite', CertificationStatus: 6, PledgePath: 'Certificates' }],
      totalCount: 1, pageNo: 1, pageSize: 20,
    });
    await settle(fixture);
    expect(el.textContent).toContain('Completed Surveillance');
    expect(el.textContent).toContain('2nd Surveillance');
    expect(el.querySelector('thead')!.textContent).not.toContain('Duplicates');
    expect(el.textContent).not.toContain('Download Pledge Certificate');
  });

  it('surveillance Completed: the agency opens SaDetails from status 9, DaDetails below', async () => {
    await setup('surveillance');
    TestBed.inject(AuthService).setUser({ userId: 'AG1', userName: 'A', roleId: 2, role: 'Agency', subRoles: ['SiteVerification'] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({
      rows: [
        { RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 9 },
        { RowNumber: 2, ZedId: 'ZEDMSME000002', Certification: 'Bronze', CertificationStatus: 6 },
      ],
      totalCount: 2, pageNo: 1, pageSize: 10,
    });
    await settle(fixture);
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
    const page = fixture.componentInstance as unknown as { menu(s: object): { key: string }[]; href(s: object, k: string): string };
    const data = [
      { ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 9 },
      { ZedId: 'ZEDMSME000002', Certification: 'Bronze', CertificationStatus: 6 },
    ];
    const details = (i: number) => page.menu(data[i]).filter((m) => m.key === 'details').map((m) => page.href(data[i], m.key));
    expect(details(0)).toEqual(['/staff/assessment/sa-details/ZEDMSME000001/Silver']);
    expect(details(1)).toEqual(['/staff/assessment/da-details/ZEDMSME000002/Bronze']);
  });

  it('main Completed: the agency still opens SaDetails from status 15 only', async () => {
    await setup('main');
    TestBed.inject(AuthService).setUser({ userId: 'AG1', userName: 'A', roleId: 2, role: 'Agency', subRoles: ['SiteVerification'] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({
      rows: [{ RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 9 }], totalCount: 1, pageNo: 1, pageSize: 20,
    });
    await settle(fixture);
    const page = fixture.componentInstance as unknown as { menu(s: object): { key: string }[] };
    expect(page.menu({ ZedId: 'ZEDMSME000001', Certification: 'Silver', CertificationStatus: 9 }).map((m) => m.key)).toEqual(['profile']);
    expect(el.querySelector('#resSearchBy')).not.toBeNull();
  });

  it('surveillance Completed: one Search box that searches as you type', async () => {
    await setup('surveillance');
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ rows: [], totalCount: 0, pageNo: 1, pageSize: 10 });
    await settle(fixture);
    expect(el.querySelector('#resSearchBy')).toBeNull();
    expect([...el.querySelectorAll('button')].some((b) => b.textContent!.trim() === 'Search')).toBe(false);
    const input = el.querySelector('input[placeholder="Search"]') as HTMLInputElement;
    input.value = 'ZEDMSME0001';
    input.dispatchEvent(new Event('input'));
    await settle(fixture);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(req.request.params.get('search')).toBe('ZEDMSME0001');
    expect(req.request.params.get('pageNo')).toBe('1');
    req.flush({ rows: [], totalCount: 0, pageNo: 1, pageSize: 10 });
  });

  it('surveillance Rejected: only the Certification Level filter, Bronze/Silver/Gold/ZED-X', async () => {
    await setup('surveillance');
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = await create(AssessmentResultsPage, 'rejected');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/rejected').flush({ rows: [], totalCount: 0, pageNo: 1, pageSize: 10 });
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [] });
    await settle(fixture);
    expect(el.querySelector('h2')!.textContent).toContain('Rejected Surveillance');
    expect([...el.querySelectorAll('select[id]')].map((s) => s.id)).toEqual(['resLevel']);
    expect([...el.querySelectorAll<HTMLOptionElement>('#resLevel option')].map((o) => o.text.trim())).toEqual(['Bronze', 'Silver', 'Gold', 'ZED-X']);
    expect(el.querySelector('#resState')).toBeNull();
    expect(el.querySelector('#resSearch')).toBeNull();
  });

  it('consultancy Completed: a rejected milestone row marked', async () => {
    await setup('consultancy');
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = await create(AssessmentResultsPage, 'completed');
    const el: HTMLElement = fixture.nativeElement;
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({
      rows: [
        { RowNumber: 1, ZedId: 'ZEDMSME000001', Certification: 'Silver', NcCount: 1, ReasonForRejection: 'Incomplete' },
        { RowNumber: 2, ZedId: 'ZEDMSME000002', Certification: 'Gold', NcCount: 1 },
      ],
      totalCount: 2, pageNo: 1, pageSize: 10,
    });
    await settle(fixture);
    const rows = el.querySelectorAll('tbody tr');
    expect(rows[0].classList).toContain('rs-rej');
    expect(rows[1].classList).not.toContain('rs-rej');
  });
});
