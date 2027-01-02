import { vi } from 'vitest';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, UrlSegment, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { LegacyReportRedirect, OPEN_FILE } from './legacy-report';
import { VerifyPage, VerifyResponse } from './verify';
import { VERIFY_ROUTES } from './verify.routes';

async function settle(fixture: ComponentFixture<unknown>) {
  fixture.detectChanges();
  await new Promise((r) => setTimeout(r));
  await fixture.whenStable();
  fixture.detectChanges();
}

describe('VerifyPage', () => {
  let fixture: ComponentFixture<VerifyPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const text = () => el.textContent!.replace(/\s+/g, ' ');

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [VerifyPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(VerifyPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
  });

  afterEach(() => http.verify());

  async function open(type: string, code: string, response?: VerifyResponse) {
    fixture.componentRef.setInput('type', type);
    fixture.componentRef.setInput('code', code);
    await settle(fixture);
    if (response) http.expectOne(`/api/verify/${type.toLowerCase()}/${code}`).flush(response);
    await settle(fixture);
  }

  /** "label: value" of each fact. */
  const facts = () => Array.from(el.querySelectorAll('.fact')).map((f) => `${f.querySelector('dt')!.textContent!.trim()}: ${f.querySelector('dd')!.textContent!.trim()}`);
  const rounds = () => Array.from(el.querySelectorAll('.round')).map((r) => `${r.querySelector('.round-name')!.textContent!.trim()} ${r.querySelector('.round-chip')!.textContent!.trim()}`);

  const bronze: VerifyResponse = {
    certification: 'Bronze',
    details: {
      EnterpriseName: 'ACME UNIT 1', UdyogAadharNo: 'UDYAM-UP-29-0003915', Address: 'Plot 4, Kanpur', DateOfCertification: 'December 16, 2026',
      DateOfExpiry: 'December 16, 2031', CertificateNo: '16122026_M000041', CertificationPhase: 'ACTIVE', FirstSurveDueDate: 'January 16, 2027',
      SurveillanceCompletionDate: null, OldSurveillanceDate: null,
    },
    certifiedOn: '2026-12-16', validUpto: '2031-12-16', status: { code: 'ACTIVE' },
    surveillance: [{ round: 1, due: '2027-01-16', completedOn: null }, { round: 2, due: '2028-09-16', completedOn: null }],
  };

  it('shows an active certificate: green badge, unit, certificate and every surveillance round of the schedule', async () => {
    await open('BC', 'P12abcd', bronze);
    expect(el.querySelector('.cert-title')!.textContent).toContain('Bronze Certificate');
    expect(el.querySelector('.pill-active')!.textContent).toContain('Active');
    expect(text()).toContain('This certificate is valid up to 16 December 2031.');
    expect(facts()).toEqual(expect.arrayContaining(['Unit Name: ACME UNIT 1', 'Udyam Registration No.: UDYAM-UP-29-0003915',
      'Certificate No.: 16122026_M000041', 'Date of Certification: 16 December 2026', 'Valid up to: 16 December 2031']));
    expect(rounds()).toEqual(['Surveillance 1 Due by 16 January 2027', 'Surveillance 2 Due by 16 September 2028']);
    expect(el.querySelector('.reason')).toBeNull();
    expect(text()).not.toContain('MobileNo');
  });

  it('shows a suspension with its reason and day', async () => {
    await open('sc', 'P13abcd', { ...bronze, certification: 'Silver',
      status: { code: 'SUSPENDED', since: '2028-05-16', reason: 'Surveillance 1 was due by 16 April 2028 and was not applied for.' } });
    expect(el.querySelector('.pill-suspended')!.textContent).toContain('Suspended');
    expect(el.querySelector('.reason-title')!.textContent).toContain('Reason for suspension');
    expect(el.querySelector('.reason-text')!.textContent).toContain('Surveillance 1 was due by 16 April 2028 and was not applied for.');
    expect(el.querySelector('.reason-on')!.textContent).toContain('Suspended on 16 May 2028');
    expect(rounds().length).toBe(2);
  });

  it('shows a withdrawal with its reason, and only the surveillance done', async () => {
    await open('gc', 'P14wxyz', { ...bronze, certification: 'Gold',
      status: { code: 'WITHDRAWN', since: '2028-07-20', reason: 'The surveillance assessment was rejected: its non-conformities were not closed in time.' },
      surveillance: [{ round: 1, due: '2027-01-16', completedOn: '2027-01-10' }, { round: 2, due: '2028-09-16', completedOn: null }] });
    expect(el.querySelector('.pill-withdrawn')!.textContent).toContain('Withdrawn');
    expect(el.querySelector('.reason-title')!.textContent).toContain('Reason for withdrawal');
    expect(el.querySelector('.reason-on')!.textContent).toContain('Withdrawn on 20 July 2028');
    expect(rounds()).toEqual(['Surveillance 1 Completed on 10 January 2027']);
  });

  it('words a suspension known only from its mail, and one without any record', async () => {
    await open('bc', 'P12abcd', { ...bronze, status: { code: 'SUSPENDED', since: '2028-05-16', round: 2 } });
    expect(el.querySelector('.reason-text')!.textContent).toContain('Surveillance 2 was not applied for by its due date.');
    await open('bc', 'P12abce', { ...bronze, status: { code: 'WITHDRAWN' } });
    expect(el.querySelector('.reason-text')!.textContent).toContain('The reason is not recorded on the portal.');
    expect(el.querySelector('.reason-on')).toBeNull();
  });

  it('shows an expired certificate in grey without surveillance to come', async () => {
    await open('bc', 'P12abcd', { ...bronze, status: { code: 'EXPIRED', since: '2031-12-16' } });
    expect(el.querySelector('.pill-expired')!.textContent).toContain('Expired');
    expect(text()).toContain('This certificate expired on 16 December 2031.');
    expect(el.querySelector('.rounds')).toBeNull();
  });

  it('says that the unit has shifted (2027-01-02, rules 103 / 110)', async () => {
    await open('bc', 'P12abcd', { ...bronze, status: { code: 'SHIFTED', since: '2027-01-02' } });
    expect(el.querySelector('.pill-withdrawn')!.textContent).toContain('Unit shifted');
    expect(text()).toContain('This certificate is not valid at this address.');
    expect(el.querySelector('.reason-title')).toBeNull();
  });

  it('shows an upgraded certificate and a renewed one', async () => {
    await open('sc', 'P13abcd', { ...bronze, certification: 'Silver', status: { code: 'UPGRADED', since: '2027-11-02', upgradedTo: 'Gold' } });
    expect(el.querySelector('.pill-upgraded')!.textContent).toContain('Upgraded');
    expect(text()).toContain('The unit has moved up to Gold certification');
    expect(el.querySelector('.info-note')!.textContent).toContain('Gold certified on 2 November 2027.');
    await open('gc', 'P14wxyz', { ...bronze, certification: 'Gold', renewal: { certified: true, certificateNo: '02112029_9', certifiedOn: '2029-11-02' } });
    expect(el.querySelector('.info-note')!.textContent).toContain('Renewed: certificate No. 02112029_9 was issued on 2 November 2029.');
  });

  it('reads an older answer (the procedure row only)', async () => {
    await open('gc', 'P14wxyz', {
      certification: 'Gold',
      details: { EnterpriseName: 'ACME', CertificationPhase: 'ACTIVE', DateOfExpiry: 'May 1, 2027', SurveillanceCompletionDate: 'May 1, 2026', OldSurveillanceDate: 'May 1, 2025' },
    });
    expect(el.querySelector('.pill-active')).toBeTruthy();
    expect(rounds()).toEqual(['Surveillance 1 Completed on May 1, 2025', 'Surveillance 2 Completed on May 1, 2026']);
    expect(facts()).toContain('Valid up to: May 1, 2027');
  });

  it('shows a pledge certificate', async () => {
    await open('pc', 'Q1', { certification: 'Pledge', details: { EnterpriseName: 'ACME', DateOfPledge: 'May 1, 2024', CertificateNo: 'P-1' } });
    expect(el.querySelector('.cert-title')!.textContent).toContain('ZED Pledge');
    expect(facts()).toContain('Date of Pledge: May 1, 2024');
    expect(el.querySelector('.badge-pill')).toBeNull();
    expect(text()).not.toContain('Valid up to');
  });

  it('prints the page', async () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    await open('BC', 'P12abcd', bronze);
    (el.querySelector('.card-foot button') as HTMLButtonElement).click();
    expect(print).toHaveBeenCalled();
  });

  it('refuses a malformed link without calling the API', async () => {
    await open('qc', 'P12abcd');
    await open('bc', "P1'--");
    expect(el.querySelector('.notice')!.textContent).toContain('Invalid verification link.');
  });

  it('shows the message for an unknown code', async () => {
    await open('sc', 'nope');
    http.expectOne('/api/verify/sc/nope').flush({ title: 'No certificate was found for this code.' }, { status: 404, statusText: 'Not Found' });
    await settle(fixture);
    expect(el.querySelector('.notice')!.textContent).toContain('No certificate was found for this code.');
  });
});

