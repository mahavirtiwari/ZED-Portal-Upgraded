import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PaymentsReceivedPage, longDay, paidFrom, rupees } from './payments-received';
import { PaymentRow, PaymentsPage } from './dashboard.api';
import { TableExport } from '../table-export';

describe('PaymentsReceivedPage (2026-12-10 approved redesign)', () => {
  let fixture: ComponentFixture<PaymentsReceivedPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const row = (o: Partial<PaymentRow>): PaymentRow => ({
    id: 1, zedId: 'ZEDM000001', unitName: 'Unit', certification: 'Silver', milestone: null, paidOn: null, mode: 'PaymentGateway', reference: null,
    size: 'Micro', gender: 'Male', category: 'General', stateName: 'Delhi', district: 'East', fee: 0, subsidy: 0, subsidyPercentage: null, stateShare: 0,
    tds: 0, tdsLabel: null, reward: false, rewardAmount: 0, paid: 0, gstinNumber: null, tanNumber: null, ...o,
  });

  const rows: PaymentRow[] = [
    row({ id: 13, zedId: 'ZEDM000008', unitName: 'Lakshmi Auto', certification: 'Gold', paidOn: '2026-12-09T16:12:00', reference: '8812045531', fee: 94400,
      subsidy: 56640, subsidyPercentage: 60, paid: 37760, gstinNumber: '33AACCL1234F1Z2', tanNumber: 'CHEL01234A', gstinUnverified: true }),
    row({ id: 12, zedId: 'ZEDM000005', unitName: 'Pump Engineers', certification: 'Bronze', paidOn: '2026-12-08T09:40:00', mode: 'ZeroAmount', fee: 11800,
      subsidy: 11800, subsidyPercentage: 100, paid: 0, reward: true, rewardAmount: 10000 }),
  ];

  const page = (list: PaymentRow[] = rows): PaymentsPage => ({
    total: list.length, pageNo: 1, pageSize: 25, rows: list,
    summary: {
      amount: 37760, count: list.length, online: 1, neft: 0, zero: 1, other: 0, subsidy: 68440, stateShare: 0, tds: 160, tdsCount: 1,
      rewardCount: 1, rewardAmount: 10000, groups: [{ key: 'Bronze', amount: 0, count: 1 }, { key: 'Gold', amount: 37760, count: 1 }],
    },
  });

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const list = (): TestRequest => http.expectOne((r) => r.url === '/api/staff/dashboard/payments-received');

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [PaymentsReceivedPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(PaymentsReceivedPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    const first = list();
    // This financial year is the period first chosen; 20 rows a page.
    expect(first.request.params.get('paidFrom')).toBe(paidFrom('fy'));
    expect(first.request.params.get('paidTo')).toBe(paidFrom('1'));
    expect(first.request.params.get('pageSize')).toBe('20');
    first.flush(page());
    await settle();
  });

  afterEach(() => http.verify());

  const tiles = () => [...el.querySelectorAll('.pr-tile')].map((t) => t.textContent!.replace(/\s+/g, ' ').trim());

  it('shows the five totals of every matching payment and the by-level strip', () => {
    expect(tiles()[0]).toContain('Amount received₹ 37,760');
    expect(tiles()[1]).toContain('Payments2');
    expect(tiles()[1]).toContain('Online 1 · NEFT 0 · Zero amount 1');
    expect(tiles()[2]).toContain('Subsidy given₹ 68,440');
    expect(tiles()[3]).toContain('TDS deducted₹ 160');
    expect(tiles()[4]).toContain('Joining reward used1');
    expect(tiles()[4]).toContain('₹ 10,000 off the fees');
    const strip = el.querySelector('.pr-strip')!.textContent!;
    expect(strip).toContain('By level');
    expect(strip).toContain('Gold ₹ 37,760 · 1');
    expect(el.querySelector('.pr-portal')!.textContent).toContain('Certification portal');
  });

  it('shows ten columns with the date, mode chip, reference and right-aligned rupees', () => {
    expect(el.querySelectorAll('thead th').length).toBe(10);
    expect(el.querySelector('thead')!.textContent).not.toContain('GSTIN');
    const [first, second] = [...el.querySelectorAll('tbody tr')];
    expect(first.querySelector('.pr-day')!.textContent).toContain('9 Dec 2026');
    expect(first.querySelector('.chip')!.textContent!.trim()).toBe('Online');
    expect(first.textContent).toContain('8812045531');
    expect(first.querySelector('.pr-paid')!.textContent).toContain('₹ 37,760');
    expect(first.querySelector('.pr-paid')!.classList).toContain('num');
    expect(second.textContent).toContain('Zero amount');
    expect(second.textContent).toContain('Nothing to pay');
    expect(second.querySelector('.unit-cell')!.textContent).toContain('Joining reward');
    // Never "…": nothing in the table is cut.
    expect(el.querySelector('table')!.textContent).not.toContain('…');
  });

  it('asks the API for the period, mode, reward and search, back on page 1', async () => {
    const button = [...el.querySelectorAll('.pr-period button')].find((b) => b.textContent!.trim() === 'Last 30 days') as HTMLButtonElement;
    button.click();
    await settle();
    let req = list();
    expect(req.request.params.get('paidFrom')).toBe(paidFrom('30'));
    req.flush(page([rows[0]]));
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);

    const mode = el.querySelector('#pr-mode') as HTMLSelectElement;
    // 2026-12-11 (the user): "Paid at milestone 1" is the Handholding portal's only, not the certification portal's.
    expect([...mode.options].map((o) => o.value)).toEqual(['', 'online', 'neft', 'zero']);
    mode.value = 'neft';
    mode.dispatchEvent(new Event('change'));
    await settle();
    req = list();
    expect(req.request.params.get('mode')).toBe('neft');
    expect(req.request.params.get('page')).toBe('1');
    req.flush(page([]));
    await settle();
    expect(el.querySelector('.pr-empty')!.textContent).toContain('No payments in this period');

    const reward = el.querySelector('#pr-reward') as HTMLSelectElement;
    reward.value = 'yes';
    reward.dispatchEvent(new Event('change'));
    await settle();
    req = list();
    expect(req.request.params.get('reward')).toBe('yes');
    req.flush(page([]));
    await settle();

    vi.useFakeTimers();
    const search = el.querySelector('#pr-search') as HTMLInputElement;
    search.value = 'owner@acme';
    search.dispatchEvent(new Event('input'));
    vi.advanceTimersByTime(400);
    vi.useRealTimers();
    await settle();
    req = list();
    expect(req.request.params.get('search')).toBe('owner@acme');
    req.flush(page([]));
    await settle();

    // Clear filters: everything but the period.
    (el.querySelector('.pr-clear') as HTMLButtonElement).click();
    await settle();
    req = list();
    expect(req.request.params.has('mode')).toBe(false);
    expect(req.request.params.has('search')).toBe(false);
    expect(req.request.params.get('paidFrom')).toBe(paidFrom('30'));
    req.flush(page());
    await settle();
  });

  it('asks the API for the payments between the dates chosen', async () => {
    const custom = [...el.querySelectorAll('.pr-period button')].find((b) => b.textContent!.trim() === 'Choose dates') as HTMLButtonElement;
    custom.click();
    await settle();
    let req = list();
    expect(req.request.params.has('paidFrom')).toBe(false);
    req.flush(page());
    await settle();
    const from = el.querySelector('#pr-from') as HTMLInputElement;
    from.value = '2025-11-01';
    from.dispatchEvent(new Event('change'));
    await settle();
    req = list();
    expect(req.request.params.get('paidFrom')).toBe('2025-11-01');
    req.flush(page());
    await settle();
    const to = el.querySelector('#pr-to') as HTMLInputElement;
    to.value = '2025-11-30';
    to.dispatchEvent(new Event('change'));
    await settle();
    req = list();
    expect(req.request.params.get('paidTo')).toBe('2025-11-30');
    req.flush(page());
    await settle();
    expect(to.min).toBe('2025-11-01');
  });

  it('opens a payment in the side panel with its breakdown, references and contacts in full', async () => {
    (el.querySelector('tbody tr') as HTMLElement).click();
    await settle();
    http.expectOne('/api/staff/dashboard/payments-received/13').flush({
      payment: rows[0],
      lines: [{ key: 'fee', amount: 80000, rate: null }, { key: 'gst', amount: 14400, rate: null }, { key: 'total', amount: 94400, rate: null },
        { key: 'subsidy', amount: -56640, rate: '60%' }, { key: 'unitShare', amount: 37760, rate: null }, { key: 'paid', amount: 37760, rate: null }],
      orderId: '8812045531', bankRefNumber: '634218876602', pgType: 'Unified Payments', utrNumber: null, approverReferenceNo: null, approvedOn: null,
      email: 'accounts@lakshmi.test', mobileNo: '9822014537', receiptUrl: '/api/staff/dashboard/payments-received/13/receipt', invoiceUrl: null, invoiceNo: 'ZED/26-27/04412',
    });
    await settle();
    const drawer = el.querySelector('zed-side-drawer')!;
    expect(drawer.textContent).toContain('Lakshmi Auto');
    expect(drawer.textContent).toContain('Subsidy 60%');
    expect(drawer.textContent).toContain('− ₹ 56,640');
    expect(drawer.querySelector('.l-paid')!.textContent).toContain('₹ 37,760');
    expect(drawer.textContent).toContain('634218876602');
    expect(drawer.textContent).toContain('33AACCL1234F1Z2');
    expect(drawer.textContent).toContain('accounts@lakshmi.test');
    expect(drawer.textContent).toContain('9822014537');
    expect(drawer.textContent).toContain('Open receipt');
    // The buttons of the footer side by side with a gap (2026-12-11: they touched).
    expect(getComputedStyle(drawer.querySelector('.pr-foot')!).display).toBe('flex');
    expect(drawer.textContent).toContain('Tax invoice ZED/26-27/04412: the file is not stored yet.');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await settle();
    expect(el.querySelector('zed-side-drawer')).toBeNull();
  });

  it('exports every matching payment with the breakdown and the full GSTIN and TAN', async () => {
    const xlsx = vi.spyOn(TestBed.inject(TableExport), 'xlsx').mockResolvedValue();
    const button = [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Export Excel')!;
    button.click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/dashboard/payments-received/export');
    expect(req.request.params.get('paidFrom')).toBe(paidFrom('fy'));
    expect(req.request.params.has('page')).toBe(false);
    req.flush(rows);
    await settle();
    const [name, sheets] = xlsx.mock.calls.at(-1)!;
    expect(name).toBe('payments-received');
    expect(sheets[0].rows.length).toBe(2);
    expect(sheets[0].rows[0]).toContain('33AACCL1234F1Z2');
    expect(sheets[0].rows[0]).toContain('8812045531');
    expect(sheets[0].rows[1]).toContain('Zero amount');
    // 2026-12-23: the GSTIN accepted while the check was off.
    expect(sheets[0].rows[0]).toContain('Not verified');
    expect(sheets[0].rows[1]).not.toContain('Not verified');
    expect(sheets[0].rows[0].length).toBe(sheets[0].columns.length);
  });

  it('works out the periods, dates and rupees', () => {
    const today = new Date(2026, 10, 18);
    expect(paidFrom('', today)).toBe('');
    expect(paidFrom('custom', today)).toBe('');
    expect(paidFrom('7', today)).toBe('2026-11-12');
    expect(paidFrom('fy', today)).toBe('2026-04-01');
    expect(paidFrom('fy', new Date(2027, 1, 2))).toBe('2026-04-01');
    expect(longDay('2026-12-09T10:00:00')).toBe('9 Dec 2026');
    expect(longDay(null)).toBe('');
    expect(rupees(1842760)).toBe('₹ 18,42,760');
  });
});
