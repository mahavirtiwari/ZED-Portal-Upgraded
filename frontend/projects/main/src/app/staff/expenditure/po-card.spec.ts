import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '@zed/shared';
import { PoItem, PoView } from './expenditure.api';
import { PoCard } from './po-card';

const view = (canEdit = true): PoView => ({
  partyId: 'ZEDAA0080', partyName: 'Mahavir Agency', canEdit, poRequired: false,
  levelOptions: [{ code: 'Bronze', name: 'Bronze' }, { code: 'Silver', name: 'Silver' }, { code: 'Gold', name: 'Gold' }, { code: 'ZEDX', name: 'ZED-X (Export)' }],
  levels: [
    { level: 'Bronze', name: 'Bronze', cases: 500, used: 312, inProgress: 0, left: 188, percent: 62, state: 'Open', pos: [{ id: 1, poNumber: 'QCI/ZED/PO/2026/114', poDate: '2026-04-02', cases: 500, remarks: 'Amendment approved on file no. 12', hasFile: true }] },
    { level: 'Silver', name: 'Silver', cases: 120, used: 106, inProgress: 5, left: 9, percent: 92, state: 'Low', pos: [{ id: 2, poNumber: 'QCI/ZED/PO/2026/115', poDate: '2026-04-02', cases: 120 }] },
    { level: 'Gold', name: 'Gold', cases: 40, used: 40, inProgress: 0, left: 0, percent: 100, state: 'Stopped', pos: [{ id: 3, poNumber: 'QCI/ZED/PO/2026/116', poDate: '2026-04-02', cases: 40 }] },
  ],
});

/** Gold with 12 POs over several years (2026-12-15: "If there will be lot of POs"). */
const many = (): PoView => {
  const v = view();
  v.levels[2].pos = Array.from({ length: 12 }, (_, i): PoItem => ({ id: 100 + i, poNumber: `QCI/ZED/PO/${2020 + Math.floor(i / 2)}/${300 + i}`,
    poDate: `${2020 + Math.floor(i / 2)}-0${(i % 2) + 4}-01`, cases: 10, remarks: i === 3 ? 'Special order for Gujarat' : null }));
  return v;
};

