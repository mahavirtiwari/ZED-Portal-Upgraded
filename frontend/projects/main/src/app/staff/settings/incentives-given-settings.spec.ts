import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { IncentivesGivenSettings, IncentiveSettings } from './incentives-given-settings';
import { PUBLIC_WEBSITE_TABS } from './public-website';

describe('IncentivesGivenSettings', () => {
  let fixture: ComponentFixture<IncentivesGivenSettings>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const api = '/api/staff/public-website/incentives-given';
  const KEYS = ['state', 'district', 'size', 'gender', 'udyam', 'level', 'tot', 'service', 'date', 'amount', 'app', 'appr', 'cert', 'byU', 'byC', 'fa', 'tu', 'oth', 'dep'];
  const HIDDEN = ['gender', 'udyam', 'app', 'appr', 'cert'];
  const settings = (on = false): IncentiveSettings => ({ on, items: KEYS.map((key) => ({ key, on: !HIDDEN.includes(key), needs: key === 'district' ? 'state' : null })) });

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [IncentivesGivenSettings], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(IncentivesGivenSettings);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(api).flush(settings());
    await settle();
  });
  afterEach(() => http.verify());

  const box = (key: string) => el.querySelector<HTMLInputElement>(`[data-sw="${key}"]`)!;
  const row = (key: string) => el.querySelector(`[data-item="${key}"]`)!.textContent!.trim();
  const status = () => el.querySelector('.ig-save p')!.textContent!.trim();
  const button = (q: string) => el.querySelector<HTMLButtonElement>(q)!;
  const flip = async (key: string) => { box(key).click(); await settle(); };

  it('is a tab of the Public website page, off at the start, with a switch for every detail', () => {
    expect(PUBLIC_WEBSITE_TABS.some((x) => x.component === IncentivesGivenSettings)).toBe(true);
    expect([...el.querySelectorAll('[data-item]')].map((r) => r.getAttribute('data-item'))).toEqual(KEYS);
    expect([box('page').checked, box('state').checked, box('udyam').checked, button('[data-save]').disabled]).toEqual([false, true, false, true]);
    expect(el.querySelector('.ig-acts a')!.getAttribute('href')).toBe('/staff/public-website/incentives-given-preview');
    expect(el.textContent).toContain('Never shown: address, e-mail, mobile number, PAN, bank account, contact person.');
    expect([row('gender'), row('udyam'), row('byU'), row('state')].map((r) => /Personal detail|Private number/.exec(r)?.[0])).toEqual(['Personal detail', 'Private number', undefined, undefined]);
    expect([row('byU').endsWith('On'), row('state').endsWith('Shown'), row('cert').endsWith('Hidden')]).toEqual([true, true, true]);
  });

  it('closes what is part of a hidden detail, and keeps its own switch', async () => {
    await flip('state');
    expect([box('district').disabled, box('district').checked]).toEqual([true, false]);
    expect(row('district')).toContain('Hidden because “State” is hidden');
    expect(status()).toBe('1 change is not saved yet.');
    await flip('page');
    button('[data-save]').click();
    await settle();
    const req = http.expectOne((r) => r.method === 'PUT' && r.url === api);
    expect(req.request.body.on).toBe(true);
    expect(req.request.body.items.filter((i: { on: boolean }) => !i.on).map((i: { key: string }) => i.key)).toEqual(['state', ...HIDDEN]);
    req.flush({ message: 'Saved. The list of incentives is on.' });
    await settle();
    http.expectOne(api).flush(settings(true));
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('is on');
    expect(el.querySelector('.ig-acts a')!.getAttribute('href')).toBe('/incentives/submissions');
  });

  it('undoes the changes, and keeps them when they could not be saved', async () => {
    await flip('state');
    await flip('byU');
    expect(status()).toBe('2 changes are not saved yet.');
    button('[data-undo]').click();
    await settle();
    expect([box('state').checked, box('district').checked, button('[data-save]').disabled]).toEqual([true, true, true]);
    await flip('tot');
    button('[data-save]').click();
    await settle();
    http.expectOne((r) => r.method === 'PUT').flush({ title: 'The changes could not be saved.' }, { status: 400, statusText: 'x' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('could not be saved');
    expect([box('tot').checked, button('[data-save]').disabled]).toEqual([false, false]);
  });
});
