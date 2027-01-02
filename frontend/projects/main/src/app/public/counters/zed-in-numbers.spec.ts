import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CounterNumber, CountersResponse, MapScale, shown, viewOf } from './counters.model';
import { STATE_SHAPES } from './india-map';
import { ZedInNumbersPage } from './zed-in-numbers';

const api = '/api/public/counters';

function counter(key: string, states: Record<string, [number, number, number?]>, money = false, name: string | null = null): CounterNumber {
  const rows = Object.entries(states).map(([state, [m, s, other]]) => ({ state, total: m + s + (other ?? 0), manufacturing: m, services: s }));
  const sum = (f: (r: (typeof rows)[0]) => number) => rows.reduce((a, r) => a + f(r), 0);
  return { key, money, name, total: sum((r) => r.total), manufacturing: sum((r) => r.manufacturing), services: sum((r) => r.services), states: rows };
}

const answer = (): CountersResponse => ({
  open: true,
  at: '2027-01-02T10:00:00',
  counters: [
    counter('registered', { '9': [1000, 500], '27': [1200, 100], '': [3, 0, 2] }),
    counter('benefits', { '9': [30_000_000, 0], '27': [10_000_000, 5_000_000] }, true),
    counter('bronze', { '9': [40, 2] }),
    counter('silver', {}),
    counter('gold', { '27': [2, 0] }),
    counter('zedx', { '27': [1, 0] }),
  ],
  benefits: [
    counter('fee-certification', { '9': [10_000_000, 0], '27': [10_000_000, 0] }, true),
    counter('fa', { '9': [20_000_000, 0], '27': [0, 5_000_000] }, true),
    counter('scheme:SCH2', {}, true, 'Stock Market'),
  ],
});

