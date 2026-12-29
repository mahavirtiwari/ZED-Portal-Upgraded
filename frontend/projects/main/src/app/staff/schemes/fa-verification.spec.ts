import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { StaffRole } from '../staff-menu';
import { ToastService } from '../toast';
import { FaApplication } from './fa.api';
import { FaVerificationPage } from './fa-verification';

describe('FaVerificationPage', () => {
  let fixture: ComponentFixture<FaVerificationPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const Zed = 'ZEDMSME000010';
  const base = `/api/staff/schemes/fa/${Zed}`;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const doc = (id: number, photoType: string, extra: Record<string, unknown> = {}) => ({
    id, photoType, name: null, timeStamp: '01-01-2026', isPdf: true, url: `${base}/Bronze/documents/${id}`, opened: false,
    isVerified: null, sourceOfValidation: null, assessorRemarks: null, screenshots: [], ...extra,
  });

  const app = (extra: Partial<FaApplication> = {}): FaApplication => ({
    certification: 'Bronze',
    details: { VerificationStatus: 2, IsApproved: null, CategoryOfCertificate: 'Quality', AccountNo: '123456789012', IfscCode: 'SBIN0001234', BranchAddress: 'MG Road', BankName: 'SBI' },
    documents: [doc(1, 'Copy of Certificate'), doc(2, 'Copy of Invoice', { isPdf: false })],
    canValidate: true, canDecide: false, canEditAccount: true,
    ...extra,
  });

  const button = (label: string) =>
    [...el.querySelectorAll('button, a')].filter((b) => b.textContent!.replace(/\s+/g, ' ').trim() === label) as HTMLElement[];

  async function create(roleId: number) {
    await TestBed.configureTestingModule({
      imports: [FaVerificationPage],
      providers: [
        provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ zedId: Zed }), queryParamMap: convertToParamMap({ certification: 'Bronze' }) } } },
      ],
    }).compileComponents();
    TestBed.inject(AuthService).setUser({ userId: 'DA1', userName: 'Assessor', roleId, role: 'x', subRoles: ['FinancialVerification'] });
    fixture = TestBed.createComponent(FaVerificationPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  afterEach(() => http.verify());

  it('shows at the invoice number where else the bill was used', async () => {
    await create(StaffRole.DesktopAssessor);
    http.expectOne(base).flush([app({ registeredOn: '2025-03-04', billUsedIn: [{ applicationId: 41, certificateNo: 'QMS-9', billDate: '05/11/2025', amount: 125000 }] })]);
    await settle();
    const notes = el.querySelectorAll('zed-bill-used');
    expect(notes.length).toBe(1);
    expect(notes[0].closest('tr')!.previousElementSibling!.querySelector('td')!.textContent).toBe('Invoice/Bill No.');
    expect(notes[0].textContent).toContain('Bill date: 05/11/2025');
    expect(notes[0].textContent).toContain('Amount: Rs. 1,25,000');
    // 2026-12-29: the registration day at the date of issue and at the invoice date.
    expect([...el.querySelectorAll('zed-registered-on')].map((d) => d.textContent!.includes('Unit registered in ZED: 04 Mar 2025'))).toEqual([true, true]);
  });

  it('shows documents through the API and offers validation only after a document is opened', async () => {
    await create(StaffRole.DesktopAssessor);
    http.expectOne(base).flush([app()]);
    await settle();

    expect(el.textContent).toContain('Certification Details');
    expect(el.textContent).toContain('Quality');
    const view = button('View')[0] as HTMLAnchorElement;
    expect(view.getAttribute('href')).toBe(`${base}/Bronze/documents/1`);
    expect(button('Validate').length).toBe(0);

    view.addEventListener('click', (e) => e.preventDefault());
    view.click();
    await settle();
    expect(button('Validate').length).toBe(1);

    button('Validate')[0].click();
    await settle();
    (el.querySelector('input[value="Yes"]') as HTMLInputElement).dispatchEvent(new Event('change'));
    await settle();
    // The certificate needs a source and a screenshot.
    button('Submit')[0].click();
    await settle();
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('source of validation');

    const source = el.querySelector('#faSource') as HTMLInputElement;
    source.value = 'Certification body portal';
    source.dispatchEvent(new Event('input'));
    const input = el.querySelector('#faShot') as HTMLInputElement;
    const file = new File(['%PDF-1.4'], 'shot.pdf', { type: 'application/pdf' });
    Object.defineProperty(input, 'files', { value: [file] });
    input.dispatchEvent(new Event('change'));
    await settle();
    button('Submit')[0].click();
    await settle();

    const req = http.expectOne(`${base}/Bronze/documents/1/validation`);
    const body = req.request.body as FormData;
    expect(body.get('isVerified')).toBe('Yes');
    expect(body.get('sourceOfValidation')).toBe('Certification body portal');
    expect((body.get('file') as File).name).toBe('shot.pdf');
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    req.flush({ message: 'Saved.' });
    await settle();
    http.expectOne(base).flush([app()]);
    await settle();
    expect(toast).toHaveBeenCalledWith('Saved.');
  });

  it('refuses screenshots that are too large before uploading', async () => {
    await create(StaffRole.DesktopAssessor);
    http.expectOne(base).flush([app({ documents: [doc(1, 'Copy of Certificate', { opened: true })] })]);
    await settle();
    button('Validate')[0].click();
    await settle();
    (el.querySelector('input[value="Yes"]') as HTMLInputElement).dispatchEvent(new Event('change'));
    await settle();
    const input = el.querySelector('#faShot') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.pdf')] });
    input.dispatchEvent(new Event('change'));
    await settle();
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('less than 2 MB');
  });

  it('lays out the expenditure rows and labels as the old page', async () => {
    await create(StaffRole.Agency);
    http.expectOne(base).flush([app({ canValidate: false, details: { VerificationStatus: 3, AmountPaid: '5000', EligibleAmount: '4000', AnyOtherInformation: 'None' } })]);
    await settle();
    const labels = [...el.querySelectorAll('td.w-50')].map((td) => td.textContent!.trim());
    expect(labels).toContain('Any other information related to this certificate');
    const ca = labels.indexOf('CA certificate of expenditure (Optional)');
    expect(ca).toBeGreaterThan(-1);
    expect(labels[ca + 1]).toBe('Invoice Copy');
    const valueOf = (label: string) => [...el.querySelectorAll('tr')].find((tr) => tr.querySelector('td')?.textContent?.trim() === label)!
      .querySelectorAll('td')[1].textContent!.trim();
    expect(valueOf('Amount Paid(Rs.)')).toBe('Rs.5000');
    expect(valueOf('Eligible Financial Assistance(Rs.)')).toBe('Rs.4000');
  });

  it('accepts straight away, as the old page did', async () => {
    await create(StaffRole.Agency);
    http.expectOne(base).flush([app({ canValidate: false, canDecide: true, canEditAccount: false, details: { VerificationStatus: 3, IsApproved: 1 } })]);
    await settle();
    expect(button('Edit Account Details').length).toBe(0);

    button('Accept')[0].click();
    await settle();
    expect(el.querySelector('#decisionTitle')).toBeNull();
    const req = http.expectOne(`${base}/Bronze/decision`);
    expect(req.request.body).toEqual({ decision: 'approve', comments: '' });
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    req.flush({ message: 'Application approved.' });
    await settle();
    http.expectOne(base).flush([app({ canValidate: false, canDecide: false, details: { VerificationStatus: 4, IsApproved: 1 } })]);
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Accepted');
    expect(toast).toHaveBeenCalledWith('Application approved.');
  });

  it('rejects only after the comments and the confirmation', async () => {
    await create(StaffRole.DesktopAssessor);
    http.expectOne(base).flush([app({ canValidate: false, canDecide: true, canEditAccount: false })]);
    await settle();

    button('Reject')[0].click();
    await settle();
    expect(el.querySelector('#decisionTitle')!.textContent!.trim()).toBe('Confirm Final Submit');
    const submit = button('Submit')[0] as HTMLButtonElement;
    expect(submit.disabled).toBe(true);
    expect(el.querySelector('label[for="faConfirm"] [data-key="staff.schemes.faVerification.dataCorrect.checkbox"]')).not.toBeNull();
    const confirm = el.querySelector('#faConfirm') as HTMLInputElement;
    confirm.checked = true;
    confirm.dispatchEvent(new Event('change'));
    await settle();
    (button('Submit')[0] as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('enter the comments');

    const comments = el.querySelector('#faComments') as HTMLTextAreaElement;
    comments.value = 'Invoice does not match';
    comments.dispatchEvent(new Event('input'));
    await settle();
    (button('Submit')[0] as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne(`${base}/Bronze/decision`);
    expect(req.request.body).toEqual({ decision: 'reject', comments: 'Invoice does not match' });
    req.flush({ message: 'Application rejected.' });
    await settle();
    http.expectOne(base).flush([app({ canValidate: false, canDecide: false, details: { VerificationStatus: 5, IsApproved: 2 } })]);
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Rejected');
  });

  it('edits the reimbursement account when allowed', async () => {
    await create(StaffRole.MasterAdmin);
    http.expectOne(base).flush([app({ canValidate: false, details: { VerificationStatus: 4, AccountNo: '123456789012', IfscCode: 'SBIN0001234', BranchAddress: 'MG Road', BankName: 'SBI' } })]);
    await settle();
    button('Edit Account Details')[0].click();
    await settle();
    const ifsc = el.querySelector('input[aria-label="IFSC Code"]') as HTMLInputElement;
    ifsc.value = 'HDFC0001234';
    ifsc.dispatchEvent(new Event('input'));
    await settle();
    button('Update Account Details')[0].click();
    await settle();
    const req = http.expectOne(`${base}/Bronze/account`);
    expect(req.request.body).toEqual({ accountNo: '123456789012', ifscCode: 'HDFC0001234', branchAddress: 'MG Road', bankName: 'SBI' });
    req.flush({ title: 'The account details cannot be changed at this stage.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('cannot be changed');
  });

  it('shows the API error when the application is not available', async () => {
    await create(StaffRole.DesktopAssessor);
    http.expectOne(base).flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(el.querySelector('.alert-danger')).not.toBeNull();
  });
});
