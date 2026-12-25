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

  const row = (key: string) => el.querySelector<HTMLElement>(`[data-row="${key}"]`)!;
  const box = (key: string) => row(key).querySelector<HTMLInputElement>('input[role="switch"]')!;
  const button = (name: string) => el.querySelector<HTMLButtonElement>(`[data-${name}]`)!;
  const message = () => el.querySelector('[data-message]')!.textContent!.trim();
  const states = () => [...el.querySelectorAll('.ss-state')].map((b) => b.textContent!.trim());
  async function type(key: string, share: string, value: string) {
    const input = row(key).querySelector<HTMLInputElement>(`[data-share="${share}"]`)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  }
  async function pick(selector: string, value: string) {
    const select = el.querySelector<HTMLSelectElement>(selector)!;
    select.value = value;
    select.dispatchEvent(new Event('change'));
    await settle();
  }
  async function click(target: HTMLElement) {
    target.click();
    await settle();
  }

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

  it('lists the states on the left and every level of the open one, without counts', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    expect(states()).toEqual(['Andhra Pradesh']);
    expect([...el.querySelectorAll('[data-open="28"] [data-row]')].map((r) => r.getAttribute('data-row'))).toEqual([
      'certification-Bronze', 'certification-Silver', 'certification-Gold', 'certification-ZEDX', 'handholding-Silver', 'handholding-Gold', 'handholding-ZEDX',
    ]);
    expect(box('certification-Bronze').checked).toBe(false);
    expect(box('certification-Silver').checked).toBe(true);
    expect(box('handholding-ZEDX').getAttribute('aria-label')).toBe('Andhra Pradesh subsidy for ZED-X handholding');
    expect(el.textContent).not.toContain('On for');
    expect(el.textContent).toContain('with a central subsidy of 90%, a state share of 20% pays the remaining 10%');
    expect(button('save').disabled).toBe(true);
    expect(message()).toBe('');
  });

  it('saves the changed levels of the state together, off after a confirmation', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    await click(box('certification-Silver'));
    await type('handholding-Gold', 'medium', '75');
    expect(message()).toBe('2 levels changed, not saved yet.');
    await click(button('save'));
    expect(ask.mock.calls[0][0]).toMatchObject({ danger: true });
    expect(ask.mock.calls[0][0].message).toContain('Silver certification');
    http.expectNone(`${URL}/28`);

    ask.mockResolvedValue(true);
    await click(button('save'));
    const put = http.expectOne(`${URL}/28`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ levels: [
      { scheme: 'certification', level: 'Silver', on: false, micro: 100, small: 100, medium: 50 },
      { scheme: 'handholding', level: 'Gold', on: true, micro: 100, small: 100, medium: 75 },
    ] });
    put.flush({ message: 'saved' });
    await settle();
    http.expectOne(URL).flush(data(false));
    await settle();
    expect(box('certification-Silver').checked).toBe(false);
    expect(button('save').disabled).toBe(true);
  });

  it('asks for the share of a level switched on without one, and names it', async () => {
    const d = data();
    Object.assign(d.states[0].handholding[0], { on: false, micro: 0, small: 0, medium: 0 });
    http.expectOne(URL).flush(d);
    await settle();
    await click(box('handholding-Silver'));
    await click(button('save'));
    expect(message()).toBe('Enter the share for Silver handholding, or switch it off.');
    expect(row('handholding-Silver').querySelectorAll('.is-wrong').length).toBe(3);
    await type('handholding-Silver', 'micro', '120');
    expect(row('handholding-Silver').querySelector('.is-wrong')).toBeNull();
    await click(button('save'));
    expect(message()).toBe('Enter a share from 0 to 100 (up to two decimals) for Silver handholding.');
    await type('handholding-Silver', 'micro', '20');
    await click(button('save'));
    const put = http.expectOne(`${URL}/28`);
    expect(put.request.body).toEqual({ levels: [{ scheme: 'handholding', level: 'Silver', on: true, micro: 20, small: 0, medium: 0 }] });
    put.flush({ title: 'not saved' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    // What was typed stays, to try again; Cancel puts the saved setting back.
    expect(box('handholding-Silver').checked).toBe(true);
    await click(button('cancel'));
    expect(box('handholding-Silver').checked).toBe(false);
    expect(message()).toBe('');
  });

  it('keeps every change made before the page has drawn the first one', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    for (const [share, value] of [['micro', '20'], ['small', '40'], ['medium', '50']]) {
      const input = row('certification-Bronze').querySelector<HTMLInputElement>(`[data-share="${share}"]`)!;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
    box('certification-Bronze').click();
    await settle();
    await click(button('save'));
    const put = http.expectOne(`${URL}/28`);
    expect(put.request.body).toEqual({ levels: [{ scheme: 'certification', level: 'Bronze', on: true, micro: 20, small: 40, medium: 50 }] });
    put.flush({ message: 'saved' });
    await settle();
    http.expectOne(URL).flush(data());
  });

  it('says when a saved subsidy is on with a share of 0%', async () => {
    const d = data();
    Object.assign(d.states[0].handholding[2], { micro: 0, small: 0, medium: 0 });
    http.expectOne(URL).flush(d);
    await settle();
    expect(message()).toBe('On with a share of 0%, so the state pays nothing: ZED-X handholding.');
  });

  it('adds a state, finds states, and does not leave unsaved changes', async () => {
    http.expectOne(URL).flush(data());
    await settle();
    await pick('[data-add-state]', '29');
    await click(button('add'));
    expect(states()).toEqual(['Andhra Pradesh', 'Karnataka']);
    expect(el.querySelector('[data-open]')!.getAttribute('data-open')).toBe('29');
    expect([...el.querySelectorAll<HTMLOptionElement>('[data-add-state] option')].map((o) => o.value)).toEqual(['', '33']);

    await click(box('certification-Bronze'));
    await click(el.querySelector<HTMLElement>('[data-state="28"]')!);
    expect(el.querySelector('[data-open]')!.getAttribute('data-open')).toBe('29');
    expect(message()).toBe('Please save or cancel your changes to Karnataka first.');
    await click(button('cancel'));
    await click(el.querySelector<HTMLElement>('[data-state="28"]')!);
    expect(el.querySelector('[data-open]')!.getAttribute('data-open')).toBe('28');

    await pick('[data-show]', 'off');
    expect(states()).toEqual(['Karnataka']);
    await pick('[data-show]', 'on');
    expect(states()).toEqual(['Andhra Pradesh']);
    await pick('[data-show]', 'all');
    const search = el.querySelector<HTMLInputElement>('[data-search]')!;
    search.value = 'karn';
    search.dispatchEvent(new Event('input'));
    await settle();
    expect(states()).toEqual(['Karnataka']);
  });
});