describe('ZedInNumbersPage', () => {
  let fixture: ComponentFixture<ZedInNumbersPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(preview = false) {
    await TestBed.configureTestingModule({ imports: [ZedInNumbersPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(ZedInNumbersPage);
    if (preview) fixture.componentRef.setInput('preview', true);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  async function open(data: CountersResponse = answer()) {
    await create();
    http.expectOne(api).flush(data);
    await settle();
  }

  const text = (selector: string, root: ParentNode = el) => [...root.querySelectorAll(selector)].map((e) => e.textContent!.replace(/\s+/g, ' ').trim());
  const click = async (selector: string) => {
    el.querySelector(selector)!.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await settle();
  };

  it('shows each counter with its manufacturing and services numbers, the map and the table', async () => {
    await open();
    expect([...el.querySelectorAll('.c')].map((c) => c.getAttribute('data-c'))).toEqual(['registered', 'benefits', 'bronze', 'silver', 'gold', 'zedx']);
    expect(text('.c .big')).toEqual(['2,805', '₹4.50 Cr', '42', '0', '2', '1']);
    expect(text('.reg .sp strong')).toEqual(['2,203', '600']);
    expect(text('.upd')).toEqual(['Updated on 2 Jan 2027, 10:00 AM']);
    expect(el.querySelectorAll('zed-counter-map path').length).toBe(36);
    // Every state is in the table, the ones without a state last, and the foot is the counter's own total.
    const rows = el.querySelectorAll('zed-counter-states tbody tr');
    expect(rows.length).toBe(37);
    expect(text('td', rows[0])).toEqual(['Uttar PradeshManufacturing 1,000Services 500', '1,000', '500', '1,500', '53.5%']);
    expect(text('td.s', rows[36])[0]).toContain('State not recorded');
    expect(text('tfoot td.t')).toEqual(['2,805']);
    expect(text('.note').join(' ')).toContain('They are only in the total');
  });

  it('shows the states of a counter, a benefit and a state on a click', async () => {
    await open();
    await click('[data-c=gold]');
    expect(el.querySelector('[data-c=gold]')!.getAttribute('aria-pressed')).toBe('true');
    expect(text('zed-counter-map h2')).toEqual(['Gold certified']);
    expect(text('zed-counter-states tbody tr td.t')[0]).toBe('2');

    await click('[data-c=fa]');
    expect(text('zed-counter-map h2')).toEqual(['Financial assistance for testing and certification']);
    await click('zed-counter-map path[data-st="27"]');
    expect(text('.inf')[0]).toContain('Maharashtra');
    expect(text('.inf dd')).toEqual(['₹0', '₹0.50 Cr', '20.0%', '2 of 36']);
    expect(text('tr.on td.s button')).toEqual(['Maharashtra']);
    // The same state again closes it; another counter starts without a state.
    await click('tr.on button');
    expect(el.querySelector('tr.on')).toBeNull();
    expect(text('.inf .t')).toEqual(['Highest states']);
  });

  it('lists the benefits highest first, with the name of a scheme the Admin defined', async () => {
    await open();
    expect(text('.bl > span')).toEqual(['Financial assistance for testing and certification', 'Certification fee subsidy', 'Stock Market']);
    expect(text('.bl > b')).toEqual(['₹2.50 Cr', '₹2.00 Cr', '₹0']);
  });

  it('draws no map, table or split when the Admin hides them', async () => {
    const data = answer();
    for (const n of [...data.counters!, ...data.benefits!]) Object.assign(n, { states: null, manufacturing: null, services: null });
    await open(data);
    expect(el.querySelector('zed-counter-map')).toBeNull();
    expect(el.querySelector('zed-counter-states')).toBeNull();
    expect(el.querySelector('.sp')).toBeNull();
    expect(el.querySelector('button.c, button.bl')).toBeNull();
    expect(text('.c .big').length).toBe(6);
    expect(text('.lead')).toEqual(['What the ZED Certification scheme has reached so far, in all of India.']);
  });

  it('opens on the first counter shown', async () => {
    const data = answer();
    data.counters = data.counters!.filter((c) => ['silver', 'gold'].includes(c.key));
    data.benefits = [];
    await open(data);
    expect(text('zed-counter-map h2')).toEqual(['Silver certified']);
    expect(text('.key')).toEqual(['None yet']);
    expect(el.querySelector('.ben')).toBeNull();
  });

  it('says that the page is not open yet, and nothing else', async () => {
    await open({ open: false, at: null, counters: null, benefits: null });
    expect(text('.msg h2')).toEqual(['This page is not open yet']);
    expect(el.querySelector('.stage')).toBeNull();
    expect(el.querySelector('.upd')).toBeNull();
  });

  it('tries again after an error', async () => {
    await create();
    http.expectOne(api).flush('x', { status: 503, statusText: 'x' });
    await settle();
    expect(text('.msg h2')).toEqual(['The numbers could not be opened']);
    await click('.msg button');
    http.expectOne(api).flush(answer());
    await settle();
    expect(text('.c .big').length).toBe(6);
  });

  it('reads the Admin preview on the Admin route', async () => {
    await create(true);
    http.expectOne('/api/staff/public-website/counters/preview').flush(answer());
    await settle();
    expect(text('.pv')[0]).toContain('Preview for the Admin');
  });

  it('has one shape for each of the 36 states and union territories', () => {
    expect(new Set(STATE_SHAPES.map((s) => s.code)).size).toBe(36);
    for (const code of Array.from({ length: 38 }, (_, i) => String(i + 1)).filter((c) => c !== '25' && c !== '26')) expect(STATE_SHAPES.some((s) => s.code === code)).toBe(true);
  });

  it('words small amounts and few units plainly', () => {
    const v = viewOf(counter('fa', { '9': [20_000_000, 0], '27': [3000, 0] }, true));
    expect(shown(v, 3000)).toBe('Below ₹0.01 Cr');
    expect(shown(viewOf(counter('fa', { '9': [450_000, 0] }, true)), 450_000)).toBe('₹4.50 lakh');
    expect(shown(viewOf(counter('fa', { '9': [4500, 0] }, true)), 4500)).toBe('₹4,500');
    expect(new MapScale(viewOf(counter('gold', { '9': [3, 0], '27': [1, 0] }))).key().map((k) => k.text)).toEqual(['2 and above', '1', 'None yet']);
    expect(new MapScale(viewOf(counter('gold', {}))).key().map((k) => k.text)).toEqual(['None yet']);
  });
});