describe('VERIFY_ROUTES', () => {
  const seg = (...p: string[]) => p.map((s) => new UrlSegment(s, {}));
  const [verify, report, surveillance, consultancy] = VERIFY_ROUTES;

  it('matches the QR code addresses in any case', () => {
    const m = verify.matcher!(seg('Verify', 'BC', 'P12abcd'), null!, verify)!;
    expect(m.posParams!['type'].path).toBe('BC');
    expect(m.posParams!['code'].path).toBe('P12abcd');
    expect(verify.matcher!(seg('verify', 'gc', 'x'), null!, verify)).toBeTruthy();
    expect(verify.matcher!(seg('verify', 'gc'), null!, verify)).toBeNull();
    expect(verify.matcher!(seg('msme', 'gc', 'x'), null!, verify)).toBeNull();
  });

  it('matches the old report address', () => {
    const m = report.matcher!(seg('SA', 'ReportSummary', 'ZEDMSME000001'), null!, report)!;
    expect(m.posParams!['id'].path).toBe('ZEDMSME000001');
    expect(report.matcher!(seg('sa', 'summary1', 'ZEDMSME000001'), null!, report)).toBeNull();
  });

  it('matches the old surveillance and consultancy report addresses', () => {
    const m = surveillance.matcher!(seg('surveillance', 'SA', 'ReportSummary', 'ZEDMSME000001'), null!, surveillance)!;
    expect(m.posParams!['id'].path).toBe('ZEDMSME000001');
    expect(surveillance.data).toEqual({ system: 'surveillance' });
    expect(consultancy.matcher!(seg('Consultancy', 'sa', 'reportsummary', 'ZEDMSME000001'), null!, consultancy)).toBeTruthy();
    expect(consultancy.data).toEqual({ system: 'consultancy' });
    expect(consultancy.matcher!(seg('surveillance', 'SA', 'ReportSummary', 'ZEDMSME000001'), null!, consultancy)).toBeNull();
    expect(surveillance.matcher!(seg('SA', 'ReportSummary', 'ZEDMSME000001'), null!, surveillance)).toBeNull();
  });
});

