import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { PortalSystem } from '../../portal-system';
import { AssessmentResultsPage } from './assessment-results';
import { ASSESSMENT_SYSTEM } from './assessment-shared';
import { verifyHttp } from '../login-scope.testing';

/** The Gender filter of "Completed Surveillance" (ZEDCS_SURVEILLANCE Assessment/Completed.cshtml). */
describe('AssessmentResultsPage gender filter', () => {
  let http: HttpTestingController;
  const empty = { rows: [], totalCount: 0, pageNo: 1, pageSize: 10 };

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(system: PortalSystem, kind: 'completed' | 'rejected') {
    await TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: system }],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId: 7, role: 'MasterAdmin', subRoles: [] });
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', kind);
    await settle(fixture);
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
    return fixture;
  }

  afterEach(() => verifyHttp(http));

  it('surveillance Completed: the old options in their order, sent as gender', async () => {
    const fixture = await create('surveillance', 'completed');
    const el: HTMLElement = fixture.nativeElement;
    const first = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(first.request.params.has('gender')).toBe(false);
    first.flush(empty);
    await settle(fixture);

    const options = [...el.querySelectorAll<HTMLOptionElement>('#resGender option')];
    expect(options.map((o) => o.text.trim())).toEqual(['Show all', 'Male', 'Female', 'Others']);
    expect(options.map((o) => o.value)).toEqual(['', 'male', 'female', 'Others']);

    const select = el.querySelector('#resGender') as HTMLSelectElement;
    select.value = 'female';
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(req.request.params.get('gender')).toBe('female');
    expect(req.request.params.get('pageNo')).toBe('1');
    req.flush(empty);
    // 2026-12-11: the master admin's Completed reads the counts for the Agency filter's choices on every portal.
    for (const c of http.match((r) => r.url === '/api/staff/assessment/completed/counts')) c.flush({ total: 0, certifiedThisMonth: 0, surveillanceDue90: 0, duplicates: 0, waitingReallot: null, reallotted: null });
  });

  it('main Completed has no Gender filter', async () => {
    const fixture = await create('main', 'completed');
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush(empty);
    // 2026-11-18: main's lists also read their count cards (Surveillance shows the total only).
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts')
      .flush({ total: 0, certifiedThisMonth: 0, surveillanceDue90: 0, duplicates: 0, waitingReallot: null, reallotted: null });
    await settle(fixture);
    expect((fixture.nativeElement as HTMLElement).querySelector('#resGender')).toBeNull();
  });

  it('surveillance Rejected has no Gender filter and sends none', async () => {
    const rejected = await create('surveillance', 'rejected');
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/rejected');
    expect(req.request.params.has('gender')).toBe(false);
    req.flush(empty);
    // The master admin's Rejected list also reads the Allot list (Re-allot on the row).
    http.expectOne((r) => r.url === '/api/staff/assessment/allot').flush({ rows: [] });
    await settle(rejected);
    expect((rejected.nativeElement as HTMLElement).querySelector('#resGender')).toBeNull();
  });
});

