import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CertifiedListSettings, ListSettings } from './certified-list-settings';
import { PUBLIC_WEBSITE_TABS } from './public-website';

describe('CertifiedListSettings', () => {
  let fixture: ComponentFixture<CertifiedListSettings>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const api = '/api/staff/public-website/certified-units';
  const NEEDS: Record<string, string> = { district: 'state', address: 'district', pic: 'prod', exp: 'prod', dom: 'prod', intl: 'prod', cap: 'prod', use: 'prod', own: 'prod' };
  const KEYS = ['state', 'district', 'address', 'size', 'sector', 'from', 'to', 'prod', 'pic', 'exp', 'dom', 'intl', 'cap', 'use', 'energy', 'raw', 'out', 'visit', 'own', 'sus', 'wd', 'why', 'all'];
  const settings = (on = false): ListSettings => ({ on, items: KEYS.map((key) => ({ key, on: key !== 'all', needs: NEEDS[key] ?? null })) });

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [CertifiedListSettings], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(CertifiedListSettings);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(api).flush(settings());
    await settle();
  });
  afterEach(() => http.verify());

  const box = (key: string) => el.querySelector<HTMLInputElement>(`[data-sw="${key}"]`)!;
  const row = (key: string) => el.querySelector(`[data-item="${key}"]`)!.textContent!;
  const status = () => el.querySelector('.cl-save p')!.textContent!.trim();
  const button = (q: string) => el.querySelector<HTMLButtonElement>(q)!;
  const flip = async (key: string) => { box(key).click(); await settle(); };

  it('is a tab of the Public website page, off at the start, with a switch for every detail', () => {
    expect(PUBLIC_WEBSITE_TABS.some((x) => x.component === CertifiedListSettings)).toBe(true);
    expect([...el.querySelectorAll('[data-item]')].map((r) => r.getAttribute('data-item'))).toEqual(KEYS);
    expect([box('page').checked, box('state').checked, box('all').checked, button('[data-save]').disabled]).toEqual([false, true, false, true]);
    expect(el.querySelector('.cl-acts a')!.getAttribute('href')).toBe('/staff/public-website/certified-units-preview');
    expect(el.textContent).toContain('Never shown: e-mail, mobile number, PAN, GST number, contact person.');
  });

  it('closes what is part of a hidden detail, and keeps its own switch', async () => {
    await flip('state');
    expect([box('district').disabled, box('district').checked, box('address').disabled]).toEqual([true, false, true]);
    expect(row('district')).toContain('Hidden because “State” is hidden');
    expect(row('address')).toContain('Hidden because “District” is hidden');
    expect(status()).toBe('1 change is not saved yet.');
    await flip('page');
    button('[data-save]').click();
    await settle();
    const req = http.expectOne((r) => r.method === 'PUT' && r.url === api);
    expect(req.request.body.on).toBe(true);
    expect(req.request.body.items.filter((i: { on: boolean }) => !i.on).map((i: { key: string }) => i.key)).toEqual(['state', 'all']);
    req.flush({ message: 'Saved. The list of certified units is on.' });
    await settle();
    http.expectOne(api).flush(settings(true));
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('is on');
    expect(el.querySelector('.cl-acts a')!.getAttribute('href')).toBe('/certified-units');
  });

  it('undoes the changes, and keeps them when they could not be saved', async () => {
    await flip('prod');
    await flip('sus');
    expect(status()).toBe('2 changes are not saved yet.');
    button('[data-undo]').click();
    await settle();
    expect([box('prod').checked, box('pic').checked, button('[data-save]').disabled]).toEqual([true, true, true]);
    await flip('why');
    button('[data-save]').click();
    await settle();
    http.expectOne((r) => r.method === 'PUT').flush({ title: 'The changes could not be saved.' }, { status: 400, statusText: 'x' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('could not be saved');
    expect([box('why').checked, button('[data-save]').disabled]).toEqual([false, false]);
  });
});
