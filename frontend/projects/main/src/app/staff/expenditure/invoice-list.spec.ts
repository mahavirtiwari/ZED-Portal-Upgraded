import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { STAFF_SYSTEM } from '../staff-menu';
import { TableExport } from '../table-export';
import { Invoice, InvoiceDetail, InvoicePage } from './expenditure.api';
import { InvoiceList, differenceText, fyMonths } from './invoice-list';
import { istDate } from './invoice-timeline';

const invoice = (id: number, extra: Partial<Invoice> = {}): Invoice => ({
  id, partyId: 'ZEDAA0080', partyName: 'Mahavir Agency', month: '2026-11', monthLabel: 'Nov 2026', invoiceNo: 'MA/26-27/0' + id, invoiceDate: '2026-12-05',
  invoiceAmount: 495600, portalCompleted: 41, portalRejected: 0, portalSurveillance: 0, portalMilestones: 0, portalCases: 41, portalAmount: 420000,
  gstPercent: 18, portalTotal: 495600, difference: 0, status: 'Submitted', remarks: null, submittedOn: null, reviewedBy: null, reviewedOn: null,
  erpExport: null, canReview: true, ...extra,
});

const page = (extra: Partial<InvoicePage> = {}): InvoicePage => ({
  rows: [
    { invoice: invoice(31), waitDays: 9, resubmitted: false },
    { invoice: invoice(118, { invoiceNo: 'QA/INV/2026/118', partyName: 'QCI Agency', partyId: 'ZEDAA0082', invoiceAmount: 212400, portalTotal: 200600, difference: 11800 }),
      waitDays: 11, resubmitted: true },
    { invoice: invoice(88, { status: 'Returned', remarks: 'Wrong GSTIN on the invoice', canReview: false, monthLabel: 'Oct 2026' }), waitDays: null, resubmitted: false },
    { invoice: invoice(10, { status: 'Approved', canReview: false, monthLabel: 'Oct 2026' }), waitDays: null, resubmitted: false },
  ],
  total: 148, page: 1, pageSize: 25,
  counts: { all: 148, toReview: 6, returned: 2, approved: 140, differs: 4 },
  figures: { toReview: 6, oldestDays: 9, returned: 2, approvedAmount: 3842600, monthsWithoutInvoice: 3 },
  parties: [{ code: 'ZEDAA0080', name: 'Mahavir Agency' }, { code: 'ZEDAA0082', name: 'QCI Agency' }],
  years: [{ code: '2026', name: 'FY 2026-27' }, { code: '2025', name: 'FY 2025-26' }], fy: 2026,
  ...extra,
});