describe('PoCard (side panel)', () => {
  let fixture: ComponentFixture<PoCard>;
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
  const type = async (input: Element | null, value: string) => {
    const i = input as HTMLInputElement | HTMLSelectElement;
    i.value = value;
    i.dispatchEvent(new Event(i instanceof HTMLSelectElement ? 'change' : 'input'));
    await settle();
  };
  const card = (i: number) => el.querySelector(`[data-draft="${i}"]`) as HTMLElement;
  const fill = async (i: number, level: string, number: string, date: string, cases: string) => {
    await type(card(i).querySelector('[data-f="level"]'), level);
    await type(card(i).querySelector('[data-f="poNumber"]'), number);
    await type(card(i).querySelector('[data-f="poDate"]'), date);
    await type(card(i).querySelector('[data-f="cases"]'), cases);
  };

  async function create(v: PoView, roleId = 0) {
    await TestBed.configureTestingModule({ imports: [PoCard], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    if (roleId) TestBed.inject(AuthService).setUser({ userId: 'MASTER1', userName: 'Master', roleId, role: 'MasterAdmin', subRoles: [] });
    fixture = TestBed.createComponent(PoCard);
    fixture.componentRef.setInput('partyId', 'ZEDAA0080');
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po' && r.params.get('partyId') === 'ZEDAA0080').flush(v);
    await settle();
    if (roleId) {
      http.expectOne((r) => r.url === '/api/staff/expenditure/po/history').flush([{ id: 1, level: 'Gold', levelName: 'Gold', type: 'Added', reason: null, casesBefore: null, casesAfter: 40, details: null, by: 'Master', on: '2026-04-02' }]);
      await settle();
    }
  }

  afterEach(() => http.verify());

  it('is a side panel with a card per level of the portal: used of cases, the meter and the chip', async () => {
    await create(view());
    expect(el.querySelector('zed-side-drawer [data-drawer="po-panel"]')).not.toBeNull();
    expect(el.querySelector('.sd-head')!.textContent).toContain('Mahavir Agency · ZEDAA0080');
    const cards = [...el.querySelectorAll('.po-lv')];
    expect(cards.map((c) => c.querySelector('.po-chip')!.textContent!.trim())).toEqual(['Open', 'Low', 'Stopped', 'No PO']);
    expect(cards[0].textContent).toContain('312 of 500 used');
    expect(cards[1].querySelector('.po-meter i')!.classList).toContain('w');
    expect(cards[2].querySelector('.po-meter i')!.classList).toContain('b');
    expect(cards[3].textContent).toContain('No limit until a PO is added');
    // On record: grouped by level, Reopen only on Low and Stopped, the remarks and the PO copy.
    const groups = [...el.querySelectorAll('.po-grp')];
    expect(groups.map((g) => g.querySelector('.po-chip')!.textContent!.trim())).toEqual(['Open · 188 left', 'Low · 9 left', 'Stopped · 0 left']);
    expect(button('Reopen', groups[0])).toBeUndefined();
    expect(button('Reopen', groups[2])).toBeTruthy();
    expect(groups[0].textContent).toContain('Amendment approved on file no. 12');
    expect(groups[0].querySelector('[data-copy="1"]')).not.toBeNull();
    expect(groups[1].querySelector('[data-copy]')).toBeNull();
  });

  it('adds another card, asks a reason where the level has a PO, and saves them together (bulk)', async () => {
    await create(view());
    expect(el.querySelectorAll('.po-draft').length).toBe(1);
    expect((card(0).querySelector('[data-f="level"]') as HTMLSelectElement).value).toBe('ZEDX');
    await fill(0, 'ZEDX', 'QCI/ZED/PO/2026/118', '2026-12-12', '25');
    expect(card(0).querySelector('[data-f="reason"]')).toBeNull();
    button('+ Add another PO')!.click();
    await settle();
    expect(el.querySelectorAll('.po-draft').length).toBe(2);
    await fill(1, 'Silver', 'QCI/ZED/PO/2026/119', '2026-12-12', '30');
    // Silver already has a PO: a reason.
    expect(card(1).querySelector('[data-f="reason"]')).not.toBeNull();
    await type(card(1).querySelector('[data-f="reason"]'), 'More units');
    expect(el.querySelector('.po-total')!.textContent).toContain('2 purchase orders to save');
    expect(el.querySelector('.po-total')!.textContent).toContain('55');
    expect(el.querySelector('[data-save]')!.textContent!.trim()).toBe('Save 2 purchase orders');
    (el.querySelector('[data-save]') as HTMLButtonElement).click();
    await settle();
    const req = http.expectOne({ method: 'POST', url: '/api/staff/expenditure/po/bulk' });
    const body = req.request.body as FormData;
    expect(body.get('partyId')).toBe('ZEDAA0080');
    expect([body.get('items[0].level'), body.get('items[0].poNumber'), body.get('items[0].cases')]).toEqual(['ZEDX', 'QCI/ZED/PO/2026/118', '25']);
    expect([body.get('items[1].level'), body.get('items[1].reason')]).toEqual(['Silver', 'More units']);
    req.flush({ message: '2 purchase orders saved.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po').flush(view());
    await settle();
    expect(el.querySelectorAll('.po-draft').length).toBe(1);
  });

  it('asks a reason on the second card of one level in the same save', async () => {
    await create(view());
    await fill(0, 'ZEDX', 'PO-1', '2026-12-12', '5');
    button('+ Add another PO')!.click();
    await settle();
    await type(card(1).querySelector('[data-f="level"]'), 'ZEDX');
    expect(card(1).querySelector('[data-f="reason"]')).not.toBeNull();
  });

  it('marks each card with its own problems, from the browser and from the server', async () => {
    await create(view());
    // A PO number already used shows as it is typed.
    await type(card(0).querySelector('[data-f="poNumber"]'), 'qci/zed/po/2026/115');
    expect(card(0).querySelector('[data-err="poNumber"]')!.textContent).toContain('Already used for this agency (Silver, 02 Apr 2026).');
    button('+ Add another PO')!.click();
    await settle();
    (el.querySelector('[data-save]') as HTMLButtonElement).click();
    await settle();
    expect(card(0).querySelector('[data-err="poDate"]')).not.toBeNull();
    expect(card(1).querySelector('[data-err="poNumber"]')).not.toBeNull();
    expect(el.querySelector('.po-err')!.textContent).toContain('Please correct the purchase orders marked below.');
    http.expectNone((r) => r.url === '/api/staff/expenditure/po/bulk');

    // The browser's checks pass; the server answers a problem of card 2.
    await fill(0, 'ZEDX', 'PO-1', '2026-12-12', '5');
    await fill(1, 'Bronze', 'PO-2', '2026-12-12', '5');
    await type(card(1).querySelector('[data-f="reason"]'), 'Second');
    (el.querySelector('[data-save]') as HTMLButtonElement).click();
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po/bulk').flush(
      { title: 'Please correct the purchase orders marked below.', errors: [{ index: 1, field: 'poNumber', message: 'Already used for this agency (Gold, 01 Apr 2025).' }] },
      { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(card(1).querySelector('[data-err="poNumber"]')!.textContent).toContain('Gold, 01 Apr 2025');
    expect(card(0).querySelector('.po-ferr')).toBeNull();
    // Changing the field clears the server's problem.
    await type(card(1).querySelector('[data-f="poNumber"]'), 'PO-3');
    expect(card(1).querySelector('[data-err="poNumber"]')).toBeNull();
  });

  it('edits a PO inside the panel with its remarks', async () => {
    await create(view());
    button('Edit', el.querySelector('[data-po-row="2"]')!)!.click();
    await settle();
    const form = el.querySelector('form[data-form="edit"]')!;
    expect(form.closest('[data-group="Silver"]')).not.toBeNull();
    await type(form.querySelector('input[name="remarks"]'), 'Corrected');
    form.dispatchEvent(new Event('submit'));
    await settle();
    const req = http.expectOne({ method: 'PUT', url: '/api/staff/expenditure/po/2' });
    expect(req.request.body.remarks).toBe('Corrected');
    req.flush({ message: 'Purchase order saved.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po').flush(view());
    await settle();
    expect(el.querySelector('form[data-form="edit"]')).toBeNull();
  });

  it('reopens a used-up level with a reason and extra cases, inside the panel', async () => {
    await create(view());
    button('Reopen', el.querySelector('[data-group="Gold"]')!)!.click();
    await settle();
    const form = el.querySelector('[data-group="Gold"] form[data-form="reopen"]')!;
    await type(form.querySelector('textarea[name="reason"]'), 'More units in Gujarat');
    await type(form.querySelector('input[name="extra"]'), '20');
    form.dispatchEvent(new Event('submit'));
    await settle();
    const req = http.expectOne({ method: 'POST', url: '/api/staff/expenditure/po/reopen' });
    expect(req.request.body).toEqual({ partyId: 'ZEDAA0080', level: 'Gold', reason: 'More units in Gujarat', extraCases: 20 });
    req.flush({ message: 'Reopened.' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po').flush(view());
    await settle();
    expect(el.querySelector('form[data-form="reopen"]')).toBeNull();
  });

  it('is read-only without the right to change', async () => {
    await create(view(false));
    expect(el.querySelector('.po-add')).toBeNull();
    expect(button('Edit')).toBeUndefined();
    expect(button('Reopen')).toBeUndefined();
    expect(button('Close')).toBeTruthy();
  });

  it('shows the History tab with its count to the master admin, and closes', async () => {
    await create(view(), 7);
    const tab = el.querySelector('[data-po-tab="history"]') as HTMLButtonElement;
    expect(tab.textContent!.trim()).toBe('History (1)');
    tab.click();
    await settle();
    expect(el.querySelector('.po-table tbody')!.textContent).toContain('PO added');
    let closed = 0;
    fixture.componentInstance.closed.subscribe(() => closed++);
    (el.querySelector('.sd-x') as HTMLButtonElement).click();
    expect(closed).toBe(1);
  });

  it("shows the agency's one-time GSTIN and PAN read-only (2026-11-18)", async () => {
    await create({ ...view(), tax: { available: true, submitted: true, gstin: '27AAPFU0939F1ZV', pan: 'AAPFU0939F', hasGstFile: true, hasPanFile: true,
      submittedOn: '2026-11-18T05:00:00', submittedBy: 'ZEDAA0080', suggestedGstin: null } });
    const tax = el.querySelector('zed-tax-details')!;
    expect(tax.textContent).toContain('27AAPFU0939F1ZV');
    expect(tax.querySelector('input')).toBeNull();
  });

  describe('with many POs', () => {
    it('shows the latest 5 of a level, newest first, then "Show all N"; a big group starts closed', async () => {
      await create(many());
      const gold = () => el.querySelector('[data-group="Gold"]') as HTMLElement;
      expect(gold().querySelector('table')).toBeNull();
      expect(gold().textContent).toContain('12 POs');
      (gold().querySelector('[data-toggle="Gold"]') as HTMLButtonElement).click();
      await settle();
      let rows = [...gold().querySelectorAll('tbody tr')];
      expect(rows.length).toBe(5);
      expect(rows[0].textContent).toContain('QCI/ZED/PO/2025/311');
      (gold().querySelector('[data-show-all="Gold"]') as HTMLButtonElement).click();
      await settle();
      rows = [...gold().querySelectorAll('tbody tr')];
      expect(rows.length).toBe(12);
      expect(gold().querySelector('[data-show-all]')).toBeNull();
      // Oldest first.
      await type(el.querySelector('select[name="poSort"]'), 'old');
      expect(gold().querySelector('tbody tr')!.textContent).toContain('QCI/ZED/PO/2020/300');
      // Collapsed again.
      (gold().querySelector('[data-toggle="Gold"]') as HTMLButtonElement).click();
      await settle();
      expect(gold().querySelector('table')).toBeNull();
    });

    it('filters by the level chips with their counts and searches the PO number and remarks', async () => {
      await create(many());
      const chips = [...el.querySelectorAll('.po-fchip')].map((c) => c.textContent!.trim());
      expect(chips).toEqual(['All 14', 'Bronze 1', 'Silver 1', 'Gold 12']);
      (el.querySelector('[data-chip="Silver"]') as HTMLButtonElement).click();
      await settle();
      expect([...el.querySelectorAll('.po-grp')].map((g) => g.getAttribute('data-group'))).toEqual(['Silver']);
      (el.querySelector('[data-chip=""]') as HTMLButtonElement).click();
      await settle();
      // A search opens the group that holds a match.
      await type(el.querySelector('input[name="poSearch"]'), 'gujarat');
      const groups = [...el.querySelectorAll('.po-grp')];
      expect(groups.map((g) => g.getAttribute('data-group'))).toEqual(['Gold']);
      expect([...groups[0].querySelectorAll('tbody tr')].map((r) => r.getAttribute('data-po-row'))).toEqual(['103']);
      await type(el.querySelector('input[name="poSearch"]'), '2026/115');
      expect([...el.querySelectorAll('.po-grp')].map((g) => g.getAttribute('data-group'))).toEqual(['Silver']);
      await type(el.querySelector('input[name="poSearch"]'), 'nothing like this');
      expect(el.querySelector('.po-grp')).toBeNull();
      expect(el.textContent).toContain('No purchase order matches the search.');
    });
  });
});

describe('PoCard test PO tick', () => {
  async function make(portal: 'consultancy' | null) {
    await TestBed.configureTestingModule({ imports: [PoCard], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    TestBed.inject(AuthService).setUser({ userId: 'ADMIN1', userName: 'Admin', roleId: 1, role: 'Admin', subRoles: [] });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(PoCard);
    fixture.componentRef.setInput('partyId', 'ZEDAA0080');
    if (portal) fixture.componentRef.setInput('portal', portal);
    const settle = async () => {
      fixture.detectChanges();
      await new Promise((r) => setTimeout(r));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { http, fixture, settle };
  }

  it('shows a test PO chip and gives the Admin its tick', async () => {
    const { http, fixture, settle } = await make(null);
    await settle();
    const v = view(false);
    v.levels[1].pos[0].isTest = true;
    http.expectOne((r) => r.url === '/api/staff/expenditure/po').flush(v);
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po/history').flush([]);
    await settle();
    const el: HTMLElement = fixture.nativeElement;
    expect([...el.querySelectorAll('[data-test-po]')].map((c) => c.getAttribute('data-test-po'))).toEqual(['2']);
    const tick = el.querySelector('[data-test-record="po:1"]') as HTMLInputElement;
    expect(tick.checked).toBe(false);
    tick.click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/data-health/test-record');
    expect(put.request.body.portal).toBe('main');
    put.flush({ message: 'Ticked' });
    await settle();
    expect([...el.querySelectorAll('[data-test-po]')].map((c) => c.getAttribute('data-test-po'))).toEqual(['1', '2']);
    http.verify();
  });

  // 2026-12-13 (Admin audit follow-up): a Consultancy PO has the tick too (saved in ZED_CONSULTANT from main).
  it('gives the Admin the tick of a Consultancy PO', async () => {
    const { http, fixture, settle } = await make('consultancy');
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po').flush(view(false));
    await settle();
    http.expectOne((r) => r.url === '/api/staff/expenditure/po/history').flush([]);
    await settle();
    (fixture.nativeElement.querySelector('[data-test-record="po:1"]') as HTMLInputElement).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/data-health/test-record');
    expect(put.request.body.portal).toBe('consultancy');
    put.flush({ message: 'Ticked' });
    await settle();
    http.verify();
  });
});