describe('LegacyReportRedirect', () => {
  let opened: string[];
  let user: { userId: string; roleId: number } | null;
  let navigated: string[];

  async function run(id: string, certification: string, system?: 'surveillance' | 'consultancy', milestone?: string) {
    opened = [];
    navigated = [];
    await TestBed.configureTestingModule({
      imports: [LegacyReportRedirect],
      providers: [
        provideRouter([]),
        { provide: OPEN_FILE, useValue: (url: string) => opened.push(url) },
        { provide: AuthService, useValue: { ensureLoaded: () => Promise.resolve(), currentUser: () => user } },
      ],
    }).compileComponents();
    const router = TestBed.inject(Router);
    vi.spyOn(router, 'navigateByUrl').mockImplementation(async (u) => { navigated.push(String(u)); return true; });
    const fixture = TestBed.createComponent(LegacyReportRedirect);
    fixture.componentRef.setInput('id', id);
    fixture.componentRef.setInput('certification', certification);
    if (system) fixture.componentRef.setInput('system', system);
    if (milestone) fixture.componentRef.setInput('milestone', milestone);
    await settle(fixture);
    return fixture.nativeElement as HTMLElement;
  }

  it('opens the MSME report page, a rejected record included (2026-11-15)', async () => {
    user = { userId: 'ZEDMSME000001', roleId: 5 };
    await run('ZEDMSME000001', 'bronze');
    expect(opened).toEqual([]);
    expect(navigated).toEqual(['/msme/report/assessment/Bronze']);
    TestBed.resetTestingModule();
    await run('ZEDMSME000001_D_45', 'Bronze');
    expect(opened).toEqual([]);
    expect(navigated).toEqual(['/msme/report/assessment/Bronze?record=ZEDMSME000001_D_45']);
  });

  it('opens the staff report for staff and sends visitors to the login page', async () => {
    user = { userId: 'ADMIN1', roleId: 7 };
    await run('ZEDMSME000001', 'Gold');
    expect(navigated).toEqual(['/staff/report/assessment/Gold/ZEDMSME000001']);
    TestBed.resetTestingModule();
    await run('ZEDMSME000001_D_45', 'Gold');
    expect(opened).toEqual([]);
    expect(navigated).toEqual(['/staff/report/assessment/Gold/ZEDMSME000001_D_45']);
    TestBed.resetTestingModule();
    user = null;
    await run('ZEDMSME000001', 'Gold');
    expect(opened).toEqual([]);
    expect(navigated).toEqual(['/msme/login']);
  });

  it('opens the surveillance report drawn by this portal', async () => {
    user = { userId: 'ZEDMSME000001', roleId: 5 };
    await run('ZEDMSME000001', 'gold', 'surveillance');
    expect(navigated).toEqual(['/msme/report/surveillance/Gold']);
    TestBed.resetTestingModule();
    user = { userId: 'ADMIN1', roleId: 7 };
    await run('ZEDMSME000001', 'Gold', 'surveillance');
    expect(opened).toEqual(['/surveillance/staff/report/surveillance/Gold/ZEDMSME000001']);
  });

  it('opens the handholding milestone report and checks the milestone', async () => {
    user = { userId: 'ZEDMSME000001', roleId: 5 };
    await run('ZEDMSME000001', 'Silver', 'consultancy', '2');
    expect(navigated).toEqual(['/msme/report/milestone/Silver?milestone=2']);
    TestBed.resetTestingModule();
    user = { userId: 'AGENCY1', roleId: 2 };
    await run('ZEDMSME000001', 'Gold', 'consultancy', '3');
    expect(opened).toEqual(['/Consultancy/staff/report/milestone/Gold/ZEDMSME000001?milestone=3']);
    TestBed.resetTestingModule();
    user = { userId: 'ZEDMSME000001', roleId: 5 };
    const el = await run('ZEDMSME000001', 'Silver', 'consultancy', '4');
    expect(opened).toEqual([]);
    expect(el.textContent).toContain('This report link is not valid.');
    TestBed.resetTestingModule();
    const other = await run('ZEDMSME000002', 'Silver', 'consultancy', '1');
    expect(opened).toEqual([]);
    expect(other.textContent).toContain('This report link is not valid.');
  });

  it('refuses an invalid link', async () => {
    user = { userId: 'ZEDMSME000001', roleId: 5 };
    const el = await run('../x', 'Bronze');
    expect(opened).toEqual([]);
    expect(el.textContent).toContain('This report link is not valid.');
  });
});

