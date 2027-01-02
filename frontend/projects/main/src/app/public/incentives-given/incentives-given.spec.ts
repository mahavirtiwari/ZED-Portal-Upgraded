import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { IncentivesGivenPage } from './incentives-given';
import { GivenIncentive, IncentivePage, IncentiveResult, IncentiveUnit, UnitIncentives, dayOf, pagesOf, rupees } from './incentives-given.model';

const api = '/api/public/incentives-given';
const SHOW = ['state', 'district', 'size', 'level', 'tot', 'service', 'date', 'amount', 'byU', 'byC', 'fa', 'tu', 'oth', 'dep'];
const page = (show = SHOW): IncentivePage => ({
  open: true, show, incentives: ['fa', 'Capital investment subsidy', 'tu'], states: [{ code: '24', name: 'Gujarat', districts: ['Rajkot', 'Surat'] }, { code: '27', name: 'Maharashtra', districts: ['Pune'] }],
  sizes: ['Micro', 'Small'], genders: [], years: ['2026', '2025'],
});
const unit = (id: number, over: Partial<IncentiveUnit> = {}): IncentiveUnit => ({ id, name: `Velmora Castings ${id}`, place: 'Rajkot, Gujarat', size: 'Small', incentives: 4, amount: 285000, ...over });
const box = (code: string, name: string, amount: number | null = 100000, units: number | null = 3) => ({ code, name, units, incentives: units && units + 1, amount });
const result = (units: IncentiveUnit[], over: Partial<IncentiveResult> = {}): IncentiveResult => ({
  total: 1234567, any: true, partly: false, boxes: [box('', '', 12345678), box('Bronze', 'Bronze'), box('Silver', 'Silver'), box('Gold', 'Gold'), box('ZEDX', 'ZED-X', 0, 0)], page: 1, per: 10, units, ...over,
});
const given = (source: string, level: string | null, date: string | null, amount: number | null, over: Partial<GivenIncentive> = {}): GivenIncentive => ({
  source, name: source === 'dep' ? 'Capital investment subsidy' : null, service: source === 'dep' ? 'Single window' : null, level, date, amount, certificate: null, application: null, approval: null, ...over,
});
const detail = (over: Partial<UnitIncentives> = {}): UnitIncentives => ({
  id: 1, name: 'Velmora Castings 1', place: 'Rajkot, Gujarat', size: 'Small', gender: null, udyam: null, amount: 285000, levels: [{ code: 'Bronze', name: 'Bronze' }, { code: 'Gold', name: 'Gold' }],
  items: [given('dep', 'Gold', '2026-12-18', 200000), given('fa', 'Gold', '2026-05-04', 60000), given('fa', 'Bronze', '2024-05-03', 25000), given('dep', null, null, null)], ...over,
});

