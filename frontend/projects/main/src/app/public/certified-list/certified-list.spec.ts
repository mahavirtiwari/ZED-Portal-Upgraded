import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CertifiedListPage } from './certified-list';
import { ListPage, ListResult, ListUnit, UnitDetail, amountOf, dayOf, pagesOf } from './certified-list.model';

const api = '/api/public/certified-units';
const ALL = ['state', 'district', 'address', 'size', 'sector', 'from', 'to', 'prod', 'pic', 'exp', 'dom', 'intl', 'cap', 'use', 'energy', 'raw', 'out', 'visit', 'own', 'sus', 'wd', 'why'];
const page = (show = ALL): ListPage => ({
  open: true, show,
  levels: [{ code: 'ZEDX', name: 'ZED-X' }, { code: 'Gold', name: 'Gold' }],
  states: [{ code: '24', name: 'Gujarat', districts: ['Rajkot', 'Surat'] }, { code: '27', name: 'Maharashtra', districts: ['Pune'] }],
  sectors: [{ code: '24', name: '24 - Manufacture of basic metals' }], sizes: ['Micro', 'Small'], statuses: ['Active', 'Suspended', 'Withdrawn'],
});
const unit = (id: number, over: Partial<ListUnit> = {}): ListUnit => ({
  id, name: `Velmora Castings ${id}`, address: 'Plot 14, Rajkot, Gujarat', pin: '360003', sector: '24 - Manufacture of basic metals', size: 'Small', level: 'Gold', status: 'Active', reason: null, ...over,
});
const result = (units: ListUnit[], over: Partial<ListResult> = {}): ListResult => ({
  total: 1234567, all: 1234570, levels: [{ code: 'ZEDX', name: 'ZED-X', units: 3 }, { code: 'Gold', name: 'Gold', units: 1234567 }], page: 1, per: 10, units, ...over,
});
const detail = (over: Partial<UnitDetail> = {}): UnitDetail => ({
  id: 1, name: 'Velmora Castings 1', address: 'Plot 14, Rajkot, Gujarat', pin: '360003', level: 'Gold', certifiedOn: '2026-07-19', validUpto: '2029-07-18', size: 'Small',
  sector: '24 - Manufacture of basic metals', source: 'onsite', visitOn: '2026-06-25', together: null, energy: 'Electricity, Diesel', rawImported: 'No', outside: 'Heat treatment',
  products: [
    { no: 0, name: 'Grey iron castings', picture: true, exported: 'Yes', capacity: { value: '120000', unit: 'Metric Ton' }, used: { value: '85', unit: 'Metric Ton' }, india: 'Kelwin Motors', abroad: 'Marsden Supplies (UK)' },
    { no: 1, name: 'Brass rods', picture: false, exported: 'No', capacity: null, used: null, india: null, abroad: '' },
  ],
  ...over,
});

