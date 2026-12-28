import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap } from '@angular/router';
import { FeeStructurePage } from './fee-structure';
import { setAllLevels } from '../../msme/shared/levels';
import { FeeRow, FeesResponse } from './fees.api';
import { ConfirmService } from '../confirm-dialog';

/** The subsidy switches the page reads beside the fees (2026-11-13): none switched off. */
function flushSwitches(http: HttpTestingController): void {
  http.match('/api/staff/fees/subsidy-switches').forEach((r) => r.flush({ ready: true, off: [] }));
  // 2026-11-23: the fee sets the page reads beside the fees (one set, in force).
  http.match('/api/staff/fees/sets').forEach((r) => r.flush({ sets: [{ key: 'initial', from: null, to: null, status: 'current', rows: 5 }] }));
  // 2026-12-03: the joining reward switch block at the top (on, never changed).
  http.match('/api/staff/fees/joining-reward').forEach((r) => r.flush({ enabled: true, from: null, to: null, status: 'on', updatedBy: null, updatedOn: null }));
  flushGaps(http);
}

/** 2026-12-17: the Rejected fees the page reads beside the fees for its "no fee for applying again" warning: every level set. */
function flushGaps(http: HttpTestingController, levels = ['Bronze', 'Silver', 'Gold', 'ZEDX', 'PLATINUM']): void {
  http.match((r) => r.url === '/api/staff/fees/Rejected').forEach((r) => r.flush({
    enterpriseType: 'Rejected', rows: [], levels: levels.map((certification) => ({ certification, assessmentFee: 10000, coupon: null, hasCouponRows: false })),
  }));
}

function row(id: number, certification: string, category: number, pct: number, fee: number, coupon: number | null = null): FeeRow {
  const base = coupon === null ? fee : (fee * 1.18 - coupon) / 1.18;
  const taxable = (base * (100 - pct)) / 100;
  return {
    id, enterpriseTypee: 'Micro', certification, specialCategory: category, isActive: true, subsidyPercentage: pct,
    assessmentFee: fee, gst: fee * 0.18, total: fee * 1.18, coupon, assessmentFeeAfterCoupon: coupon === null ? null : base, gstAfterCoupon: null,
    totalAfterCoupon: null, subsidyPer: taxable, gstAfterSubsidy: taxable * 0.18, applicantContributionAfterSubsidy: taxable * 1.18,
    tds15: taxable * 0.02, tds75: taxable * 0.1, netPaybleTds15: taxable * 1.16, netPaybleTds75: taxable * 1.08, isCouponRow: coupon !== null,
  };
}

const micro: FeesResponse = {
  enterpriseType: 'Micro',
  levels: [
    { certification: 'Bronze', assessmentFee: 10000, coupon: 1000, hasCouponRows: true },
    { certification: 'Silver', assessmentFee: 20000, coupon: null, hasCouponRows: false },
  ],
  rows: [
    row(1, 'Bronze', 0, 80, 10000), row(2, 'Bronze', 2, 90, 10000), row(3, 'Bronze', 1, 90, 10000), row(4, 'Bronze', 0, 80, 10000, 1000),
    row(5, 'Silver', 0, 80, 20000),
  ],
};