describe('IncentivesGivenPage', () => {
  let fixture: ComponentFixture<IncentivesGivenPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }
  async function create(query: Record<string, string> = {}, preview = false) {
    await TestBed.configureTestingModule({
      imports: [IncentivesGivenPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap(query) } } }],
    }).compileComponents();
    fixture = TestBed.createComponent(IncentivesGivenPage);
    if (preview) fixture.componentRef.setInput('preview', true);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }
  const asked = (): TestRequest => http.expectOne((r) => r.url === api);
  async function open(info = page(), r = result([unit(1), unit(2, { incentives: 1, amount: null })])) {
    await create();
    http.expectOne(`${api}/page`).flush(info);
    await settle();
    asked().flush(r);
    await settle();
  }
  const clean = (e: Element) => e.textContent!.replace(/\s+/g, ' ').trim();
  const text = (q: string, from: ParentNode = el) => clean(from.querySelector(q)!);
  const all = (q: string, from: ParentNode = el) => [...from.querySelectorAll(q)].map(clean);
  const click = async (q: string) => { el.querySelector<HTMLElement>(q)!.click(); await settle(); };
  const pick = async (q: string, value: string) => {
    const s = el.querySelector<HTMLSelectElement>(q)!;
    s.value = value;
    s.dispatchEvent(new Event('change'));
    await settle();
  };
  const type = async (q: string, value: string) => {
    const i = el.querySelector<HTMLInputElement>(q)!;
    i.value = value;
    i.dispatchEvent(new Event('input'));
    await settle();
  };

  afterEach(() => http.verify());

  it('lists each unit once with its total reimbursed amount, without the split by level', async () => {
    await open();
    expect(text('.count')).toBe('12,34,567 units');
    expect(all('.units th')).toEqual(['S. No.', 'Unit name and place', 'Size', 'Incentives', 'Total reimbursed amount', 'Details']);
    expect(all('.units tbody tr:first-child td')).toEqual(['1', 'Velmora Castings 1Rajkot, Gujarat', 'Small', '4', '₹2,85,000', 'View Velmora Castings 1']);
    expect(all('td.tt')).toEqual(['₹2,85,000', 'Not recorded']);
    expect(all('.tl')).toEqual(['All levels₹1,23,45,6783 units, 4 incentives', 'Bronze₹1,00,0003 units, 4 incentives', 'Silver₹1,00,0003 units, 4 incentives', 'Gold₹1,00,0003 units, 4 incentives', 'ZED-X₹00 units, 0 incentives']);
    expect(el.querySelector('.part')).toBeNull();
    expect(all('[data-f=incentive] option')).toEqual(['All incentives', 'Capital investment subsidy', 'Financial assistance for testing and certification', 'Technology upgradation']);
  });

  it('asks the server for each filter, the level boxes and the order, and for the name only on Search', async () => {
    await open();
    expect(el.querySelector<HTMLSelectElement>('[data-f=district]')!.disabled).toBe(true);
    await pick('[data-f=state]', '24');
    let req = asked();
    expect(req.request.params.toString()).toBe('page=1&per=10&state=24');
    req.flush(result([unit(1)], { total: 1 }));
    await settle();
    expect(text('.count')).toBe('1 unit found');
    await pick('[data-f=district]', 'Rajkot');
    asked().flush(result([unit(1)]));
    await settle();
    await type('[data-f=q]', ' castings ');
    await click('[data-search]');
    req = asked();
    expect([req.request.params.get('q'), req.request.params.get('district')]).toEqual(['castings', 'Rajkot']);
    req.flush(result([unit(1)]));
    await settle();
    await pick('[data-sort]', 'amount');
    req = asked();
    expect(req.request.params.get('sort')).toBe('amount');
    req.flush(result([unit(1)]));
    await settle();
    await click('[data-level=Gold]');
    req = asked();
    expect(req.request.params.get('level')).toBe('Gold');
    req.flush(result([unit(1)], { partly: true }));
    await settle();
    expect(el.querySelector('[data-level=Gold]')!.getAttribute('aria-pressed')).toBe('true');
    expect(text('.part')).toContain('only of the incentives that match your search');
    // Another state: its own districts.
    await pick('[data-f=state]', '27');
    req = asked();
    expect(req.request.params.has('district')).toBe(false);
    req.flush(result([], { total: 0 }));
    await settle();
    expect(text('.msg h2')).toBe('No unit matches your search');
    expect(text('.toggle')).toBe('Filters (1)');
    expect(el.querySelector('.tiles')).not.toBeNull();
    await click('[data-clear]');
    req = asked();
    expect(req.request.params.toString()).toBe('page=1&per=10&sort=amount');
    req.flush(result([unit(1)]));
    await settle();
    expect(el.querySelector<HTMLInputElement>('[data-f=q]')!.value).toBe('');
  });

  it('keeps the newest answer when an older one comes later, and turns the pages', async () => {
    await open();
    await click('[data-level=Gold]');
    const gold = asked();
    await click('[data-level=Silver]');
    asked().flush(result([unit(9)], { total: 3 }));
    await settle();
    gold.flush(result([unit(8)]));
    await settle();
    expect([text('.count'), all('[data-view]')]).toEqual(['3 units found', ['View Velmora Castings 9']]);
    await click('[data-level=""]');
    asked().flush(result([unit(1)]));
    await settle();
    expect(text('.pages')).toMatch(/^Previous ?1 ?2 ?… ?1,23,457 ?Next$/);
    await click('[data-next]');
    let req = asked();
    expect(req.request.params.get('page')).toBe('2');
    req.flush(result([unit(11)], { page: 2 }));
    await settle();
    expect([text('td.no'), text('.pager .text-nowrap')]).toEqual(['11', '11 to 11 of 12,34,567 units']);
    await pick('[data-per]', '50');
    req = asked();
    expect(req.request.params.toString()).toBe('page=1&per=50');
    req.flush(result([unit(1)], { per: 50 }));
    await settle();
  });

  it('splits the amounts by level in the pop-up, then date by date', async () => {
    await open();
    await click('[data-view="1"]');
    http.expectOne(`${api}/1`).flush(detail());
    await settle();
    expect(text('dialog h2')).toBe('Velmora Castings 1');
    expect(all('dialog .facts > div')).toEqual(['SizeSmall', 'Incentives given4', 'Total reimbursed amount₹2,85,000']);
    expect(all('[data-levels] th')).toEqual(['Incentive', 'Bronze', 'Gold', 'No level', 'Total']);
    expect([...el.querySelectorAll('[data-levels] tbody tr, [data-levels] tfoot tr')].map((r) => all('td', r))).toEqual([
      ['Capital investment subsidy', '-', '₹2,00,000', 'Not recorded', '₹2,00,000'],
      ['Financial assistance for testing and certification', '₹25,000', '₹60,000', '-', '₹85,000'],
      ['Total', '₹25,000', '₹2,60,000', 'Not recorded', '₹2,85,000'],
    ]);
    expect(all('[data-dates] tbody tr:first-child td')).toEqual(['18 Dec 2026', 'Capital investment subsidySingle window', 'Gold', '₹2,00,000']);
    expect(all('[data-dates] tbody tr:nth-child(2) td')[1]).toBe('Financial assistance for testing and certificationPaid under the ZED scheme');
    expect(all('[data-dates] tbody tr:last-child td')).toEqual(['Not recorded', 'Capital investment subsidySingle window', 'No level', 'Not recorded']);
    await click('.x');
    if (el.querySelector('dialog')) el.querySelector('dialog')!.dispatchEvent(new Event('close'));
    await settle();
    expect([el.querySelector('dialog'), document.body.style.overflow]).toEqual([null, '']);
  });

  it('checks one unit by its full number, which is never in the address', async () => {
    await open();
    await click('[data-check]');
    expect(text('.err')).toBe('Type a number.');
    for (const part of ['UDYAM-GJ-24', '500002', 'Velmora Castings']) {
      await type('[data-number]', part);
      await click('[data-check]');
      expect(text('.err')).toBe('Type the full number.');
    }
    const check = async (number: string) => {
      await type('[data-number]', number);
      await click('[data-check]');
      const req = http.expectOne(`${api}/check`);
      expect([req.request.method, req.request.body]).toEqual(['POST', { number: number.trim().toUpperCase() }]);
      return req;
    };
    (await check(' udyam-gj-24-0000001 ')).flush(detail());
    await settle();
    expect(text('.found')).toContain('Velmora Castings 1, Rajkot, GujaratThe number you typed belongs to this unit.');
    expect([el.querySelector('.list [data-levels]') !== null, el.querySelector('.units'), el.querySelector('.tiles'), el.querySelector('.pager')]).toEqual([true, null, null, null]);
    (await check('15102025_500002')).flush(null, { status: 404, statusText: 'x' });
    await settle();
    expect(text('.msg h2')).toBe('No incentive found for this number');
    (await check('15102025_500002')).flush(null, { status: 429, statusText: 'x' });
    await settle();
    expect(text('.msg h2')).toBe('Too many numbers were tried');
    (await check('15102025_500002')).error(new ProgressEvent('offline'));
    await settle();
    expect(text('.msg h2')).toBe('The number could not be checked');
    await click('[data-back]');
    expect(el.querySelector('.units')).not.toBeNull();
    expect(el.querySelector<HTMLInputElement>('[data-number]')!.value).toBe('');
  });

  it('leaves out what the Admin hides', async () => {
    await open({ ...page(['tot', 'fa', 'byC']), states: [], sizes: [], years: [] }, result([unit(1, { place: null, size: null, amount: null })], { boxes: [box('', '', null)], partly: true }));
    expect(all('.units th')).toEqual(['S. No.', 'Unit name', 'Incentives', 'Details']);
    expect([...el.querySelectorAll('[data-f]')].map((f) => f.getAttribute('data-f'))).toEqual(['q', 'incentive']);
    expect([all('.tl'), el.querySelector<HTMLButtonElement>('.tl')!.disabled]).toEqual([['Total3 units, 4 incentives'], true]);
    expect(all('[data-sort] option')).toEqual(['Unit name']);
    expect(text('.part')).toContain('are counted');
    expect(text('.chk label')).toBe('ZED certificate number');
    await type('[data-number]', 'UDYAM-GJ-24-0000001');
    await click('[data-check]');
    expect(text('.err')).toBe('Type the full number.');
    await click('[data-view="1"]');
    http.expectOne(`${api}/1`).flush(detail({ place: null, size: null, amount: null, levels: null, items: [given('fa', null, null, null)] }));
    await settle();
    expect(all('dialog .facts > div')).toEqual(['Incentives given1']);
    expect([all('dialog h3'), all('[data-dates] th'), all('[data-dates] td')]).toEqual([['Each incentive'], ['Incentive'], ['Financial assistance for testing and certification']]);
    TestBed.resetTestingModule();

    await open({ ...page(['tot', 'level']) });
    expect(el.querySelector('zed-check-unit')).toBeNull();
  });

  it('shows the numbers and the owner when the Admin shows them, and counts when the amounts are hidden', async () => {
    await open(page([...SHOW.filter((k) => k !== 'amount'), 'gender', 'udyam', 'cert', 'app', 'appr']));
    await click('[data-view="1"]');
    http.expectOne(`${api}/1`).flush(detail({ gender: 'Female', udyam: 'UDYAM-GJ-24-0000001', items: [given('dep', 'Gold', '2026-12-18', null, { certificate: '15102025_500002', application: 'APP-1', approval: 'APR-2' })] }));
    await settle();
    expect(all('dialog .facts > div')).toEqual(['SizeSmall', 'Gender of the ownerFemale', 'Udyam numberUDYAM-GJ-24-0000001', 'Incentives given1']);
    expect(all('[data-dates] td span')).toEqual(['Single window', 'Certificate number: 15102025_500002', 'Application number: APP-1', 'Approval number: APR-2']);
    expect([text('dialog h3'), all('[data-levels] tbody td')]).toEqual(['Number of incentives at each level', ['Capital investment subsidy', '-', '1', '1']]);
  });

  it('opens the filters of an old link, as far as the page has them', async () => {
    await create({ id: '24', ct: 'ZED-X', msmeSize: 'small', gender: 'female' });
    http.expectOne(`${api}/page`).flush(page());
    await settle();
    const req = asked();
    expect(req.request.params.toString()).toBe('page=1&per=10&level=ZEDX&state=24&size=Small');
    req.flush(result([unit(1)]));
    await settle();
  });

  it('tells that the page is not open, that there is nothing yet, and that it could not be read', async () => {
    await create();
    http.expectOne(`${api}/page`).flush({ open: false, show: null, incentives: null, states: null, sizes: null, genders: null, years: null });
    await settle();
    expect(text('.msg h2')).toBe('This page is not open yet');
    expect([el.querySelector('form'), el.querySelector('.hero p')]).toEqual([null, null]);
    TestBed.resetTestingModule();

    await open(page(), result([], { total: 0, any: false, boxes: [box('', '', 0, 0)] }));
    expect(text('.msg h2')).toBe('No incentives yet');
    TestBed.resetTestingModule();

    await create({}, true);
    const preview = '/api/staff/public-website/incentives-given/preview';
    http.expectOne(`${preview}/page`).error(new ProgressEvent('offline'));
    await settle();
    expect(text('.msg h2')).toBe('The list could not be opened');
    await click('[data-again]');
    http.expectOne(`${preview}/page`).flush(page());
    await settle();
    http.expectOne((r) => r.url === preview).flush(result([unit(1)]));
    await settle();
    expect(el.querySelector('.units')).not.toBeNull();
  });

  it('writes dates, amounts and page numbers', () => {
    expect([dayOf('2026-09-05'), dayOf(null), rupees(1234567.5), rupees(0)]).toEqual(['5 Sep 2026', 'Not recorded', '₹12,34,567.50', '₹0']);
    expect([pagesOf(1, 1), pagesOf(3, 7), pagesOf(50, 99)]).toEqual([[1], [1, 2, 3, 4, 5, 6, 7], [1, 0, 49, 50, 51, 0, 99]]);
  });
});