describe('InvoiceList (2026-12-15, monthly invoices built for many records)', () => {
  let fixture: ComponentFixture<InvoiceList>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (label: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === label) as HTMLButtonElement | undefined;

  const list = () => http.expectOne((r) => r.url === '/api/staff/expenditure/invoices/list');

  async function create() {
    await TestBed.configureTestingModule({
      imports: [InvoiceList],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: STAFF_SYSTEM, useValue: 'main' }],
    }).compileComponents();
    fixture = TestBed.createComponent(InvoiceList);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    list().flush(page());
    await settle();
  }

  afterEach(() => http.verify());

  it('shows the four figures, the status chips with counts and one aligned row per invoice', async () => {
    await create();
    expect(el.querySelector('[data-fig="review"]')!.textContent).toContain('6');
    expect(el.querySelector('[data-fig="review"]')!.textContent).toContain('(oldest 9 days)');
    expect(el.querySelector('[data-fig="returned"]')!.textContent).toContain('Returned, waiting for the agency');
    expect(el.querySelector('[data-fig="approved"]')!.textContent).toContain('₹ 38,42,600');
    expect(el.querySelector('[data-fig="missing"]')!.textContent).toContain('3');
    expect([...el.querySelectorAll('.il-chip')].map((c) => c.textContent!.replace(/\s+/g, ' ').trim()))
      .toEqual(['All 148', 'To review 6', 'Returned 2', 'Approved 140', 'Amount differs 4']);
    const rows = [...el.querySelectorAll('tbody tr[data-invoice]')];
    expect(rows.length).toBe(4);
    expect(rows[0].classList).toContain('need');
    expect(rows[0].textContent).toContain('To review · 9 days');
    expect(rows[0].textContent).toContain('Same as portal');
    expect(rows[1].textContent).toContain('₹ 11,800 more than portal');
    expect(rows[1].textContent).toContain('Uploaded again after return');
    expect(rows[2].textContent).toContain('Wrong GSTIN on the invoice');
    expect(rows[3].textContent).toContain('ERP: pending');
    expect(button('Review', rows[0])!.className).toContain('btn-primary');
    expect(button('View', rows[3])).toBeTruthy();
    expect(el.querySelector('col.c-party')).not.toBeNull();
    expect(el.textContent).toContain('Showing 1–25 of 148');
  });

  it('asks the server for each chip, search, agency, year, month and sort, back on page 1', async () => {
    await create();
    el.querySelector<HTMLButtonElement>('[data-chip="Differs"]')!.click();
    await settle();
    let req = list();
    expect(req.request.params.get('status')).toBe('Differs');
    expect(req.request.params.get('page')).toBe('1');
    expect(req.request.params.get('pageSize')).toBe('25');
    req.flush(page());
    await settle();

    vi.useFakeTimers();
    const search = el.querySelector('input[name="invoiceSearch"]') as HTMLInputElement;
    search.value = 'QA/INV';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    vi.advanceTimersByTime(400);
    vi.useRealTimers();
    req = list();
    expect(req.request.params.get('q')).toBe('QA/INV');
    req.flush(page());
    await settle();

    for (const [name, value, param] of [['invoiceParty', 'ZEDAA0082', 'partyId'], ['invoiceFy', '2025', 'fy'], ['invoiceMonth', '2025-07', 'month'], ['invoiceSort', 'oldest', 'sort']]) {
      const select = el.querySelector(`select[name="${name}"]`) as HTMLSelectElement;
      select.value = value;
      select.dispatchEvent(new Event('change'));
      await settle();
      req = list();
      expect(req.request.params.get(param)).toBe(value);
      req.flush(page({ fy: name === 'invoiceParty' ? 2026 : 2025 }));
      await settle();
    }
    // The month list is the chosen year's, April to March.
    expect([...el.querySelectorAll('select[name="invoiceMonth"] option')].slice(1, 3).map((o) => o.textContent)).toEqual(['Apr 2025', 'May 2025']);

    button('Clear all')!.click();
    await settle();
    req = list();
    expect(['status', 'q', 'partyId', 'fy', 'month', 'sort'].map((k) => req.request.params.get(k))).toEqual([null, null, null, null, null, null]);
    req.flush(page());
    await settle();
  });

  it('pages through the server with the pager', async () => {
    await create();
    button('2', el.querySelector('zed-pager')!)!.click();
    await settle();
    const req = list();
    expect(req.request.params.get('page')).toBe('2');
    req.flush(page({ page: 2 }));
    await settle();
    expect(el.textContent).toContain('Showing 26–50 of 148');
  });

  it('exports every invoice the filters find', async () => {
    await create();
    const xlsx = vi.spyOn(TestBed.inject(TableExport), 'xlsx').mockResolvedValue();
    button('Export Excel')!.click();
    await settle();
    const first = list();
    expect(first.request.params.get('pageSize')).toBe('100');
    first.flush(page({ total: 4 }));
    await settle();
    const [name, sheets] = xlsx.mock.calls[0];
    expect(name).toBe('monthly-invoices-agencies');
    expect(sheets[0].rows.length).toBe(4);
    expect(sheets[0].rows[1]).toContain('QA/INV/2026/118');
  });

  it('opens the review with the invoice history as a timeline', async () => {
    await create();
    button('Review')!.click();
    await settle();
    const detail: InvoiceDetail = {
      invoice: invoice(31, { history: [
        { step: 'Uploaded', on: '2026-12-05T04:30:00Z', invoiceNo: 'MA/26-27/031', amount: 495600 },
        { step: 'Returned', on: '2026-12-07T04:30:00Z', by: 'Master One', remarks: 'Wrong GSTIN' },
        { step: 'Uploaded', on: '2026-12-08T04:30:00Z', invoiceNo: 'MA/26-27/031', amount: 495600 },
      ] }),
      liveDifference: 0, live: { month: '2026-11-01', completed: 41, rejected: 0, surveillance: 0, milestones: 0, amount: 420000, gst: 18, total: 495600 }, lines: [],
    };
    http.expectOne('/api/staff/expenditure/invoices/31').flush(detail);
    await settle();
    const steps = [...el.querySelectorAll('zed-invoice-timeline li')];
    expect(steps.map((li) => li.querySelector('span')!.textContent!.trim()))
      .toEqual(['Uploaded 05 Dec 2026', 'Returned 07 Dec 2026: Wrong GSTIN', 'Uploaded again 08 Dec 2026']);
    expect(steps.map((li) => li.getAttribute('data-step'))).toEqual(['Uploaded', 'Returned', 'Uploaded']);
    expect(steps[1].querySelector('small')!.textContent).toBe('Master One');
    expect(steps[0].querySelector('small')).toBeNull();
  });

  it('words the differences, the months of a year and the Indian date', () => {
    expect(differenceText(0)).toBe('Same as portal');
    expect(differenceText(-500)).toBe('₹ 500 less than portal');
    expect(fyMonths(2026).map((m) => m.code)).toEqual(['2026-04', '2026-05', '2026-06', '2026-07', '2026-08', '2026-09', '2026-10', '2026-11', '2026-12', '2027-01', '2027-02', '2027-03']);
    expect(istDate('2026-12-04T20:00:00Z')).toBe('05 Dec 2026');
  });
});
