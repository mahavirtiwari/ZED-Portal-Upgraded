import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CounterSettings } from './public-counters-settings';
import { PUBLIC_WEBSITE_TABS, PublicWebsitePage } from './public-website';

@Component({ selector: 'zed-other-tab', template: 'The other page' })
class OtherTab {}

describe('PublicWebsitePage', () => {
  // Only the counters here; each other tab has its own spec.
  const others = PUBLIC_WEBSITE_TABS.slice(1);
  beforeAll(() => void PUBLIC_WEBSITE_TABS.splice(1));
  afterAll(() => void PUBLIC_WEBSITE_TABS.push(...others));

  let fixture: ComponentFixture<PublicWebsitePage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const api = '/api/staff/public-website/counters';
  const item = (key: string, total: number, on = true, name: string | null = null) => ({ key, name, on, total });
  const settings = (on = false): CounterSettings => ({
    on, split: true, states: true, at: '2027-01-02T10:00:00',
    counters: [item('registered', 1200), item('benefits', 30_000_000), item('bronze', 40), item('silver', 3), item('gold', 2), item('zedx', 1)],
    benefits: [item('fee-certification', 20_000_000), item('fa', 10_000_000), item('scheme:PLANTUP', 50_000_000, false, 'Plant upgrade')],
  });

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [PublicWebsitePage], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(PublicWebsitePage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(api).flush(settings());
    await settle();
  });
  afterEach(() => http.verify());

  const box = (key: string) => el.querySelector<HTMLInputElement>(`[data-sw="${key}"]`)!;
  const now = (key: string) => el.querySelector(`[data-item="${key}"] .now`)!.textContent!.trim();
  const status = () => el.querySelector('.pc-save p')!.textContent!.trim();
  const save = () => el.querySelector<HTMLButtonElement>('[data-save]')!;
  const flip = async (key: string) => { box(key).click(); await settle(); };

  it('starts off, with the numbers now and a scheme the Admin defined still hidden', () => {
    expect(box('page').checked).toBe(false);
    expect(el.textContent).toContain('Nobody outside can see the counters.');
    expect(el.querySelector('.pc-acts a')!.getAttribute('href')).toBe('/staff/public-website/counters-preview');
    expect([now('registered'), now('benefits'), now('scheme:PLANTUP')]).toEqual(['1,200', '₹3.00 Cr', '₹5.00 Cr']);
    expect(box('scheme:PLANTUP').checked).toBe(false);
    expect(el.textContent).toContain('Last counted on 2 Jan 2027, 10:00 AM.');
    expect(save().disabled).toBe(true);
  });

  it('adds up the benefits switched on, and saves only on Save', async () => {
    await flip('scheme:PLANTUP');
    expect(now('benefits')).toBe('₹8.00 Cr');
    expect(status()).toBe('1 change is not saved yet.');
    await flip('page');
    expect(status()).toBe('2 changes are not saved yet.');
    save().click();
    await settle();
    const req = http.expectOne((r) => r.method === 'PUT' && r.url === api);
    expect(req.request.body).toMatchObject({ on: true, split: true, states: true });
    expect(req.request.body.items).toContainEqual({ key: 'scheme:PLANTUP', on: true });
    req.flush({ message: 'Saved. The public counters are on.' });
    await settle();
    http.expectOne(api).flush(settings(true));
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('The public counters are on.');
    expect(el.querySelector('.pc-acts a')!.getAttribute('href')).toBe('/zed-in-numbers');
  });

  it('closes the benefits while their counter is hidden, and undoes the changes', async () => {
    await flip('benefits');
    expect([box('fa').disabled, box('fa').checked]).toEqual([true, false]);
    expect(el.querySelector('[data-item=fa]')!.textContent).toContain('Hidden because the whole counter is hidden');
    [...el.querySelectorAll<HTMLButtonElement>('.pc-save button')][0].click();
    await settle();
    expect([box('fa').disabled, box('fa').checked, save().disabled]).toEqual([false, true, true]);
  });

  it('keeps the changes when they could not be saved', async () => {
    await flip('gold');
    save().click();
    await settle();
    http.expectOne((r) => r.method === 'PUT').flush({ title: 'The changes could not be saved.' }, { status: 400, statusText: 'x' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('could not be saved');
    expect(box('gold').checked).toBe(false);
    expect(save().disabled).toBe(false);
  });

  it('shows the tabs from the second one on, and keeps the changes of a tab that is not open', async () => {
    expect(el.querySelector('[role=tab]')).toBeNull();
    PUBLIC_WEBSITE_TABS.push({ key: 'other', label: () => 'Other', component: OtherTab });
    try {
      fixture = TestBed.createComponent(PublicWebsitePage);
      el = fixture.nativeElement;
      await settle();
      http.expectOne(api).flush(settings());
      await settle();
      await flip('gold');
      const [counters, other] = [...el.querySelectorAll<HTMLButtonElement>('[role=tab]')];
      other.click();
      await settle();
      expect([el.querySelector<HTMLElement>('#pw-counters')!.hidden, el.querySelector<HTMLElement>('#pw-other')!.hidden]).toEqual([true, false]);
      expect(el.querySelector('#pw-other')!.textContent).toContain('The other page');
      counters.click();
      await settle();
      expect(box('gold').checked).toBe(false);
      expect(status()).toBe('1 change is not saved yet.');
    } finally {
      PUBLIC_WEBSITE_TABS.pop();
    }
  });
});
