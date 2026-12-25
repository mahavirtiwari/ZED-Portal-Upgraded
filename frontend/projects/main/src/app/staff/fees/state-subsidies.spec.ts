import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ConfirmService } from '../confirm-dialog';
import { StateSubsidiesPage } from './state-subsidies';

const URL = '/api/staff/fees/state-subsidies';
const LEVELS = [['Bronze', 'Bronze'], ['Silver', 'Silver'], ['Gold', 'Gold'], ['ZEDX', 'ZED-X']].map(([level, name]) => ({ level, name }));
const rule = (l: { level: string; name: string }, on: boolean) => ({ ...l, on, micro: 100, small: 100, medium: 50, updatedBy: null, updatedOn: null });

/** 2026-12-24: Admin → Fees & Finance → State Subsidies. */
describe('StateSubsidiesPage', () => {
  let fixture: ComponentFixture<StateSubsidiesPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const data = (silver = true) => ({
    ready: true,
    states: [{
      code: '28', name: 'Andhra Pradesh',
      certification: LEVELS.map((l) => rule(l, l.level === 'Silver' ? silver : l.level === 'Gold')),
      handholding: LEVELS.slice(1).map((l) => rule(l, true)),
    }],
    others: [{ code: '29', name: 'Karnataka' }, { code: '33', name: 'Tamil Nadu' }],
    levels: { certification: LEVELS, handholding: LEVELS.slice(1) },
  });

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const row = (state: string, key: string) => el.querySelector<HTMLElement>(`[data-state="${state}"] [data-row="${key}"]`)!;
  const box = (state: string, key: string) => row(state, key).querySelector<HTMLInputElement>('input[role="switch"]')!;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [StateSubsidiesPage], providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(StateSubsidiesPage);
    el = fixture.nativeElement;
    await settle();
  });

  afterEach(() => http.verify());

  it('shows a switch for every certification and handholding level of a state', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    expect([...el.querySelectorAll('[data-state="28"] [data-row]')].map((r) => r.getAttribute('data-row'))).toEqual([
      'certification-Bronze', 'certification-Silver', 'certification-Gold', 'certification-ZEDX', 'handholding-Silver', 'handholding-Gold', 'handholding-ZEDX',
    ]);
    expect(box('28', 'certification-Bronze').checked).toBe(false);
    expect(box('28', 'certification-Silver').checked).toBe(true);
    expect(box('28', 'handholding-ZEDX').getAttribute('aria-label')).toBe('Andhra Pradesh subsidy for ZED-X handholding');
    expect(el.querySelector('[data-on-count]')!.textContent).toContain('On for 5');
  });

  it('switches one level off after the confirmation, and keeps it on when cancelled', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    box('28', 'certification-Silver').click();
    await settle();
    expect(ask.mock.calls[0][0]).toMatchObject({ danger: true });
    expect(box('28', 'certification-Silver').checked).toBe(true);

    ask.mockResolvedValue(true);
    box('28', 'certification-Silver').click();
    await settle();
    const put = http.expectOne(`${URL}/28/certification/Silver`);
    expect(put.request.body).toEqual({ on: false, micro: 100, small: 100, medium: 50 });
    put.flush({ message: 'off' });
    await settle();
    http.expectOne(URL).flush(data(false));
    await settle();
    expect(box('28', 'certification-Silver').checked).toBe(false);
    expect(box('28', 'certification-Gold').checked).toBe(true);
  });

  it('adds another state with every level off, and a level without a share asks for it instead of an error', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    const select = el.querySelector<HTMLSelectElement>('[data-add-state]')!;
    select.value = '29';
    select.dispatchEvent(new Event('change'));
    await settle();
    el.querySelector<HTMLButtonElement>('[data-add]')!.click();
    await settle();
    expect([...select.options].map((o) => o.value)).toEqual(['', '33']);
    expect(el.querySelector('[data-state="29"] [data-on-count]')!.textContent).toContain('Off for every level');

    box('29', 'certification-Bronze').click();
    await settle();
    const bronze = () => row('29', 'certification-Bronze');
    const saveButton = () => bronze().querySelector<HTMLButtonElement>('[data-save]');
    http.expectNone(`${URL}/29/certification/Bronze`);
    expect(bronze().querySelector('[data-ask]')!.textContent!.trim()).toBe('Enter the state share (%), then press Save to switch it on.');
    expect(bronze().querySelector('.ss-switch')!.textContent).toContain('Not saved');
    expect(saveButton()!.disabled).toBe(true);
    expect(el.querySelector('[data-state="29"] [data-on-count]')!.textContent).toContain('Off for every level');

    // Switching back only takes the request away: nothing was saved, nothing to confirm.
    box('29', 'certification-Bronze').click();
    await settle();
    expect(box('29', 'certification-Bronze').checked).toBe(false);
    expect(saveButton()).toBeNull();

    box('29', 'certification-Bronze').click();
    await settle();
    const input = bronze().querySelector<HTMLInputElement>('[data-share="micro"]')!;
    input.value = '30';
    input.dispatchEvent(new Event('input'));
    await settle();
    saveButton()!.click();
    await settle();
    const put = http.expectOne(`${URL}/29/certification/Bronze`);
    expect(put.request.body).toEqual({ on: true, micro: 30, small: 0, medium: 0 });
    put.flush({ message: 'on' });
    await settle();
    const saved = data();
    saved.states.push({
      code: '29', name: 'Karnataka',
      certification: LEVELS.map((l) => ({ ...rule(l, l.level === 'Bronze'), micro: l.level === 'Bronze' ? 30 : 0, small: 0, medium: 0 })),
      handholding: LEVELS.slice(1).map((l) => ({ ...rule(l, false), micro: 0, small: 0, medium: 0 })),
    });
    http.expectOne(URL).flush(saved);
    await settle();
    expect(box('29', 'certification-Bronze').checked).toBe(true);
    expect(bronze().querySelector('[data-ask]')).toBeNull();
    expect(saveButton()).toBeNull();
  });

  it('puts the switch back when the server refuses it, and says when a subsidy is on with no share', async () => {
    const d = data(false);
    Object.assign(d.states[0].handholding[2], { micro: 0, small: 0, medium: 0 });
    http.expectOne(URL).flush(d);
    await settle();
    expect(row('28', 'handholding-ZEDX').querySelector('[data-ask]')!.textContent).toContain('the state pays nothing');
    expect(row('28', 'handholding-Gold').querySelector('[data-ask]')).toBeNull();

    box('28', 'certification-Silver').click();
    await settle();
    http.expectOne(`${URL}/28/certification/Silver`).flush({ title: 'not saved' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(box('28', 'certification-Silver').checked).toBe(false);
  });

  it('saves a changed share with the row button', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    expect(el.querySelector('[data-save]')).toBeNull();
    const input = row('28', 'handholding-Gold').querySelector<HTMLInputElement>('[data-share="medium"]')!;
    input.value = '75';
    input.dispatchEvent(new Event('input'));
    await settle();
    row('28', 'handholding-Gold').querySelector<HTMLButtonElement>('[data-save]')!.click();
    await settle();
    const put = http.expectOne(`${URL}/28/handholding/Gold`);
    expect(put.request.body).toEqual({ on: true, micro: 100, small: 100, medium: 75 });
    put.flush({ message: 'saved' });
    await settle();
    http.expectOne(URL).flush(data());
    await settle();
  });
});