describe('FeeStructurePage', () => {
  let fixture: ComponentFixture<FeeStructurePage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (text: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  const structure = () =>
    [...el.querySelectorAll('section[aria-labelledby="fs-structure"] tbody tr')].map((r) => r.textContent!.replace(/\s+/g, ' ').trim());
  const typeIn = async (selector: string, value: string) => {
    const input = el.querySelector(selector) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [FeeStructurePage], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(FeeStructurePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
    flushGaps(http);
    await settle();
  });

  afterEach(() => {
    flushSwitches(http);
    http.verify();
  });

  it('disables a subsidy category with a reason on the three portals and enables it again', async () => {
    http.expectOne('/api/staff/fees/subsidy-switches').flush({ ready: true, off: [] });
    await settle();
    expect(button('Disable')).toBeTruthy();
    const generalRow = el.querySelector('section[aria-labelledby="fs-structure"] tbody tr')!;
    expect(button('Disable', generalRow)).toBeUndefined();

    button('Disable').click();
    await settle();
    expect(el.querySelector('#fs-off-title')!.textContent).toContain('Disable the');
    button('Disable', el.querySelector('.modal-footer')!).click();
    await settle();
    expect(el.querySelector('.modal .help-block')!.textContent).toContain('reason');
    http.expectNone((r) => r.method === 'PUT');

    const reason = el.querySelector('#fs-off-reason') as HTMLTextAreaElement;
    reason.value = 'Scheme closed';
    reason.dispatchEvent(new Event('input'));
    await settle();
    button('Disable', el.querySelector('.modal-footer')!).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url.startsWith('/api/staff/fees/subsidy-switches/'));
    const category = Number(put.request.url.split('/').pop());
    expect(put.request.body).toEqual({ off: true, reason: 'Scheme closed' });
    put.flush({ message: 'Switched off.' });
    await settle();
    http.expectOne('/api/staff/fees/subsidy-switches').flush({ ready: true, off: [{ category, reason: 'Scheme closed', by: 'ADMIN1', on: '2026-11-13T10:00:00' }] });
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
    expect(el.querySelector('.modal')).toBeNull();
    expect(el.querySelector('.off-badge')!.textContent).toContain('Off');
    expect(el.querySelector('.off-note')!.textContent).toContain('13-11-2026 by ADMIN1');

    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button('Enable').click();
    await settle();
    const on = http.expectOne((r) => r.method === 'PUT' && r.url === `/api/staff/fees/subsidy-switches/${category}`);
    expect(on.request.body).toEqual({ off: false, reason: null });
    on.flush({ message: 'Switched on.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
  });

  it('shows the fee, joining reward and payment structure of each category, then the TDS', () => {
    expect(el.querySelector('h3')!.textContent).toContain('Fee Structure — Bronze');
    expect((el.querySelector('#fs-fee') as HTMLInputElement).value).toBe('10000');
    expect((el.querySelector('#fs-reward') as HTMLInputElement).value).toBe('1000');
    const rows = structure();
    expect([...el.querySelectorAll('section[aria-labelledby="fs-structure"] td.fs-code')].map((c) => c.textContent!.trim())).toEqual(['GEN', 'GEN', 'SC', 'WOM']);
    expect(rows[0]).toContain('80%');
    expect(rows[0]).toContain('₹ 8,000.00'); // the Government's share of 10,000 at 80%
    expect(rows[0]).toContain('₹ 2,360.00'); // the MSME's share with GST
    expect(rows[1]).toContain('with joining reward ₹ 1,000');
    expect(rows[3]).toContain('80% base + 10% additional');
    const tds = [...el.querySelectorAll('section[aria-labelledby="fs-tds"] tbody tr')][0].textContent!.replace(/\s+/g, ' ');
    expect(tds).toContain('₹ 40.00'); // 194C on 2,000
    expect(tds).toContain('₹ 2,160.00');
    // The joining reward row takes the subsidy of its category: no Edit of its own.
    expect([...el.querySelectorAll('section[aria-labelledby="fs-structure"] tbody tr')].map((r) => !!r.querySelector('button'))).toEqual([true, false, true, true]);
  });

  it('shows a card per level with its fee, General subsidy and what the MSME pays', () => {
    const card = (code: string) => (el.querySelector(`button[data-level="${code}"]`) as HTMLButtonElement).textContent!.replace(/\s+/g, ' ');
    expect(el.querySelectorAll('nav[aria-label="Certification level"] button').length).toBe(4);
    expect(el.querySelector('button[data-level="Bronze"]')!.getAttribute('aria-pressed')).toBe('true');
    expect(card('Bronze')).toContain('₹ 10,000');
    expect(card('Bronze')).toContain('80%');
    expect(card('Bronze')).toContain('₹ 2,360.00');
    expect(card('Bronze')).toContain('Joining reward ₹ 1,000');
    expect(card('Silver')).toContain('₹ 4,720.00');
    expect(card('Silver')).not.toContain('Joining reward');
    expect(card('ZEDX')).toContain('ZED-X');
    expect(card('ZEDX')).toContain('No fee set for Micro');
  });

  it('saves the fee and joining reward of the level shown', async () => {
    expect(button('Save Fee').disabled).toBe(true);
    await typeIn('#fs-fee', '12000');
    expect(el.textContent).toContain('Not saved yet.');
    button('Save Fee').click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/fees/Micro');
    expect(put.request.body).toEqual({ levels: [{ certification: 'Bronze', assessmentFee: 12000, coupon: 1000 }] });
    put.flush({ message: 'Data updated.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Data updated.');
  });

  it('switches level: the same structure with its own fee and no joining reward when it has none', async () => {
    (el.querySelector('button[data-level="Silver"]') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('h3')!.textContent).toContain('Fee Structure — Silver');
    expect((el.querySelector('#fs-fee') as HTMLInputElement).value).toBe('20000');
    expect(el.querySelector('#fs-reward')).toBeNull();
    expect(structure().length).toBe(1);
    expect(el.querySelector('button[data-level="Silver"]')!.getAttribute('aria-pressed')).toBe('true');
  });

  it('edits the additional share of a category for every level', async () => {
    (el.querySelector('[aria-label="Edit the subsidy of Woman-owned MSME"]') as HTMLButtonElement).click();
    await settle();
    const dialog = el.querySelector('[role=dialog]')!;
    expect(dialog.textContent).toContain('WOM · subsidy share');
    expect((dialog.querySelector('#fs-base') as HTMLInputElement).disabled).toBe(true);
    expect((dialog.querySelector('#fs-base') as HTMLInputElement).value).toBe('80');
    await typeIn('#fs-additional', '15');
    expect((dialog.querySelector('#fs-total') as HTMLInputElement).value).toBe('95%');
    expect(dialog.textContent).toContain('The MSME pays the remaining 5%');
    // The preview on the Bronze fee of 10,000 at 95%.
    const preview = [...dialog.querySelectorAll('aside[aria-label="Preview"] dt')].map((dt) => `${dt.textContent!.trim()}: ${dt.nextElementSibling!.textContent!.trim()}`);
    expect(preview).toContain('GoI share: ₹ 9,500.00');
    expect(preview).toContain('MSME share: ₹ 590.00');
    expect(preview).toContain('Net after 194C: ₹ 580.00');
    expect(preview).toContain('Net after 194J: ₹ 540.00');
    button('Save Share', dialog).click();
    await settle();
    const put = http.expectOne((r) => r.url === '/api/staff/fees/Micro/subsidy');
    expect(put.request.body).toEqual({ certification: 'Bronze', category: 2, allLevels: true, baseShare: null, additionalShare: 15 });
    put.flush({ message: 'Subsidy share updated.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
    expect(el.querySelector('[role=dialog]')).toBeNull();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Subsidy share updated.');
  });

  it('edits the base share on General for this level only and shows a refusal', async () => {
    (el.querySelector('[aria-label="Edit the subsidy of General"]') as HTMLButtonElement).click();
    await settle();
    const dialog = el.querySelector('[role=dialog]')!;
    expect((dialog.querySelector('#fs-additional') as HTMLInputElement).disabled).toBe(true);
    await typeIn('#fs-base', '95');
    (dialog.querySelector('#fs-all') as HTMLInputElement).click();
    await settle();
    button('Save Share', dialog).click();
    await settle();
    const put = http.expectOne((r) => r.url === '/api/staff/fees/Micro/subsidy');
    expect(put.request.body).toEqual({ certification: 'Bronze', category: 0, allLevels: false, baseShare: 95, additionalShare: null });
    put.flush({ title: 'The Bronze subsidy of category 2 would be 105%: it must be between 0 and 100.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('would be 105%');
    expect(el.querySelector('[role=dialog]')).not.toBeNull();
  });

  it('warns in the preview when the total share is over 100%', async () => {
    (el.querySelector('[aria-label="Edit the subsidy of Woman-owned MSME"]') as HTMLButtonElement).click();
    await settle();
    await typeIn('#fs-additional', '25');
    const preview = el.querySelector('aside[aria-label="Preview"]')!;
    expect(preview.textContent).toContain('must be between 0 and 100%');
    expect(preview.querySelector('dl')).toBeNull();
  });

  it('shows Rejected units without subsidy edits', async () => {
    button('Applying again after a rejection', el.querySelector('[role=group][aria-label="Full fee for"]')!).click();
    await settle();
    http.expectOne('/api/staff/fees/Rejected').flush({
      enterpriseType: 'Rejected', levels: [{ certification: 'Bronze', assessmentFee: 10000, coupon: null, hasCouponRows: false }],
      rows: [{ ...row(9, 'Bronze', 0, 0, 10000), enterpriseTypee: 'Rejected' }],
    });
    await settle();
    expect(el.textContent).toContain('no subsidy and no joining reward');
    expect(el.querySelector('section[aria-labelledby="fs-structure"] tbody button')).toBeNull();
    expect(button('Applying again after a rejection').getAttribute('aria-pressed')).toBe('true');
    expect(el.querySelector('button[data-level="Bronze"]')!.textContent).not.toContain('Joining reward');
    // 2026-12-17: a fee type, not an enterprise type; the levels still without it are named over the page.
    expect(el.querySelector('[role=group][aria-label="Enterprise type"]')!.textContent).not.toContain('Applying again');
    expect(el.querySelector('.registration-title + .page-sub')!.textContent).toContain('units applying again after a rejection');
    expect(el.querySelector('[data-no-rejected-fee]')!.textContent!.replace(/\s+/g, ' ').trim()).toBe(
      'Silver, Gold, ZED-X: No Rejected fee set: rejected units pay the full fee of their enterprise type, without subsidy. ' +
      'A rejected ZED-X or added-level application counts only when it was paid through the payment gateway; otherwise the unit pays the usual fee with subsidy.');
  });

  it('reads the fees for applying again once a fee set, with no warning while every level has one (2026-12-17)', async () => {
    expect(el.querySelector('[data-no-rejected-fee]')).toBeNull();
    button('Small', el.querySelector('[role=group][aria-label="Enterprise type"]')!).click();
    await settle();
    http.expectOne('/api/staff/fees/Small').flush({ ...micro, enterpriseType: 'Small' });
    await settle();
    // Read once per fee set: no second request for the same set.
    expect(http.match((r) => r.url === '/api/staff/fees/Rejected').length).toBe(0);
  });

  it('has the Recertification fee: the full fee to re-certify a level, without subsidy edits', async () => {
    button('Recertification', el.querySelector('[role=group][aria-label="Full fee for"]')!).click();
    await settle();
    http.expectOne('/api/staff/fees/Recertification').flush({
      enterpriseType: 'Recertification', levels: [{ certification: 'Silver', assessmentFee: 40000, coupon: null, hasCouponRows: false }],
      rows: [{ ...row(10, 'Silver', 0, 0, 40000), enterpriseTypee: 'RECERTIFICATION' }],
    });
    await settle();
    expect(el.textContent).toContain('Units re-certifying a level pay this full fee');
    expect(el.textContent).toContain('separate from the fee for applying again after a rejection');
    expect(el.querySelector('section[aria-labelledby="fs-structure"] tbody button')).toBeNull();
    expect(el.querySelector('#fs-reward')).toBeNull();
  });

  it('offers Add fees for a level without fees and sends the fee, reward, shares and the other types', async () => {
    (el.querySelector('button[data-level="ZEDX"]') as HTMLButtonElement).click();
    await settle();
    const add = el.querySelector('section[aria-labelledby="fs-add"]')!;
    expect(add.textContent).toContain('No fees are set for Micro ZED-X');
    expect(add.textContent).toContain('Creates 18 rows for Micro ZED-X');
    expect([...add.querySelectorAll('label')].map((l) => l.textContent!.trim())).toContain('Additional subsidy, WOM (%)');

    button('Add Fees', add).click();
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please enter the fee and the General subsidy.');

    await typeIn('#fs-add-fee', '50000');
    await typeIn('#fs-add-reward', '5000');
    await typeIn('#fs-add-general', '80');
    await typeIn('#fs-add-cat-2', '10');
    button('Add Fees', el.querySelector('section[aria-labelledby="fs-add"]')!).click();
    await settle();
    const req = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/fees/Micro/add');
    expect(req.request.body).toEqual({
      certification: 'ZEDX', assessmentFee: 50000, reward: 5000, generalShare: 80, additionalShares: { 2: 10 }, alsoTypes: ['Small', 'Medium'],
    });
    req.flush({ message: 'Fees added for Micro, Small, Medium ZED-X.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Fees added');
  });

  describe('fee sets by date of effect', () => {
    const iso = (days: number) => { const d = new Date(); d.setDate(d.getDate() + days); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
    const dmy = (v: string) => v.split('-').reverse().join('-');
    const past = { key: 'initial', from: null, to: iso(-11), status: 'past' as const, rows: 5 };
    const current = { key: iso(-10), from: iso(-10), to: iso(19), status: 'current' as const, rows: 5 };
    const future = { key: iso(20), from: iso(20), to: null, status: 'future' as const, rows: 5 };
    const select = () => el.querySelector('#fs-set') as HTMLSelectElement;
    const choose = async (value: string) => { select().value = value; select().dispatchEvent(new Event('change')); await settle(); };

    beforeEach(async () => {
      http.expectOne('/api/staff/fees/sets').flush({ sets: [past, current, future] });
      await settle();
    });

    it('lists the sets and shows the set in force, with the next one announced', async () => {
      // The first load had no set from the server; the page shows the set the server picks.
      expect([...select().options].map((o) => o.textContent!.trim())).toEqual([
        `Until ${dmy(past.to)} (ended)`, `${dmy(current.from)} – ${dmy(current.to)} (in force)`, `From ${dmy(future.from)} (future)`, '+ New fee set']);
    });

    it('shows an ended set read-only', async () => {
      await choose('initial');
      http.expectOne((r) => r.urlWithParams === '/api/staff/fees/Micro?set=initial').flush({ ...micro, set: past });
      await settle();
      expect(el.querySelector('[data-set-note]')!.textContent).toContain(`Units paid these fees until ${dmy(past.to)}`);
      expect((el.querySelector('#fs-fee') as HTMLInputElement).disabled).toBe(true);
      expect(button('Save Fee').disabled).toBe(true);
      expect(button('Edit')).toBeUndefined();
    });

    it('changes a future set only, and deletes it', async () => {
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      await choose(future.key);
      http.expectOne((r) => r.urlWithParams === `/api/staff/fees/Micro?set=${future.key}`).flush({ ...micro, set: future });
      await settle();
      expect(el.querySelector('[data-set-note]')!.textContent).toContain(`Units pay these fees from ${dmy(future.from!)}`);
      await typeIn('#fs-fee', '12000');
      button('Save Fee').click();
      await settle();
      const put = http.expectOne((r) => r.method === 'PUT' && r.urlWithParams === `/api/staff/fees/Micro?set=${future.key}`);
      expect(put.request.body.levels[0].assessmentFee).toBe(12000);
      put.flush({ message: 'Data updated.' });
      await settle();
      http.expectOne((r) => r.urlWithParams === `/api/staff/fees/Micro?set=${future.key}`).flush({ ...micro, set: future });
      await settle();

      button('Delete Fee Set').click();
      await settle();
      http.expectOne((r) => r.method === 'DELETE' && r.url === `/api/staff/fees/sets/${future.key}`).flush({ message: 'Deleted.' });
      await settle();
      http.expectOne('/api/staff/fees/Micro').flush({ ...micro, set: current });
      await settle();
      expect(el.querySelector('.alert-success')!.textContent).toContain('Deleted.');
    });

    it('adds a new set from a date and opens it', async () => {
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      await choose('new');
      button('Add Fee Set').click();
      await settle();
      expect(el.querySelector('.alert-danger')!.textContent).toContain('Please enter the date of effect.');
      await typeIn('#fs-set-from', iso(5));
      button('Add Fee Set').click();
      await settle();
      const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/fees/sets');
      expect(post.request.body).toEqual({ from: iso(5) });
      post.flush({ message: 'New fee set added.' });
      await settle();
      http.expectOne((r) => r.urlWithParams === `/api/staff/fees/Micro?set=${iso(5)}`).flush({ ...micro, set: { key: iso(5), from: iso(5), to: iso(19), status: 'future', rows: 5 } });
      await settle();
      expect(el.querySelector('.alert-success')!.textContent).toContain('New fee set added.');
    });
  });
});

describe('FeeStructurePage with a level the Admin added', () => {
  let fixture: ComponentFixture<FeeStructurePage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function open(query: Record<string, string> = {}) {
    setAllLevels([
      { code: 'Bronze', name: 'Bronze', isEnabled: true, assessmentMode: 'Desktop', logoUrl: null, orderNo: 10 },
      { code: 'Silver', name: 'Silver', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 20 },
      { code: 'Gold', name: 'Gold', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 30 },
      { code: 'ZEDX', name: 'ZED-X', isEnabled: true, assessmentMode: 'Site', logoUrl: null, orderNo: 40 },
      { code: 'PLATINUM', name: 'Platinum', isEnabled: false, assessmentMode: 'Site', logoUrl: null, orderNo: 50 },
    ]);
    await TestBed.configureTestingModule({
      imports: [FeeStructurePage],
      providers: [provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }],
    }).compileComponents();
    fixture = TestBed.createComponent(FeeStructurePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
    flushGaps(http);
    await settle();
  }

  afterEach(() => {
    flushSwitches(http);
    http.verify();
    setAllLevels(null);
  });

  it('has a tab for it, disabled levels too, and adds its fees', async () => {
    await open();
    expect([...el.querySelectorAll('nav[aria-label="Certification level"] button')].map((b) => b.getAttribute('data-level')))
      .toEqual(['Bronze', 'Silver', 'Gold', 'ZEDX', 'PLATINUM']);
    const card = el.querySelector('button[data-level="PLATINUM"]') as HTMLButtonElement;
    expect(card.textContent).toContain('Platinum');
    expect(card.textContent).toContain('No fee set for Micro');
    card.click();
    await settle();
    expect(el.querySelector('h3')!.textContent).toContain('Fee Structure — Platinum');
    const add = el.querySelector('section[aria-labelledby="fs-add"]')!;
    expect(add.textContent).toContain('No fees are set for Micro Platinum');
    const typeIn = async (selector: string, value: string) => {
      const input = el.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
      await settle();
    };
    await typeIn('#fs-add-fee', '60000');
    await typeIn('#fs-add-general', '50');
    ([...add.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Add Fees') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/fees/Micro/add');
    expect(req.request.body).toEqual(expect.objectContaining({ certification: 'PLATINUM', assessmentFee: 60000, generalShare: 50 }));
    req.flush({ message: 'Fees added for Micro, Small, Medium Platinum.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(micro);
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Fees added');
  });

  it('opens on the level the checklist named (?level=), even without fees', async () => {
    await open({ level: 'PLATINUM' });
    expect(el.querySelector('button[data-level="PLATINUM"]')!.getAttribute('aria-pressed')).toBe('true');
    expect(el.querySelector('section[aria-labelledby="fs-add"]')!.textContent).toContain('No fees are set for Micro Platinum');
  });
});

describe('FeeStructurePage on Consultancy', () => {
  let fixture: ComponentFixture<FeeStructurePage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (text: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  const codes = () => [...el.querySelectorAll('section[aria-labelledby="fs-structure"] td.fs-code')].map((c) => c.textContent!.trim());
  const milestone = (r: FeeRow, m: string): FeeRow => ({ ...r, mileStone: m });
  const handholding: FeesResponse = {
    enterpriseType: 'Micro', groupBy: 'MileStone',
    levels: [
      { certification: '1', assessmentFee: 150000, coupon: 1000, hasCouponRows: true, level: 'Silver' },
      { certification: '2', assessmentFee: 150000, coupon: null, hasCouponRows: false, level: 'Silver' },
      { certification: '3', assessmentFee: 100000, coupon: null, hasCouponRows: false, level: 'Silver' },
      { certification: '1', assessmentFee: 250000, coupon: null, hasCouponRows: false, level: 'Gold' },
    ],
    rows: [
      milestone(row(11, 'Silver', 0, 90, 150000), '1'), milestone(row(12, 'Silver', 1, 95, 150000), '1'),
      milestone(row(13, 'Gold', 0, 90, 250000), '1'), milestone(row(14, 'Silver', 0, 90, 150000, 1000), '1'),
      milestone(row(15, 'Silver', 0, 90, 150000), '2'), milestone(row(16, 'Silver', 0, 90, 100000), '3'),
      { ...milestone(row(17, 'Silver', 0, 90, 400000), '1'), payAllAtMilestone1: true, payAllFrom: '2027-01-01' },
    ],
    schedule: { payAllAtMilestone1: true, from: '2027-01-01', prepared: true },
  };

  beforeEach(async () => {
    sessionStorage.setItem('zed.adminPortal', 'consultancy');
    await TestBed.configureTestingModule({ imports: [FeeStructurePage], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(FeeStructurePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(handholding);
    await settle();
  });

  afterEach(() => {
    flushSwitches(http);
    http.verify();
    sessionStorage.clear();
  });

  it('shows the fees of the handholding level per milestone, Silver and Gold separately', async () => {
    expect(el.querySelector('h3')!.textContent).toContain('Handholding Fee — Silver, Milestone 1');
    expect(el.querySelector('button[data-level="3"]')!.textContent).toContain('1,00,000');
    // Silver milestone 1 only (not Gold's row, nor the pay-all row).
    expect(codes()).toEqual(['GEN', 'GEN', 'SC']);
    expect(el.querySelector('[data-testid="hh-total"]')!.textContent).toContain('4,00,000');
    // The milestone fee only: its joining reward stays as stored.
    expect(el.querySelector('#fs-reward')).toBeNull();

    button('Gold', el.querySelector('[aria-label="Handholding level"]')!).click();
    await settle();
    expect(el.querySelector('h3')!.textContent).toContain('Gold, Milestone 1');
    expect(codes()).toEqual(['GEN']);
    expect(el.querySelector('button[data-level="2"]')!.textContent).toContain('No fee set for Micro');
    expect(el.querySelector('[data-testid="hh-total"]')).toBeNull();
    expect((el.querySelector('#fs-fee') as HTMLInputElement).value).toBe('250000');
  });

  it('saves the fee of the level and milestone and edits the share of the level', async () => {
    const fee = el.querySelector('#fs-fee') as HTMLInputElement;
    fee.value = '160000';
    fee.dispatchEvent(new Event('input'));
    await settle();
    button('Save Fee').click();
    await settle();
    const save = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/fees/Micro');
    expect(save.request.body).toEqual({ levels: [{ certification: '1', assessmentFee: 160000, coupon: null, level: 'Silver' }] });
    save.flush({ message: 'Data updated.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(handholding);
    await settle();

    (el.querySelector('section[aria-labelledby="fs-structure"] tbody button') as HTMLButtonElement).click();
    await settle();
    expect(el.querySelector('.modal')!.textContent).toContain('Apply to all three milestones of Silver');
    button('Save Share', el.querySelector('.modal')!).click();
    await settle();
    const share = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/fees/Micro/subsidy');
    expect(share.request.body).toMatchObject({ certification: '1', category: 0, allLevels: true, level: 'Silver' });
    share.flush({ message: 'Subsidy share updated.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(handholding);
    await settle();
  });

  it('shows what milestone 1 charges for all three and switches the schedule back to milestone by milestone', async () => {
    const payAll = el.querySelector('section[aria-labelledby="fs-payall"]')!;
    expect(payAll.textContent).toContain('From 01-01-2027');
    expect(payAll.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.querySelector('section[aria-labelledby="fs-schedule"]')!.textContent).toContain('All at milestone 1 from 01-01-2027');
    expect((el.querySelector('#fs-sched-from') as HTMLInputElement).value).toBe('2027-01-01');

    const each = el.querySelector('#fs-sched-each') as HTMLInputElement;
    each.click();
    await settle();
    expect(el.querySelector('#fs-sched-from')).toBeNull();
    button('Save Schedule').click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/fees/schedule');
    expect(put.request.body).toEqual({ payAllAtMilestone1: false, from: null });
    put.flush({ message: 'Units starting handholding now pay milestone by milestone.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush({ ...handholding, schedule: { payAllAtMilestone1: false, from: null, prepared: true } });
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('milestone by milestone');
    expect(el.querySelector('section[aria-labelledby="fs-payall"]')!.textContent).toContain('Schedule off');

    // On again: the date is needed.
    (el.querySelector('#fs-sched-all') as HTMLInputElement).click();
    await settle();
    button('Save Schedule').click();
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please enter the date');
  });

  it('adds a milestone for the level shown, and for the other level when it has none either', async () => {
    (el.querySelector('button[data-level="2"]') as HTMLButtonElement).click();
    await settle();
    button('Gold', el.querySelector('[aria-label="Handholding level"]')!).click();
    await settle();
    const add = () => el.querySelector('section[aria-labelledby="fs-add"]')!;
    // Silver has milestone 2: Gold's rows are made, and ZED-X's (2026-11-16), which has none either.
    expect(add().textContent).toContain('Creates 36 rows for Micro Gold and ZED-X Milestone 2');
    expect(el.querySelector('label[for="fs-add-level"]')!.textContent).toContain('Also add ZED-X milestone 2');
    (el.querySelector('#fs-add-fee') as HTMLInputElement).value = '50000';
    el.querySelector('#fs-add-fee')!.dispatchEvent(new Event('input'));
    (el.querySelector('#fs-add-general') as HTMLInputElement).value = '80';
    el.querySelector('#fs-add-general')!.dispatchEvent(new Event('input'));
    await settle();
    button('Add Fees', add()).click();
    await settle();
    const req = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/fees/Micro/add');
    expect(req.request.body).toMatchObject({ certification: '2', assessmentFee: 50000, levels: ['Gold', 'ZEDX'] });
    req.flush({ message: 'Fees added for Micro Gold milestone 2.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(handholding);
    await settle();
  });
});

describe('FeeStructurePage on Surveillance (a fee per surveillance round, migration 0125)', () => {
  let fixture: ComponentFixture<FeeStructurePage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (text: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  const roundSwitch = () => el.querySelector('[data-rounds]') as HTMLElement;
  const rounds = {
    offered: [1, 2],
    levels: [{ certification: 'Bronze', count: 1 }, { certification: 'Silver', count: 2 }, { certification: 'Gold', count: 2 }],
    fees: [
      { round: 0, certification: 'Silver', assessmentFee: 20000, msmePays: 4720 },
      { round: 0, certification: 'Gold', assessmentFee: 25000, msmePays: 5900 },
      { round: 2, certification: 'Silver', assessmentFee: 30000, msmePays: 7080 },
    ],
  };
  const every: FeesResponse = {
    enterpriseType: 'Micro',
    levels: [
      { certification: 'Silver', assessmentFee: 20000, coupon: null, hasCouponRows: false },
      { certification: 'Gold', assessmentFee: 25000, coupon: null, hasCouponRows: false },
    ],
    rows: [row(1, 'Silver', 0, 80, 20000), row(2, 'Gold', 0, 80, 25000)],
    round: null, rounds,
  };
  const second: FeesResponse = {
    enterpriseType: 'Micro',
    levels: [{ certification: 'Silver', assessmentFee: 30000, coupon: null, hasCouponRows: false }],
    rows: [{ ...row(11, 'Silver', 0, 80, 30000), surveillanceNo: 2 }],
    round: 2, rounds,
  };

  beforeEach(async () => {
    sessionStorage.setItem('zed.adminPortal', 'surveillance');
    await TestBed.configureTestingModule({
      imports: [FeeStructurePage],
      providers: [provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ level: 'Silver' }) } } }],
    }).compileComponents();
    fixture = TestBed.createComponent(FeeStructurePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/fees/Micro').flush(every);
    await settle();
  });

  afterEach(() => {
    flushSwitches(http);
    http.verify();
    sessionStorage.clear();
  });

  it("switches between the fee for every round and a round, and shows each level's round fees", async () => {
    expect([...roundSwitch().querySelectorAll('button')].map((b) => b.textContent!.trim())).toEqual(['Every round', '1st surveillance', '2nd surveillance']);
    expect(roundSwitch().textContent).toContain('unless a round of the level has a fee of its own');
    // Every round: Silver's card names the 2nd surveillance's own fee.
    expect(el.querySelector('button[data-level="Silver"]')!.textContent).toContain('2nd surveillance: ₹ 30,000');

    button('2nd surveillance', roundSwitch()).click();
    await settle();
    http.expectOne('/api/staff/fees/Micro?round=2').flush(second);
    await settle();
    expect(el.querySelector('button[data-level="Silver"]')!.textContent).toContain('Own fee for this round');
    // Gold has no fee of its own for the 2nd surveillance: it pays the fee for every round.
    expect(el.querySelector('button[data-level="Gold"]')!.textContent).toContain('25,000');
    expect(el.querySelector('button[data-level="Gold"]')!.textContent).toContain('Same as every round');
    expect(el.querySelector('section[aria-labelledby="fs-rates"] h5')!.textContent).toContain('2nd surveillance');
    expect((el.querySelector('#fs-fee') as HTMLInputElement).value).toBe('30000');

    // Saving changes the round's own fee (?round=2).
    const fee = el.querySelector('#fs-fee') as HTMLInputElement;
    fee.value = '32000';
    fee.dispatchEvent(new Event('input'));
    await settle();
    button('Save Fee').click();
    await settle();
    const save = http.expectOne((r) => r.method === 'PUT' && r.urlWithParams === '/api/staff/fees/Micro?round=2');
    expect(save.request.body).toEqual({ levels: [{ certification: 'Silver', assessmentFee: 32000, coupon: null }] });
    save.flush({ message: 'Data updated.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro?round=2').flush(second);
    await settle();
  });

  it('sets a separate fee for a round of a level, and goes back to the fee for every round', async () => {
    button('1st surveillance', roundSwitch()).click();
    await settle();
    http.expectOne('/api/staff/fees/Micro?round=1').flush({ ...second, levels: [], rows: [], round: 1 });
    await settle();
    const card = () => el.querySelector('[data-round-card]') as HTMLElement;
    expect(card().textContent).toContain('Fee for the 1st surveillance');
    expect(card().textContent).toContain('pay the fee for every round: ₹ 20,000 + GST');
    expect(el.querySelector('section[aria-labelledby="fs-add"]')).toBeNull();
    button('Set Separate Fee', card()).click();
    await settle();
    const add = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff/fees/Micro/rounds');
    expect(add.request.body).toEqual({ certification: 'Silver', round: 1 });
    add.flush({ message: 'The 1st surveillance of Micro Silver now has a fee of its own.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro?round=1').flush({
      ...second, round: 1, rows: [{ ...row(21, 'Silver', 0, 80, 20000), surveillanceNo: 1 }],
      levels: [{ certification: 'Silver', assessmentFee: 20000, coupon: null, hasCouponRows: false }],
    });
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('fee of its own');

    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button('Use the Fee for Every Round', el.querySelector('[data-own-round]')!).click();
    await settle();
    const remove = http.expectOne((r) => r.method === 'DELETE' && r.url === '/api/staff/fees/Micro/rounds/1/Silver');
    remove.flush({ message: 'The 1st surveillance of Micro Silver pays the fee for every round again.' });
    await settle();
    http.expectOne('/api/staff/fees/Micro?round=1').flush({ ...second, levels: [], rows: [], round: 1 });
    await settle();
    expect(card()).not.toBeNull();
  });

  it('offers no separate fee for a round the level does not have, and says the share is for every round', async () => {
    (el.querySelector('button[data-level="Bronze"]') as HTMLButtonElement).click();
    await settle();
    button('2nd surveillance', roundSwitch()).click();
    await settle();
    http.expectOne('/api/staff/fees/Micro?round=2').flush(second);
    await settle();
    const card = el.querySelector('[data-round-card]') as HTMLElement;
    expect(card.textContent).toContain('Bronze has one surveillance round');
    expect(button('Set Separate Fee', card)).toBeUndefined();

    (el.querySelector('button[data-level="Silver"]') as HTMLButtonElement).click();
    await settle();
    (el.querySelector('section[aria-labelledby="fs-structure"] tbody button') as HTMLButtonElement).click();
    await settle();
    (el.querySelector('#fs-all') as HTMLInputElement).click();
    await settle();
    expect(el.querySelector('.modal')!.textContent).toContain('Every surveillance round gets the same share.');
  });
});
