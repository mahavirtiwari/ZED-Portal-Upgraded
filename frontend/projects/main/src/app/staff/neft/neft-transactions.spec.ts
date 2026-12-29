import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { ToastService } from '../toast';
import { NeftTransactionsPage } from './neft-transactions';

describe('NeftTransactionsPage', () => {
  let fixture: ComponentFixture<NeftTransactionsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const tx = (id: number, extra: Record<string, unknown> = {}) => ({
    TransactionId: id, ZedId: `ZEDMSME0000${id}`, PUnitName: `Unit ${id}`, CategoryOfCertificate: 'Quality', AmountPaid: '50000',
    AccountNo: '123456789012', IfscCode: 'SBIN0001234', BranchAddress: 'MG Road', ApproverReferenceNo: null, ApproverAmount: null,
    ApproverDateOfReceiptOfPayment: null, Comments: null, ...extra,
  });

  const button = (label: string) =>
    [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === label) as HTMLButtonElement | undefined;

  async function type(selector: string, value: string) {
    const input = el.querySelector(selector) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  }

  async function create(list: string) {
    await TestBed.configureTestingModule({
      imports: [NeftTransactionsPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { data: { list } } } }],
    }).compileComponents();
    fixture = TestBed.createComponent(NeftTransactionsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  afterEach(() => http.verify());

  it('shows at the bill number where else the bill was used', async () => {
    await create('new');
    http.expectOne((r) => r.url === '/api/staff/neft/transactions').flush({ transactions: [
      tx(11, { InvoiceNo: 'OLD-1', RegisteredOn: '2025-03-04', BillUsedIn: [{ applicationId: 41, certificateNo: 'QMS-9', billDate: '2026-11-05', amount: 125000 }] }),
      tx(12, { SchemeCode: 'FA', SchemeName: 'Financial Assistance', ClaimDetails: ['Certificate No.: C-2', 'Invoice/Bill No.: INV-7'],
        RegisteredOn: '2026-01-05', ClaimDates: [{ label: 'Invoice/Bill Date', date: '2026-11-05' }],
        ClaimDetailUses: [[], [{ applicationId: 42, certificateNo: null, billDate: null, amount: null }]] }),
      tx(13, { InvoiceNo: 'OLD-2' }),
    ] });
    await settle();
    // On its own line under the transaction it belongs to.
    const all = [...el.querySelectorAll('tbody tr')];
    expect(all.map((r) => r.classList.contains('nf-used'))).toEqual([false, true, false, true, false]);
    const rows = [all[1], all[3]].map((r) => [...r.querySelectorAll('zed-bill-used')]);
    expect(rows.map((r) => r.length)).toEqual([1, 1]);
    expect(rows[0][0].previousElementSibling!.textContent).toBe('OLD-1');
    expect(rows[0][0].textContent).toContain('application no. 41 (certificate no. QMS-9)');
    expect(rows[1][0].previousElementSibling!.textContent).toBe('Invoice/Bill No.: INV-7');
    // 2026-12-29: the unit's registration day beside the dates.
    const days = [...el.querySelectorAll('zed-registered-on')].map((d) => d.textContent!.replace(/\s+/g, ' ').trim());
    expect(days).toEqual(['Unit registered in ZED: 04 Mar 2025Claim sent before the registration date rule', 'Unit registered in ZED: 05 Jan 2026']);
    expect(el.querySelectorAll('zed-registered-on')[1].previousElementSibling!.textContent).toBe('Invoice/Bill Date: 05 Nov 2026');
    expect(rows[1][0].textContent!.replace(/\s+/g, ' ').trim()).toBe('This bill number was also used in application no. 42.');
  });

  it('lists new transactions and approves one with the payment details', async () => {
    await create('new');
    const req = http.expectOne((r) => r.url === '/api/staff/neft/transactions');
    expect(req.request.params.get('list')).toBe('new');
    req.flush({ transactions: [tx(11), tx(12)] });
    await settle();

    expect(el.querySelector('h2')!.textContent).toContain('New Transactions');
    expect(el.querySelectorAll('tbody tr').length).toBe(2);
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');

    (el.querySelectorAll('tbody tr button')[0] as HTMLButtonElement).click();
    await settle();
    expect((el.querySelector('#neftZedId') as HTMLInputElement).value).toBe('ZEDMSME000011');

    // Required fields are checked before calling the API.
    button('Submit')!.click();
    await settle();
    http.expectNone('/api/staff/neft/transactions/11/approve');
    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('Please enter all the required details.');

    await type('#neftDate', '2026-01-05');
    await type('#neftRef', ' UTR123 ');
    await type('#neftAmount', '40000');
    button('Submit')!.click();
    await settle();

    const approve = http.expectOne('/api/staff/neft/transactions/11/approve');
    expect(approve.request.method).toBe('POST');
    expect(approve.request.body).toEqual({ zedId: 'ZEDMSME000011', dateOfReceiptOfPayment: '2026-01-05', referenceNo: 'UTR123', amount: '40000' });
    approve.flush({ message: 'Transaction Approved.' });
    await settle();

    expect(el.querySelector('.modal')).toBeNull();
    expect(toast).toHaveBeenCalledWith('Transaction Approved.', 'ZEDMSME000011');
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
  });

  it('tells two scheme claims of one unit apart: scheme, transaction, level, claim and approved amount', async () => {
    await create('new');
    http.expectOne((r) => r.url === '/api/staff/neft/transactions').flush({ transactions: [
      tx(2, { ZedId: 'ZEDMSME998201', SchemeCode: 'TU_DIRECT', SchemeName: 'Technology Upgradation', CertificationType: 'Gold',
        ApprovedAmount: 31000, ClaimDetails: ['Invoice number: INV-77'], CategoryOfCertificate: null, AmountPaid: null }),
      tx(3, { ZedId: 'ZEDMSME998201', SchemeCode: 'FA', SchemeName: 'Financial Assistance', CertificationType: 'Gold', ApprovedAmount: 12000 }),
    ] });
    await settle();
    const rows = [...el.querySelectorAll('tbody tr')];
    expect(rows[0].textContent).toContain('Technology Upgradation');
    expect(rows[0].textContent).toContain('Transaction 2');
    expect(rows[0].textContent).toContain('Gold');
    expect(rows[0].textContent).toContain('Invoice number: INV-77');
    expect(rows[0].textContent).toContain('Approved: 31000');
    expect(rows[1].textContent).toContain('Financial Assistance');
    expect(rows[1].textContent).toContain('Transaction 3');

    (rows[0].querySelector('button') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.nf-pop-sub')!.textContent).toContain('Technology Upgradation · Transaction 2');
    expect(el.textContent).toContain('Technology Upgradation: up to 31000, the amount its agency approved.');
  });

  it('keeps the dialog open with the API message when the approval is refused', async () => {
    await create('new');
    http.expectOne((r) => r.url === '/api/staff/neft/transactions').flush({ transactions: [tx(11)] });
    await settle();
    (el.querySelector('tbody tr button') as HTMLButtonElement).click();
    await settle();
    await type('#neftDate', '2026-01-05');
    await type('#neftRef', 'UTR1');
    await type('#neftAmount', '90000');
    button('Submit')!.click();
    await settle();
    http.expectOne('/api/staff/neft/transactions/11/approve')
      .flush({ title: 'The amount cannot be more than the amount paid by the unit (Rs. 50000).' }, { status: 400, statusText: 'Bad Request' });
    await settle();

    expect(el.querySelector('.modal .alert-danger')!.textContent).toContain('amount paid by the unit');
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
  });

  it('shows approved transactions with the approver details and no actions', async () => {
    await create('approved');
    const req = http.expectOne((r) => r.url === '/api/staff/neft/transactions');
    expect(req.request.params.get('list')).toBe('approved');
    req.flush({ transactions: [tx(14, { ApproverReferenceNo: 'UTR9', ApproverAmount: 40000, ApproverDateOfReceiptOfPayment: '05 Jan 2026' }),
      tx(15, { ApproverReferenceNo: 'UTR10', ApproverAmount: 1000, ApproverDateOfReceiptOfPayment: '2026-11-27T00:00:00' })] });
    await settle();

    expect(el.querySelector('h2')!.textContent).toContain('Approved Transactions');
    expect(el.querySelector('tbody')!.textContent).toContain('UTR9');
    expect(el.querySelector('tbody')!.textContent).toContain('05 Jan 2026');
    // 2026-11-27: a database datetime shows as a date.
    expect(el.querySelector('tbody')!.textContent).toContain('27-11-2026');
    expect(el.querySelector('tbody')!.textContent).not.toContain('T00:00:00');
    expect(button('Approve')).toBeUndefined();
  });

  it('shows rejected transactions with the columns of the old Rejected Transaction page', async () => {
    await create('rejected');
    http.expectOne((r) => r.url === '/api/staff/neft/transactions').flush({
      transactions: [tx(15, {
        EnterpriseName: 'Acme', UdyogAadharNo: 'UDYAM-UP-01', TotalEmp: 12, Gender: 'Male', SocialCategoryName: 'General', IsCouponUsed: true,
        GstinNumber: '09ABCDE1234F1Z5', TanNumber: 'DELA12345B', UtrNumber: 'UTR42', Comments: 'Bank details mismatch',
      })],
    });
    await settle();
    expect([...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim())).toEqual([
      'ZED ID', 'Unit Name', 'UAM / Udyam Number', 'Total Employees', 'Gender and Social category', 'Coupon', 'GSTIN / TAN', 'Amount Paid',
      'UTR Number', 'Reason for Rejection',
    ]);
    const cells = [...el.querySelectorAll('tbody td')].map((td) => td.textContent!.replace(/\s+/g, ' ').trim());
    expect(cells).toEqual([
      'ZEDMSME000015', 'Unit 15', 'UDYAM-UP-01', '12', 'MaleGeneral', 'Yes', '09ABCDE1234F1Z5 DELA12345B', '50000', 'UTR42', 'Bank details mismatch',
    ]);
    expect(button('Approve')).toBeUndefined();
  });

  it('shows "No Data" and API errors', async () => {
    await create('rejected');
    http.expectOne((r) => r.url === '/api/staff/neft/transactions').flush({ title: 'Failed' }, { status: 500, statusText: 'Error' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Failed');
    expect(el.querySelector('.no-data')).not.toBeNull();
  });
});
