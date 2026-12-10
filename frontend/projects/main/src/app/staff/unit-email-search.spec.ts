import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { PortalSystem } from '../portal-system';
import { AssessmentResultsPage, searchKind } from './assessment/assessment-results';
import { ASSESSMENT_SYSTEM } from './assessment/assessment-shared';
import { RegisteredMsmePage } from './dashboard/registered-msme';
import { StaffRole } from './staff-menu';
import { UnitEmailMatch, canSearchByEmail } from './unit-email-search';

/**
 * 2026-12-10 (the user: "search with email ID … only in master admin and operation admin logins and in dashboard logins … not in
 * consultant organization, assessment agency, consultant, assessor logins").
 */
describe('E-mail ID search', () => {
  let http: HttpTestingController;
  const empty = { rows: [], totalCount: 0, pageNo: 1, pageSize: 10 };
  const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await wait(0);
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function signIn(roleId: number) {
    TestBed.inject(AuthService).setUser({ userId: 'U1', userName: 'U1', roleId, role: 'x', subRoles: ['SiteVerification'] });
  }

  function drain(): void {
    for (const r of http.match(() => true)) {
      if (r.cancelled) continue;
      r.flush(r.request.url === '/api/config' ? { captchaEnabled: false, captchaSiteKey: '', legacyPortalUrl: 'https://old.example' } : empty);
    }
  }

  const options = (el: HTMLElement, select: string) => [...el.querySelectorAll<HTMLOptionElement>(`${select} option`)].map((o) => o.text.trim());

  afterEach(() => http?.verify());

  it('is for the Master Admin, operation admins and dashboard logins only', () => {
    for (const role of [StaffRole.Admin, StaffRole.MasterAdmin, StaffRole.SuperAdmin, StaffRole.CitizenFeedback, StaffRole.QC, StaffRole.Ministry, StaffRole.StateCoordinator])
      expect(canSearchByEmail({ roleId: role })).toBe(true);
    for (const role of [StaffRole.Agency, StaffRole.DesktopAssessor, 4, 5])
      expect(canSearchByEmail({ roleId: role })).toBe(false);
    expect(canSearchByEmail(null)).toBe(false);
  });

  it('the Rejected list\'s one box searches an e-mail only for those logins', () => {
    expect(searchKind('rahul@acme.in', true)).toBe('Email');
    expect(searchKind('rahul@acme.in', false)).toBe('Unit Name');
    expect(searchKind('ZEDM000001', true)).toBe('Zed Id');
  });

  async function results(system: PortalSystem, roleId: number) {
    await TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: system }],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    signIn(roleId);
    const fixture = TestBed.createComponent(AssessmentResultsPage);
    fixture.componentRef.setInput('kind', 'completed');
    await settle(fixture);
    drain();
    await settle(fixture);
    drain();
    return fixture;
  }

  it('Consultancy Completed offers "E-mail ID" to the Master Admin and sends searchBy=Email', async () => {
    const fixture = await results('consultancy', StaffRole.MasterAdmin);
    const el: HTMLElement = fixture.nativeElement;
    expect(options(el, '#resSearchBy')).toEqual(['ZED ID', 'Udyam number', 'Unit name', 'E-mail ID']);
    const by = el.querySelector('#resSearchBy') as HTMLSelectElement;
    by.value = 'Email';
    by.dispatchEvent(new Event('change'));
    await settle(fixture);
    expect(el.querySelector('label[for="resSearch"]')!.textContent!.trim()).toBe('E-mail ID');
    const box = el.querySelector('#resSearch') as HTMLInputElement;
    box.value = 'rahul@acme';
    box.dispatchEvent(new Event('input'));
    (el.querySelector('.rs-hb') as HTMLButtonElement).click();
    await settle(fixture);
    const req = http.expectOne((r) => r.url === '/api/staff/assessment/completed');
    expect(req.request.params.get('searchBy')).toBe('Email');
    expect(req.request.params.get('search')).toBe('rahul@acme');
    req.flush(empty);
    drain();
  });

  for (const [name, role] of [['consultant organisation / agency', StaffRole.Agency], ['consultant / assessor', StaffRole.DesktopAssessor]] as const) {
    it(`Consultancy Completed has no "E-mail ID" for a ${name}`, async () => {
      const fixture = await results('consultancy', role);
      expect(options(fixture.nativeElement, '#resSearchBy')).toEqual(['ZED ID', 'Udyam number', 'Unit name']);
    });
  }

  async function registered(roleId: number) {
    await TestBed.configureTestingModule({
      imports: [RegisteredMsmePage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    signIn(roleId);
    const fixture = TestBed.createComponent(RegisteredMsmePage);
    await settle(fixture);
    for (const r of http.match(() => true)) r.flush(r.request.url === '/api/config' ? { captchaEnabled: false, captchaSiteKey: '' } : { rows: [], totalCounts: 0, pageNo: 1, pageSize: 10 });
    await settle(fixture);
    return fixture;
  }

  it('Registered MSMEs offers "E-mail ID" to the Dashboard Admin, not to an agency', async () => {
    const dash = await registered(StaffRole.SuperAdmin);
    expect(options(dash.nativeElement, '#searchBy')).toEqual(['ZED ID', 'Udyam Number', 'Unit Name', 'E-mail ID']);
    TestBed.resetTestingModule();
    const agency = await registered(StaffRole.Agency);
    expect(options(agency.nativeElement, '#searchBy')).toEqual(['ZED ID', 'Udyam Number', 'Unit Name']);
  });

  function matcher(roleId: number) {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    signIn(roleId);
    const q = signal('');
    const match = TestBed.runInInjectionContext(() => new UnitEmailMatch(() => q(), 0));
    return { q, match };
  }

  const rows = [{ ZedId: 'ZEDM000001', PUnitName: 'Acme' }, { ZedId: 'ZEDM000002_R_4', PUnitName: 'Beta' }, { zedId: 'ZEDM000003', PUnitName: 'Gamma' }];

  it('a browser-filtered list also finds the units of an e-mail for the Master Admin', async () => {
    const { q, match } = matcher(StaffRole.MasterAdmin);
    q.set(' rahul@acme ');
    TestBed.tick();
    await wait(5);
    const req = http.expectOne((r) => r.url === '/api/staff/unit-email-search');
    expect(req.request.params.get('q')).toBe('rahul@acme');
    req.flush(['zedm000002', 'ZEDM000003']);
    await wait(0);
    expect(match.search(rows, 'rahul@acme')).toEqual([rows[1], rows[2]]);
    expect(match.placeholder('own', 'with e-mail')).toBe('with e-mail');
  });

  it('an agency or assessor never asks for the units of an e-mail', async () => {
    for (const role of [StaffRole.Agency, StaffRole.DesktopAssessor]) {
      const { q, match } = matcher(role);
      q.set('rahul@acme');
      TestBed.tick();
      await wait(5);
      http.expectNone((r) => r.url === '/api/staff/unit-email-search');
      expect(match.search(rows, 'rahul@acme')).toEqual([]);
      expect(match.placeholder('own', 'with e-mail')).toBe('own');
      http.verify();
      TestBed.resetTestingModule();
    }
  });
});
