import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { ADMIN_PORTAL } from '../admin-portal';
import { STAFF_SYSTEM } from '../staff-menu';
import { TableExport } from '../table-export';
import { ExpenditurePage } from './expenditure';
import { ExpenditureSummary, Invoice, InvoiceDetail, InvoicePage, TaxDetails, caseText, countText, noRateNote, payableText, poPill, rateLineText, rupees, rupeesShort } from './expenditure.api';

const summary = (kind: 'Agency' | 'Consultant' = 'Agency'): ExpenditureSummary => ({
  kind,
  parties: [{ code: 'ZEDAA0080', name: 'Mahavir Agency' }],
  levels: [{ code: 'Bronze', name: 'Bronze' }, { code: 'Gold', name: 'Gold' }],
  states: ['GUJARAT'],
  cards: { poCases: 540, completed: 336, rejected: 16, surveillance: 36, milestones: 0, payable: 4160000, approved: 2820000 },
  rows: [
    { partyId: 'ZEDAA0080', partyName: 'Mahavir Agency', level: 'Bronze', levelName: 'Bronze', poLabel: 'QCI/ZED/PO/2026/114', poCases: 500, completed: 300,
      rejected: 12, surveillance: 31, milestones: 0, used: 312, inProgress: 0, balance: 188, poState: 'Open', payable: 980000, invoiced: 720000, outstanding: 260000 },
    { partyId: 'ZEDAA0080', partyName: 'Mahavir Agency', level: 'Gold', levelName: 'Gold', poLabel: 'QCI/ZED/PO/2026/116', poCases: 40, completed: 36,
      rejected: 4, surveillance: 5, milestones: 0, used: 40, inProgress: 0, balance: 0, poState: 'Stopped', payable: 950000, invoiced: 480000, outstanding: 470000 },
  ],
});

const invoice = (extra: Partial<Invoice> = {}): Invoice => ({
  id: 5, partyId: 'ZEDAA0080', partyName: 'Mahavir Agency', month: '2026-10', monthLabel: 'Oct 2026', invoiceNo: 'MA/26-27/031', invoiceDate: '2026-11-05',
  invoiceAmount: 495600, portalCompleted: 41, portalRejected: 3, portalSurveillance: 14, portalMilestones: 0, portalCases: 58, portalAmount: 420000,
  gstPercent: 18, portalTotal: 495600, difference: 0, status: 'Submitted', remarks: null, submittedOn: null, reviewedBy: null, reviewedOn: null,
  erpExport: null, canReview: true, ...extra,
});

/** 2026-12-15: the Monthly invoices list's page (filtered and paged on the server). */
export const invoicePage = (invoices: Invoice[] = [], extra: Partial<InvoicePage> = {}): InvoicePage => ({
  rows: invoices.map((i) => ({ invoice: i, waitDays: i.status === 'Submitted' ? 9 : null, resubmitted: false })),
  total: invoices.length, page: 1, pageSize: 25,
  counts: { all: invoices.length, toReview: invoices.filter((i) => i.status === 'Submitted').length, returned: 0, approved: 0, differs: 0 },
  figures: { toReview: 1, oldestDays: 9, returned: 0, approvedAmount: 3842600, monthsWithoutInvoice: 3 },
  parties: [{ code: 'ZEDAA0080', name: 'Mahavir Agency' }], years: [{ code: '2026', name: 'FY 2026-27' }, { code: '2025', name: 'FY 2025-26' }], fy: 2026,
  ...extra,
});

const gstin: TaxDetails = {
  available: true, submitted: true, gstin: '27AAPFU0939F1ZV', pan: 'AAPFU0939F', hasGstFile: true, hasPanFile: true, submittedOn: '2026-11-18T05:00:00',
  submittedBy: 'ZEDAA0080', suggestedGstin: null,
};

