import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { SchemeDetailPage } from './scheme-detail';
import { SCHEME_VERIFICATION_ROUTES } from './scheme-verification.routes';
import { SchemeTicksPanel } from './scheme-ticks-panel';

describe('SchemeDetailPage', () => {
  let http: HttpTestingController;
  let harness: RouterTestingHarness;
  let el: HTMLElement;

  const text = (b: Element) => b.textContent!.replace(/\s+/g, ' ').trim();
  const button = (label: string) => [...el.querySelectorAll('button')].find((b) => text(b) === label) as HTMLButtonElement;

  async function settle() {
    harness.detectChanges();
    await new Promise((r) => setTimeout(r));
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const detail = (status: string, actions: Record<string, unknown>) => ({
    application: {
      id: 900, zedId: 'ZEDMSME000020', unitName: 'Acme Castings', unitAddress: null, schemeCode: 'TU_DIRECT', schemeName: 'Technology Upgradation (direct)',
      level: 'Bronze', levelName: 'Bronze', certNo: 'B-1', status, claimAmount: 70000, eligibleAmount: 50000, approvedAmount: null, correctionRound: 1,
      correctionRounds: 2, correctionDays: 30, correctionDueOn: null, submittedOn: '2026-11-18T10:00:00', decidedOn: null,
      holdReason: status === 'OnHold' ? 'Certificate B-1 SUSPENDED (was Verifying)' : null, agency: { userId: 'AG1', name: 'Agency One' },
      assessor: { userId: 'DA1', name: 'Assessor One' }, assessorAcceptedOn: null, allotmentType: 'RoundRobin', reasonForRejection: null, agencyRemarks: null,
      accountNo: null, ifscCode: null, branchAddress: null, bankName: null,
    },
    sections: [{ key: 'items', title: 'Items', repeating: false, items: [{ index: 0, pick: null, pickName: null, fields: [
      { key: 'amount', label: 'Amount', type: 'amount', value: '70000', files: [], path: 'items/0/amount', isClaim: true, check: { status: 'No', remarks: 'Does not match', round: 1, by: 'DA1', on: null } },
    ] }] }],
    totals: { claimed: 70000, verified: 0, eligible: 0, sharePercent: 75, maxAmount: 50000 },
    history: [{ on: '2026-11-19T10:00:00', text: 'Scheme application on hold' }],
    actions: { allot: false, hold: false, respond: false, qc: false, accept: false, check: false, correction: false, reject: false, recommend: false, roundsLeft: 1, checked: 1, checkable: 1, notValid: 1, ...actions },
  });

  afterEach(() => http.verify());

  it('lets the Master Admin resume an application on hold and shows the checks read-only', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'applications/:id', data: { mode: 'admin' }, component: SchemeDetailPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/applications/900', SchemeDetailPage);
    el = harness.routeNativeElement!;
    await settle();
    http.expectOne('/api/staff/scheme-applications/900').flush(detail('OnHold', { hold: true }));
    await settle();

    expect(el.textContent).toContain('On hold: Certificate B-1 SUSPENDED (was Verifying)');
    expect(el.textContent).toContain('Does not match');
    expect(el.querySelectorAll('input[type="radio"]').length).toBe(0);
    expect(el.textContent).toContain('Scheme application on hold');

    button('Resume').click();
    await settle();
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    http.expectOne('/api/staff/scheme-applications/900/resume').flush({ message: 'Application resumed.' });
    await settle();
    http.expectOne('/api/staff/scheme-applications/900').flush(detail('Verifying', {}));
    await settle();
    expect(button('Resume')).toBeUndefined();
  });

  // 2027-01-02 (rule 92, the user).
  it('lets the Master Admin reject an application during verification with a reason', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'applications/:id', data: { mode: 'admin' }, component: SchemeDetailPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/applications/900', SchemeDetailPage);
    el = harness.routeNativeElement!;
    await settle();
    http.expectOne('/api/staff/scheme-applications/900').flush(detail('Verifying', { adminReject: true }));
    await settle();
    button('Reject').click();
    await settle();
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    http.expectNone('/api/staff/scheme-applications/900/reject');
    const reason = el.querySelector('#sd-dialog-text') as HTMLTextAreaElement;
    reason.value = 'The certificate is fake';
    reason.dispatchEvent(new Event('input', { bubbles: true }));
    await settle();
    (el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne('/api/staff/scheme-applications/900/reject');
    expect(req.request.body).toEqual({ reason: 'The certificate is fake' });
    req.flush({ message: 'Application rejected.' });
    await settle();
    http.expectOne('/api/staff/scheme-applications/900').flush(detail('Rejected', {}));
    await settle();
    expect(button('Reject')).toBeUndefined();
  });

  it('lets the agency approve an amount in QC', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: 'qc/:id', data: { mode: 'qc' }, component: SchemeDetailPage }]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/qc/900', SchemeDetailPage);
    el = harness.routeNativeElement!;
    await settle();
    const d = detail('Qc', { qc: true });
    d.totals.eligible = 50000;
    http.expectOne('/api/staff/scheme-verification/agency/900').flush(d);
    await settle();

    button('Approve').click();
    await settle();
    // 2026-12-09: the Admin's incentive agency quality check checklist (Desktop), every item ticked before Approve.
    http.expectOne('/api/staff/submission-checklists/items/incentive-agency-qc?stage=Desktop')
      .flush({ title: 'Incentive agency quality check', items: [{ id: 'checks', text: 'I have reviewed the checks.' }, { id: 'amount', text: 'The amount is within the eligible amount.' }] });
    await settle();
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('Rs. 50,000');
    const amount = el.querySelector('zed-confirm-dialog textarea') as HTMLTextAreaElement;
    amount.value = '45,000';
    amount.dispatchEvent(new Event('input', { bubbles: true }));
    const ok = el.querySelector('zed-confirm-dialog .cd-ok') as HTMLButtonElement;
    await settle();
    const remark = () => el.querySelector('#sd-dialog-text-remark') as HTMLTextAreaElement | null;
    expect(remark()).not.toBeNull();
    // 2027-01-02 (the user, rule 88): the remark box only while the amount is lower than the eligible amount.
    amount.value = '50,000';
    amount.dispatchEvent(new Event('input', { bubbles: true }));
    await settle();
    expect(remark()).toBeNull();
    amount.value = '45,000';
    amount.dispatchEvent(new Event('input', { bubbles: true }));
    await settle();
    (el.querySelector('zed-confirm-dialog [data-check="checks"]') as HTMLInputElement).click();
    await settle();
    expect(ok.disabled).toBe(true);
    (el.querySelector('zed-confirm-dialog [data-check="amount"]') as HTMLInputElement).click();
    await settle();
    expect(ok.disabled).toBe(false);
    ok.click();
    await settle();
    expect(el.querySelector('zed-confirm-dialog')!.textContent).toContain('Please write why the approved amount is lower');
    http.expectNone('/api/staff/scheme-verification/agency/900/approve');
    remark()!.value = 'Transport is not covered';
    remark()!.dispatchEvent(new Event('input'));
    await settle();
    ok.click();
    await settle();
    const approve = http.expectOne('/api/staff/scheme-verification/agency/900/approve');
    expect(approve.request.body).toEqual({ amount: 45000, checklist: ['checks', 'amount'], remarks: 'Transport is not covered' });
    approve.flush({ message: 'Application approved.' });
    await settle();
    http.expectOne('/api/staff/scheme-verification/agency/900').flush(detail('Approved', {}));
    await settle();
  });

  it('exports the routes of the four screens with role guards', () => {
    expect(SCHEME_VERIFICATION_ROUTES.map((r) => r.path)).toEqual(['applications', 'allotment', 'qc', 'verification']);
    // 2026-12-24: the applications have two guards (the role and the menu).
    expect(SCHEME_VERIFICATION_ROUTES.map((r) => r.canActivate?.length)).toEqual([2, 1, 1, 1]);
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });

  it('opens the scheme ticks on demand and saves them', async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(SchemeTicksPanel);
    fixture.componentRef.setInput('kind', 'assessors');
    fixture.componentRef.setInput('userId', 'DA1');
    fixture.detectChanges();
    await fixture.whenStable();
    el = fixture.nativeElement;
    // Nothing is loaded until it is opened.
    http.expectNone('/api/staff/users/assessors/DA1/schemes');
    ([...el.querySelectorAll('button')].find((b) => text(b) === 'Show') as HTMLButtonElement).click();
    fixture.detectChanges();
    http.expectOne('/api/staff/users/assessors/DA1/schemes').flush({
      userId: 'DA1', userName: 'Assessor One', canEdit: true,
      schemes: [{ code: 'TU_DIRECT', name: 'Technology Upgradation (direct)', desktop: false, onsite: false, canDesktop: true, canOnsite: false }],
    });
    await fixture.whenStable();
    fixture.detectChanges();
    const boxes = el.querySelectorAll('input[type="checkbox"]') as NodeListOf<HTMLInputElement>;
    expect(boxes[1].disabled).toBe(true);
    boxes[0].click();
    fixture.detectChanges();
    ([...el.querySelectorAll('button')].find((b) => text(b) === 'Save schemes') as HTMLButtonElement).click();
    const save = http.expectOne('/api/staff/users/assessors/DA1/schemes');
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toEqual({ ticks: [{ code: 'TU_DIRECT', desktop: true, onsite: false }] });
    save.flush({ message: 'Scheme verification saved.' });
  });

  // 2026-12-30 (old-versus-new rule 50)
  it('shows the source, the screenshots, the remark and the opening under a document; only a web address is a link', async () => {
    const url = '/api/staff/scheme-applications/900';
    const show = async (source: string) => {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [provideRouter([{ path: 'applications/:id', data: { mode: 'admin' }, component: SchemeDetailPage }]), provideHttpClient(), provideHttpClientTesting()],
      });
      http = TestBed.inject(HttpTestingController);
      harness = await RouterTestingHarness.create();
      await harness.navigateByUrl('/applications/900', SchemeDetailPage);
      el = harness.routeNativeElement!;
      await settle();
      const d = detail('Qc', {});
      (d.sections[0].items[0].fields as unknown[]).push({
        key: 'copy', label: 'Copy of Certificate', type: 'document', value: null, path: 'items/0/copy', isClaim: false, openFirst: true, isCertificate: true,
        files: [{ name: 'c.pdf', url: `${url}/files/c.pdf`, isPdf: true, openedOn: '2026-12-30T10:15:00' }],
        check: { status: 'Yes', remarks: 'Matches', round: 0, by: 'DA1', on: null, source, screenshots: [{ name: 's1.png', url: `${url}/screenshots/s1.png`, isPdf: false }] },
      });
      http.expectOne(url).flush(d);
      await settle();
      return el.querySelector(`a[href="${url}/files/c.pdf"]`)!.closest('tr')!;
    };
    const row = await show('https://www.bis.gov.in/check');
    expect(text(row)).toContain('Opened on 30 Dec 2026, 10:15');
    expect(text(row)).toContain('Source of Validation: https://www.bis.gov.in/check');
    expect(text(row)).toContain('Remarks: Matches');
    const link = row.querySelector('[data-source] a') as HTMLAnchorElement;
    expect([link.getAttribute('href'), link.rel]).toEqual(['https://www.bis.gov.in/check', 'noopener noreferrer']);
    expect(row.querySelector(`a[href="${url}/screenshots/s1.png"]`)).not.toBeNull();

    for (const plain of ['BIS website', 'javascript:alert(1)', 'ftp://bis.gov.in/x']) {
      const r = await show(plain);
      expect(text(r)).toContain(plain);
      expect(r.querySelector('[data-source] a')).toBeNull();
    }
  });
});