describe('CertifiedListPage', () => {
  let fixture: ComponentFixture<CertifiedListPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }
  async function create(preview = false) {
    await TestBed.configureTestingModule({ imports: [CertifiedListPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(CertifiedListPage);
    if (preview) fixture.componentRef.setInput('preview', true);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }
  const asked = (): TestRequest => http.expectOne((r) => r.url === api);
  async function open(info = page(), r = result([unit(1), unit(2, { status: 'Suspended', reason: 'completed' }), unit(3, { status: 'Withdrawn', reason: 'cleared' })])) {
    await create();
    http.expectOne(`${api}/page`).flush(info);
    await settle();
    asked().flush(r);
    await settle();
  }
  async function view(d: UnitDetail) {
    el.querySelector<HTMLButtonElement>('[data-view="1"]')!.click();
    await settle();
    http.expectOne(`${api}/1`).flush(d);
    await settle();
  }
  const text = (q: string, from: ParentNode = el) => from.querySelector(q)!.textContent!.replace(/\s+/g, ' ').trim();
  const click = async (q: string) => { el.querySelector<HTMLElement>(q)!.click(); await settle(); };
  const pick = async (f: string, value: string) => {
    const s = el.querySelector<HTMLSelectElement>(`[data-f="${f}"]`)!;
    s.value = value;
    s.dispatchEvent(new Event('change'));
    await settle();
  };
  const facts = (q: string) => [...el.querySelectorAll(`${q} > div`)].map((d) => `${text('dt', d)}: ${text('dd', d)}`);

  afterEach(() => http.verify());

  it('shows a page of the list with its numbers, the status and its reason', async () => {
    await open();
    expect(text('.count')).toBe('12,34,567 units');
    expect([...el.querySelectorAll('.lv button')].map((b) => b.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['All levels (12,34,570)', 'ZED-X (3)', 'Gold (12,34,567)']);
    expect([...el.querySelectorAll('.units th')].map((h) => h.textContent!.trim())).toEqual(['S. No.', 'Unit name and address', 'NIC sector', 'Size', 'Level', 'Certificate status', 'Details']);
    expect(text('.under')).toBe('Plot 14, Rajkot, Gujarat ‑ 360003');
    expect([...el.querySelectorAll('td.s')].map((d) => d.textContent!.trim())).toEqual(['Active', 'Suspended(surveillance not completed)', 'Withdrawn(surveillance not cleared)']);
    expect(el.querySelector('img[src*=pictures]')).toBeNull();
  });

  it('asks the server for each filter, and for the text only on Search', async () => {
    await open();
    expect(el.querySelector<HTMLSelectElement>('[data-f=district]')!.disabled).toBe(true);
    await pick('state', '24');
    let req = asked();
    expect(req.request.params.toString()).toBe('page=1&per=10&state=24');
    req.flush(result([unit(1)], { total: 1 }));
    await settle();
    expect(text('.count')).toBe('1 unit found');
    await pick('district', 'Rajkot');
    asked().flush(result([unit(1)]));
    await settle();
    const q = el.querySelector<HTMLInputElement>('[data-f=q]')!;
    q.value = ' castings ';
    q.dispatchEvent(new Event('input'));
    await settle();
    await click('[data-search]');
    req = asked();
    expect([req.request.params.get('q'), req.request.params.get('district')]).toEqual(['castings', 'Rajkot']);
    req.flush(result([], { total: 0, all: 0 }));
    await settle();
    expect(text('.msg h2')).toBe('No unit matches your search');
    // Another state: its own districts.
    await pick('state', '27');
    req = asked();
    expect(req.request.params.has('district')).toBe(false);
    req.flush(result([unit(1)]));
    await settle();
    expect(text('.toggle')).toBe('Filters (1)');
    await click('[data-clear]');
    req = asked();
    expect(req.request.params.toString()).toBe('page=1&per=10');
    req.flush(result([unit(1)]));
    await settle();
    expect(q.value).toBe('');
  });

  it('keeps the newest answer when an older one comes later', async () => {
    await open();
    await click('[data-level=Gold]');
    const gold = asked();
    await click('[data-level=ZEDX]');
    const zedx = asked();
    zedx.flush(result([unit(9)], { total: 3 }));
    await settle();
    gold.flush(result([unit(8)]));
    await settle();
    expect(text('.count')).toBe('3 units found');
    expect(el.querySelector('[data-view="9"]')).not.toBeNull();
  });

  it('turns the pages and changes their length', async () => {
    await open();
    expect(text('.pages')).toMatch(/^Previous ?1 ?2 ?… ?1,23,457 ?Next$/);
    await click('[data-next]');
    let req = asked();
    expect(req.request.params.get('page')).toBe('2');
    req.flush(result([unit(11)], { page: 2 }));
    await settle();
    expect(text('td.no')).toBe('11');
    const per = el.querySelector<HTMLSelectElement>('[data-per]')!;
    per.value = '50';
    per.dispatchEvent(new Event('change'));
    await settle();
    req = asked();
    expect(req.request.params.toString()).toBe('page=1&per=50');
    req.flush(result([unit(1)], { per: 50 }));
    await settle();
  });

  it('leaves out what the Admin hides', async () => {
    await open({ ...page([]), states: [], sectors: [], sizes: [], statuses: ['Active'] }, result([unit(1, { address: null, pin: null, sector: null, size: null })]));
    expect([...el.querySelectorAll('.units th')].map((h) => h.textContent!.trim())).toEqual(['S. No.', 'Unit name', 'Level', 'Certificate status', 'Details']);
    expect([...el.querySelectorAll('[data-f]')].map((f) => f.getAttribute('data-f'))).toEqual(['q']);
    expect(text('.q')).toBe('Search by unit name');
    expect(el.querySelector('.under')).toBeNull();
    await view(detail({ address: null, pin: null, certifiedOn: null, validUpto: null, size: null, sector: null, source: 'none', products: null, energy: null, rawImported: null, outside: null }));
    expect(facts('.facts')).toEqual(['Certification level: Gold']);
    expect(el.querySelector('[data-note]')).toBeNull();
  });

  it('shows the details of a unit, one product at a time with its picture', async () => {
    await open();
    await view(detail());
    expect(text('dialog h2')).toBe('Velmora Castings 1');
    expect(facts('.db > .facts:first-child')).toEqual(['Certification level: Gold', 'Certified on: 19 Jul 2026', 'Valid up to: 18 Jul 2029', 'Size: Small', 'NIC sector: 24 - Manufacture of basic metals']);
    expect(text('.by')).toBe('Recorded at the onsite visit on 25 Jun 2026. Click a product name to see its picture and details.');
    expect(el.querySelector('.pd img')!.getAttribute('src')).toBe(`${api}/1/pictures/0`);
    expect(facts('.rows')).toEqual(['Exported: Yes', 'Capacity in a month: 1,20,000 metric tons', 'Used in a month: 85 metric tons', 'Customers in India: Kelwin Motors', 'Customers in other countries: Marsden Supplies (UK)']);
    expect(facts('[data-other]')).toEqual(['Energy used: Electricity, Diesel', 'Raw material imported: No', 'Work given outside: Heat treatment']);
    await click('[data-product="1"]');
    expect(el.querySelector('.pd img')).toBeNull();
    expect(facts('.rows')).toEqual(['Exported: No', 'Customers in other countries: None']);
    // A picture that cannot be loaded leaves no broken frame.
    await click('[data-product="0"]');
    el.querySelector('.pd img')!.dispatchEvent(new Event('error'));
    await settle();
    expect(el.querySelector('.pd img')).toBeNull();
    await click('.x');
    if (el.querySelector('dialog')) el.querySelector('dialog')!.dispatchEvent(new Event('close'));
    await settle();
    expect(el.querySelector('dialog')).toBeNull();
    expect(document.body.style.overflow).toBe('');
  });

  it('says how the details of other units were given', async () => {
    await open();
    const one = detail().products!.slice(1);
    await view(detail({ source: 'own', visitOn: null, products: one, energy: null, rawImported: null, outside: null }));
    expect(text('.by')).toBe('Given by the unit in its application.');
    expect(el.querySelector('.pl')).toBeNull();
    for (const [d, title] of [[detail({ source: 'none', products: null, energy: null, rawImported: null, outside: null }), 'No visit at this level'],
      [detail({ products: [] }), 'Product details are not available']] as const) {
      el.querySelector('dialog')!.dispatchEvent(new Event('close'));
      await settle();
      await view(d);
      expect(text('[data-note] b')).toBe(title);
    }
    el.querySelector('dialog')!.dispatchEvent(new Event('close'));
    await settle();
    await view(detail({ source: 'remote', visitOn: null, products: one, together: { capacity: { value: '4500', unit: 'Number' }, used: null, india: 'Kelwin Motors', abroad: null } }));
    expect(text('.by')).toBe('Recorded at the remote assessment.');
    expect(facts('[data-together]')).toEqual(['Capacity in a month: 4,500 numbers', 'Customers in India: Kelwin Motors']);
  });

  it('tells that the page is not open, that there is nothing yet, and that it could not be read', async () => {
    await create();
    http.expectOne(`${api}/page`).flush({ open: false, show: null, levels: null, states: null, sectors: null, sizes: null, statuses: null });
    await settle();
    expect(text('.msg h2')).toBe('This page is not open yet');
    expect(el.querySelector('form')).toBeNull();
    TestBed.resetTestingModule();

    await open(page(), result([], { total: 0, all: 0 }));
    expect(text('.msg h2')).toBe('No certified units yet');
    TestBed.resetTestingModule();

    await create(true);
    http.expectOne('/api/staff/public-website/certified-units/preview/page').error(new ProgressEvent('offline'));
    await settle();
    expect(text('.msg h2')).toBe('The list could not be opened');
    await click('[data-again]');
    http.expectOne('/api/staff/public-website/certified-units/preview/page').flush(page());
    await settle();
    http.expectOne((r) => r.url === '/api/staff/public-website/certified-units/preview').flush(result([unit(1)]));
    await settle();
    expect(el.querySelector('.units')).not.toBeNull();
  });

  it('writes dates, amounts and page numbers', () => {
    expect([dayOf('2026-09-05'), amountOf({ value: '310000', unit: 'Number' }), amountOf({ value: 'About 5', unit: 'Box' }), amountOf({ value: '7', unit: null })]).toEqual(['5 Sep 2026', '3,10,000 numbers', 'About 5 Box', '7']);
    expect([pagesOf(1, 1), pagesOf(3, 7), pagesOf(50, 99), pagesOf(99, 99)]).toEqual([[1], [1, 2, 3, 4, 5, 6, 7], [1, 0, 49, 50, 51, 0, 99], [1, 0, 98, 99]]);
  });
});