describe('ExpenditurePage', () => {
  let fixture: ComponentFixture<ExpenditurePage>;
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

  async function create(roleId: number, system: 'main' | 'consultancy' = 'main') {
    await TestBed.configureTestingModule({
      imports: [ExpenditurePage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: STAFF_SYSTEM, useValue: system },
        { provide: AuthService, useValue: { currentUser: () => ({ roleId }) } }],
    }).compileComponents();
    fixture = TestBed.createComponent(ExpenditurePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  function flushLoad(s = summary(), invoices: Invoice[] = [invoice()]) {
    http.expectOne((r) => r.url === '/api/staff/expenditure/summary').flush(s);
    http.expectOne((r) => r.url === '/api/staff/expenditure/invoices/list').flush(invoicePage(invoices));
  }

  afterEach(() => {
    // 2026-11-27: the cases counted before their visit (Admin / Master Admin on main), answered with none unless a test did.
    for (const r of http.match((r) => r.url === '/api/staff/expenditure/review')) r.flush([]);
    http.verify();
  });

  it('lists the cases counted before their visit that are already invoiced, for the master admin', async () => {
    await create(7);
    flushLoad();
    http.expectOne((r) => r.url === '/api/staff/expenditure/review').flush([
      { zedId: 'ZEDMSME992401', unitName: 'Acme', level: 'Silver', partyId: 'AG1', partyName: 'Agency One', countedOn: '2026-10-12', rate: 5000,
        status: 8, invoiceNo: 'INV-T1', invoiceStatus: 'Approved' },
    ]);
    await settle();
    const card = el.querySelector('.xp-early')!;
    expect(card.textContent).toContain('Counted before the visit');
    expect(card.textContent).toContain('ZEDMSME992401');
    expect(card.textContent).toContain('Agency One');
    expect(card.textContent).toContain('INV-T1');
  });

  it('shows the cards, a row per agency and level with its PO balance, and the invoices', async () => {
    await create(7);
    flushLoad();
    await settle();
    expect(el.querySelector('.xp-tabs')).toBeNull(); // a master admin of main: its agencies only
    expect(el.textContent).toContain('₹ 41.6 L');
    expect(el.textContent).toContain('Rejected after assessment');
    const rows = [...el.querySelectorAll('.xp-table')[0].querySelectorAll('tbody tr')];
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('₹ 9,80,000');
    expect(rows[1].querySelector('.status-badge')!.textContent!.trim()).toBe('0 · stopped');
    expect(el.textContent).toContain('MA/26-27/031');
    expect(button('Review')).toBeTruthy();
  });

  it('says "No rate set" instead of ₹ 0, and separates thousands in the counts (2026-12-24)', async () => {
    expect(payableText(0, 3)).toBe('No rate set');
    expect(payableText(0, 0)).toBe('₹ 0');
    expect(payableText(500, 1)).toBe('₹ 500');
    expect(noRateNote(0)).toBe('');
    expect(noRateNote(1)).toBe('1 case without a rate');
    expect(noRateNote(3087)).toBe('3,087 cases without a rate');
    expect(countText(3087)).toBe('3,087');
  });

  it('filters by agency and opens the cases of a row', async () => {
    await create(7);
    flushLoad();
    await settle();
    const select = el.querySelector('select[name="party"]') as HTMLSelectElement;
    select.value = 'ZEDAA0080';
    select.dispatchEvent(new Event('change'));
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/expenditure/summary');
    expect(req.request.params.get('partyId')).toBe('ZEDAA0080');
    req.flush({ ...summary(), tax: gstin });
    await settle();
    // 2026-11-18: the chosen agency's one-time GSTIN and PAN, read-only.
    const tax = el.querySelector('zed-tax-details')!;
    expect(tax.textContent).toContain('27AAPFU0939F1ZV');
    expect(tax.textContent).toContain('Locked');
    expect(tax.querySelector('input')).toBeNull();

    button('Cases', el.querySelectorAll('.xp-table tbody tr')[0])!.click();
    await settle();
    const cases = http.expectOne((r) => r.url === '/api/staff/expenditure/cases');
    expect(cases.request.params.get('level')).toBe('Bronze');
    cases.flush([{ zedId: 'ZEDMSME000001', unitName: 'Unit 1', state: 'GUJARAT', level: 'Bronze', kind: 'Rejected', milestone: null, countedOn: '2026-10-04', rate: 1500 }]);
    await settle();
    expect(el.querySelector('zed-expenditure-cases')!.textContent).toContain('Rejected after assessment');
    expect(el.querySelector('zed-expenditure-cases')!.textContent).toContain('04 Oct 2026');
  });

  it('gives the Admin both views; the consultant organisations come from the Consultancy portal', async () => {
    await create(1);
    flushLoad();
    await settle();
    button('Consultant organisations')!.click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/expenditure/summary');
    expect(req.request.context.get(ADMIN_PORTAL)).toBe('consultancy');
    req.flush({ ...summary('Consultant'), rows: [] });
    http.expectOne((r) => r.url === '/api/staff/expenditure/invoices/list').flush(invoicePage());
    await settle();
    expect(el.textContent).toContain('Milestones counted');
  });

  it('opens a consultant organisation\'s purchase orders from the Consultancy portal, with the test PO tick (2026-12-14)', async () => {
    await create(1);
    flushLoad();
    await settle();
    expect(el.querySelector('[data-po]')).toBeNull();
    button('Consultant organisations')!.click();
    await settle();
    const s = summary('Consultant');
    http.expectOne((r) => r.url === '/api/staff/expenditure/summary').flush(s);
    http.expectOne((r) => r.url === '/api/staff/expenditure/invoices/list').flush(invoicePage());
    await settle();
    const first = s.rows[0];
    el.querySelector<HTMLButtonElement>(`[data-po="${first.partyId}"]`)!.click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/expenditure/po');
    expect(req.request.params.get('partyId')).toBe(first.partyId);
    expect(req.request.context.get(ADMIN_PORTAL)).toBe('consultancy');
    req.flush({
      partyId: first.partyId, partyName: first.partyName, canEdit: false, levelOptions: [],
      levels: [{ level: 'Bronze', name: 'Bronze', cases: 10, used: 2, inProgress: 0, left: 8, percent: 20, state: 'Open', pos: [{ id: 7, poNumber: 'PO-7', poDate: '2026-04-02', cases: 10 }] }],
    });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po/history').flush([]);
    await settle();
    // 2026-12-15: the side panel (read-only for the Admin), closed by its Close button.
    expect(el.querySelector('zed-po-card [data-drawer="po-panel"]')).not.toBeNull();
    expect(el.querySelector('zed-po-card zed-test-record-tick')).not.toBeNull();
    expect(el.querySelector('zed-po-card .po-add')).toBeNull();
    button('Close', el.querySelector('zed-po-card')!)!.click();
    await settle();
    expect(el.querySelector('zed-po-card')).toBeNull();
  });

  it('shows no purchase orders button to the Master Admin of a consultancy view', async () => {
    await create(7, 'consultancy');
    flushLoad(summary('Consultant'), []);
    await settle();
    expect(el.querySelector('[data-po]')).toBeNull();
  });

  it('reviews an invoice: return needs remarks, approve sends them', async () => {
    await create(7);
    flushLoad();
    await settle();
    button('Review')!.click();
    await settle();
    const detail: InvoiceDetail = {
      invoice: invoice(), liveDifference: 0,
      live: { month: '2026-10-01', completed: 41, rejected: 3, surveillance: 14, milestones: 0, amount: 420000, gst: 18, total: 495600 },
      lines: [{ kind: 'Completed', level: 'Bronze', levelName: 'Bronze', milestone: null, rate: 3000, rateFrom: '2026-11-01', cases: 41, amount: 123000 }],
      tax: gstin,
    };
    http.expectOne('/api/staff/expenditure/invoices/5').flush(detail);
    await settle();
    const dialog = el.querySelector('zed-invoice-review')!;
    expect(dialog.textContent).toContain('matches');
    expect(dialog.textContent).toContain('27AAPFU0939F1ZV');
    expect(dialog.textContent).toContain('AAPFU0939F');
    expect(dialog.textContent).toContain('41 completed × ₹ 3,000 (Bronze, from 01-11-2026)');
    button('Return', dialog)!.click();
    await settle();
    expect(dialog.textContent).toContain('Please enter the remarks');
    button('Approve', dialog)!.click();
    await settle();
    http.expectOne({ method: 'POST', url: '/api/staff/expenditure/invoices/5/approve' }).flush({ message: 'Invoice MA/26-27/031 approved.' });
    await settle();
    flushLoad(summary(), [invoice({ status: 'Approved', canReview: false })]);
    await settle();
    expect(el.querySelector('zed-invoice-review')).toBeNull();
  });

  it('exports the table to Excel; the invoices export from their own card', async () => {
    await create(7);
    flushLoad();
    await settle();
    const xlsx = vi.spyOn(TestBed.inject(TableExport), 'xlsx').mockResolvedValue();
    button('Export')!.click();
    await settle();
    const [name, sheets] = xlsx.mock.calls[0];
    expect(name).toBe('expenditure-assessment-agencies');
    expect(sheets.map((s) => s.name)).toEqual(['Expenditure']);
    expect(sheets[0].rows[1]).toContain('QCI/ZED/PO/2026/116');
  });

  it('formats rupees, pills and rate lines', () => {
    expect(rupees(2049000)).toBe('₹ 20,49,000');
    expect(rupees(1234.5)).toBe('₹ 1,234.50');
    expect(rupeesShort(28200000)).toBe('₹ 2.8 Cr');
    expect(poPill('Low', 9)).toEqual({ text: '9 left', tone: 'is-pending' });
    expect(poPill('NoPo', null).text).toBe('No PO');
    expect(rateLineText({ kind: 'Milestone', level: 'Silver', levelName: 'Silver', milestone: 2, rate: 30000, rateFrom: null, cases: 3, amount: 90000 }))
      .toBe('3 milestone 2 × ₹ 30,000 (Silver)');
  });

  it('says when a milestone counted: the next payment, or the certificate for the last one', () => {
    const m = { zedId: 'Z1', unitName: null, state: null, level: 'Silver', kind: 'Milestone', countedOn: '2026-10-12', rate: 30000 };
    expect(caseText({ ...m, milestone: 1 })).toBe('M1 · counted when M2 was paid on 12 Oct 2026');
    expect(caseText({ ...m, milestone: 3, lastMilestone: true })).toBe('M3 · counted when the unit was certified on 12 Oct 2026');
    expect(caseText({ ...m, kind: 'Rejected', milestone: null })).toBe('Rejected after assessment');
  });
});