/** 2026-12-01 (the user: "DA completed, SA completed, both" on the assessor's Assessment completed). */
describe('AssessmentResultsPage assessor: completed as DA / SA / both', () => {
  let http: HttpTestingController;

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(roleId: number) {
    await TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: 'main' }],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).setUser({ userId: 'AS1', userName: 'A', roleId, role: roleId === 3 ? 'DesktopAssessor' : 'MasterAdmin', subRoles: [] });
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', 'completed');
    await settle(fixture);
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
    return fixture;
  }

  const counts = { total: 3, certifiedThisMonth: 0, surveillanceDue90: 0, duplicates: 0, waitingReallot: null, reallotted: null, completedDa: 2, completedSa: 0, completedBoth: 1 };
  const rows = [
    { ZedId: 'ZEDM000023', Certification: 'Silver', PUnitName: 'Unit 23', CertificationPhase: 'PENDING', CompletedAs: 'DA', DeskAssessment: 'D', SiteAssessment: '', DocVerifiAllot: 'November 2, 2026',
      DesktopVerificationCompleted: 'November 20, 2026', CertificationStatus: 6 },
    { ZedId: 'ZEDM000030', Certification: 'Gold', PUnitName: 'Unit 30', CompletedAs: 'Both', DeskAssessment: 'D', SiteAssessment: 'S', DocVerifiAllot: 'October 1, 2026',
      ScheduledOn: 'November 10, 2026', DesktopVerificationCompleted: 'October 9, 2026', CompletedOn: 'November 25, 2026', CertificationStatus: 16 },
  ];

  afterEach(() => verifyHttp(http));

  it('shows which part each case was completed as, the tile line, and filters by it', async () => {
    const fixture = await create(3);
    const el: HTMLElement = fixture.nativeElement;
    const first = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(first.request.params.has('completedAs')).toBe(false);
    first.flush({ rows, totalCount: 2, pageNo: 1, pageSize: 10 });
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush(counts);
    await settle(fixture);

    const options = [...el.querySelectorAll<HTMLOptionElement>('#resCompletedAs option')];
    expect(options.map((o) => o.text.trim())).toEqual(['Show all', 'DA only', 'SA only', 'Both DA and SA']);
    expect(options.map((o) => o.value)).toEqual(['', 'DA', 'SA', 'Both']);
    const heads = [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
    expect(heads).toContain('Completed as');
    // 2026-12-14 (the user): the assessor's own list says Completed, not the certificate's phase (Active / Pending).
    expect(heads).toContain('Status');
    expect(heads).not.toContain('Phase');
    const trs = [...el.querySelectorAll('tbody tr')];
    expect(trs.map((tr) => tr.querySelectorAll('td')[2].textContent!.trim())).toEqual(['Completed', 'Completed']);
    expect([...trs[0].querySelectorAll('.rs-part-chip')].map((c) => c.textContent!.trim())).toEqual(['DA']);
    expect([...trs[1].querySelectorAll('.rs-part-chip')].map((c) => c.textContent!.trim())).toEqual(['DA', 'SA']);
    // 2026-12-25 (approved): on a phone the assessor's list is one card per unit; every cell shown there has its label or its place.
    expect(el.querySelector('.list-card')!.classList).toContain('phone-cards');
    expect([...trs[0].querySelectorAll('td')].map((c) => c.getAttribute('data-label') ?? c.className.match(/pc-\w+/)?.[0]))
      .toEqual(['pc-unit', 'Level', 'pc-status', 'Mode', 'pc-hide', 'Agency', 'Assessment allocated on', 'Assessment completed on']);
    // Each date line names its part.
    expect(trs[1].textContent).toContain('SA25 Nov 2026');
    expect(el.querySelector('.lc')!.textContent).toContain('DA');
    expect([...el.querySelectorAll('.lc-chip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['DA 2', 'SA 0', 'Both 1']);

    const select = el.querySelector('#resCompletedAs') as HTMLSelectElement;
    select.value = 'Both';
    select.dispatchEvent(new Event('change'));
    await settle(fixture);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(req.request.params.get('completedAs')).toBe('Both');
    req.flush({ rows: [rows[1]], totalCount: 1, pageNo: 1, pageSize: 10 });
    const c = http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts');
    expect(c.request.params.get('completedAs')).toBe('Both');
    c.flush(counts);
  });

  it('the master admin has no "Completed as" filter or column', async () => {
    const fixture = await create(7);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(req.request.params.has('completedAs')).toBe(false);
    req.flush({ rows: [], totalCount: 0, pageNo: 1, pageSize: 10 });
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush({ ...counts, completedDa: null, completedSa: null, completedBoth: null });
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('#resCompletedAs')).toBeNull();
    expect(el.querySelector('.phone-cards')).toBeNull();
    expect([...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim())).not.toContain('Completed as');
  });
});

/** 2026-12-11 (the user): the Agency filter of Completed (Consultancy: consultant organisation), master admin side, on every portal. */
describe('AssessmentResultsPage agency filter', () => {
  let http: HttpTestingController;
  const empty = { rows: [], totalCount: 0, pageNo: 1, pageSize: 10 };
  const counts = { total: 0, certifiedThisMonth: 0, surveillanceDue90: 0, duplicates: 0, waitingReallot: null, reallotted: null,
    agencies: [{ id: 'ZEDAA0081', name: 'QCI' }, { id: 'ZEDAA0090', name: 'Bureau' }] };

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(system: PortalSystem, roleId = 7, kind: 'completed' | 'rejected' = 'completed') {
    await TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: system }],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(AuthService).setUser({ userId: 'MADMIN', userName: 'M', roleId, role: roleId === 2 ? 'Agency' : 'MasterAdmin', subRoles: ['DV', 'SV'] });
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', kind);
    await settle(fixture);
    for (const r of http.match('/api/config')) r.flush({ captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://legacy.example.test' });
    return fixture;
  }

  afterEach(() => verifyHttp(http));

  for (const [system, label] of [['main', 'Assessment agency'], ['surveillance', 'Assessment agency'], ['consultancy', 'Consultant organisation']] as const) {
    it(`${system}: "${label}" lists the agencies of the counts and sends the chosen one to the list and the counts`, async () => {
      const fixture = await create(system);
      http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush(empty);
      http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush(counts);
      await settle(fixture);
      const el: HTMLElement = fixture.nativeElement;
      expect(el.querySelector('label[for="resAgency"]')!.textContent!.trim()).toBe(label);
      const select = el.querySelector('#resAgency') as HTMLSelectElement;
      expect([...select.options].map((o) => o.text.trim())).toEqual(['Show all', 'QCI (ZEDAA0081)', 'Bureau (ZEDAA0090)']);
      select.value = 'ZEDAA0081';
      select.dispatchEvent(new Event('change'));
      await settle(fixture);
      expect(http.expectOne((r) => r.url === '/api/staff/assessment/completed').request.params.get('agency')).toBe('ZEDAA0081');
      const c = http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts');
      expect(c.request.params.get('agency')).toBe('ZEDAA0081');
      c.flush(counts);
    });
  }

  // 2026-12-15 (the user: "Please show only completed date").
  it('consultancy: Completed on shows the completed date only, with no count card', async () => {
    const fixture = await create('consultancy');
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ ...empty, rows: [
      { ZedId: 'ZEDM000022', Certification: 'Gold', PUnitName: 'Dipak Textile', NcCount: 1, DocVerifiAllot: 'December 1, 2026', CertificationStatusDate: 'December 9, 2026' },
    ], totalCount: 1 });
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush(counts);
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect([...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim())).toContain('Completed on');
    const cells = [...el.querySelectorAll('tbody tr td')].map((td) => td.textContent!.trim());
    expect(cells).toContain('09 Dec 2026');
    expect(el.querySelector('tbody')!.textContent).not.toContain('01 Dec 2026');
    expect(el.querySelector('zed-list-counts')).toBeNull();
    // Cards on a phone are the consultant's (below), not the consultant organisation's or the admins'.
    expect(el.querySelector('.phone-cards')).toBeNull();
  });

  // 2026-12-26 (approved): on a phone the consultant's Completed list is one card per milestone, every cell with its label or its place.
  it('consultancy: a consultant\'s completed list shows cards on a phone', async () => {
    const fixture = await create('consultancy', 3);
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ ...empty, rows: [
      { ZedId: 'ZEDM000022', Certification: 'Gold', PUnitName: 'Dipak Textile', NcCount: 1, AgencyName: 'Org', CertificationBodyUserId: 'HCOX', CertificationStatusDate: 'December 9, 2026' },
    ], totalCount: 1 });
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('.list-card')!.classList).toContain('phone-cards');
    expect([...el.querySelectorAll('tbody tr td')].map((c) => c.getAttribute('data-label') ?? c.className.match(/pc-\w+/)?.[0]))
      .toEqual(['pc-unit', 'Level / Milestone', 'Consultant Organisation', 'Completed on']);
  });

  // 2026-12-26: the server refuses it to a consultant (403), so its page does not ask.
  it('consultancy: a consultant\'s completed list does not ask for case studies', async () => {
    const fixture = await create('consultancy', 3);
    http.expectNone('/api/staff/case-study/available');
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush(empty);
    await settle(fixture);
  });

  // 2026-12-17: the handholding case study of a case whose Milestone 3 is complete (Admin → Case Study Settings lets this sign-in open it).
  it('consultancy: a case finished at Milestone 3 has its case study in the row menu', async () => {
    const fixture = await create('consultancy');
    http.expectOne('/api/staff/case-study/available').flush({ available: true });
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush(empty);
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush(counts);
    await settle(fixture);
    const keys = (row: Record<string, unknown>) => fixture.componentInstance.menu(row as never).map((i) => i.key);
    const base = { ZedId: 'ZEDMSME998301', Certification: 'Silver', PUnitName: 'Acme' };
    expect(keys({ ...base, NcCount: 3, CertificationStatus: 100 })).toContain('casestudy');
    expect(keys({ ...base, NcCount: 3, CertificationStatus: 16 })).toContain('casestudy');
    expect(keys({ ...base, NcCount: 2, CertificationStatus: 100 })).not.toContain('casestudy');
  });

  // 2026-12-26 (consultant audit): the consultant's Completed list had an empty Actions column.
  it('consultancy: a consultant has an Actions column only when a row has one', async () => {
    for (const tuStatus of [0, 1]) {
      TestBed.resetTestingModule();
      const fixture = await create('consultancy', 3);
      http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush({ ...empty, rows: [
        { ZedId: 'ZEDM000022', Certification: 'Gold', PUnitName: 'Dipak Textile', NcCount: 3, CertificationStatus: 100, DisplayRecTech: 1, TuStatus: tuStatus, CertificationStatusDate: 'December 9, 2026' },
      ], totalCount: 1 });
      http.match((r) => r.url === '/api/staff/assessment/completed/counts').forEach((r) => r.flush(counts));
      await settle(fixture);
      const el: HTMLElement = fixture.nativeElement;
      const heads = [...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim());
      expect(heads.includes('Actions')).toBe(tuStatus === 1);
      expect(el.querySelectorAll('tbody tr td').length).toBe(heads.length);
    }
  });

  it('an agency has no Agency filter (its own rows only)', async () => {
    const fixture = await create('main', 2);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(req.request.params.has('agency')).toBe(false);
    req.flush(empty);
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush({ ...counts, agencies: null });
    await settle(fixture);
    expect((fixture.nativeElement as HTMLElement).querySelector('#resAgency')).toBeNull();
  });

  // 2026-12-15 (the user: "date range filter … in all users").
  for (const kind of ['completed', 'rejected'] as const) {
    it(`${kind}: the date range goes to the list and the counts, and Clear removes it`, async () => {
      const fixture = await create('main', 2, kind);
      http.expectOne((r) => r.url === `/api/staff/assessment/${kind}`).flush(empty);
      http.expectOne((r) => r.url === `/api/staff/assessment/${kind}/counts`).flush({ ...counts, agencies: null });
      await settle(fixture);
      const el: HTMLElement = fixture.nativeElement;
      expect(el.querySelector('label[for="resFrom"]')!.textContent!.trim()).toBe(kind === 'completed' ? 'Completed between' : 'Rejected between');
      for (const [id, value] of [['#resFrom', '2026-12-01'], ['#resTo', '2026-12-10']]) {
        const input = el.querySelector(id) as HTMLInputElement;
        input.value = value;
        input.dispatchEvent(new Event('input'));
        await settle(fixture);
        http.match((r) => r.url === `/api/staff/assessment/${kind}`).forEach((r) => r.flush(empty));
        http.match((r) => r.url === `/api/staff/assessment/${kind}/counts`).forEach((r) => r.flush({ ...counts, agencies: null }));
      }
      (el.querySelector('.rs-clear') as HTMLButtonElement).click();
      await settle(fixture);
      const list = http.expectOne((r) => r.url === `/api/staff/assessment/${kind}`);
      expect(list.request.params.has('from')).toBe(false);
      list.flush(empty);
      http.expectOne((r) => r.url === `/api/staff/assessment/${kind}/counts`).flush({ ...counts, agencies: null });
    });
  }

  it('sends both dates of the range', async () => {
    const fixture = await create('main', 2, 'completed');
    http.expectOne((r) => r.url === '/api/staff/assessment/completed').flush(empty);
    http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts').flush({ ...counts, agencies: null });
    const page = fixture.componentInstance as unknown as { fromDate: string; toDate: string; search(): void };
    page.fromDate = '2026-12-01';
    page.toDate = '2026-12-10';
    page.search();
    await settle(fixture);
    const list = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect([list.request.params.get('from'), list.request.params.get('to')]).toEqual(['2026-12-01', '2026-12-10']);
    list.flush(empty);
    const c = http.expectOne((r) => r.url === '/api/staff/assessment/completed/counts');
    expect([c.request.params.get('from'), c.request.params.get('to')]).toEqual(['2026-12-01', '2026-12-10']);
    c.flush({ ...counts, agencies: null });
  });

  // 2026-12-15 (the user: "Remove the highlighted section"): the agency's Rejected has one count only, so no card; the master
  // admin's three (rejected, waiting to be re-allotted, re-allotted) still show.
  it('Rejected: no lone count card for an agency, the three cards when there are more', async () => {
    const fixture = await create('main', 2, 'rejected');
    http.expectOne((r) => r.url === '/api/staff/assessment/rejected').flush(empty);
    const c = http.expectOne((r) => r.url === '/api/staff/assessment/rejected/counts');
    c.flush({ ...counts, agencies: null });
    await settle(fixture);
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('zed-list-counts')).toBeNull();

    (fixture.componentInstance as unknown as { countsRes: { set(v: unknown): void } }).countsRes.set({ ...counts, waitingReallot: 2, reallotted: 1 });
    await settle(fixture);
    expect(el.querySelector('zed-list-counts')).not.toBeNull();
  });
});
