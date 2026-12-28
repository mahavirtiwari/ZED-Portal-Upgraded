import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConfirmService } from '../confirm-dialog';
import { JoiningRewardSwitchComponent } from './joining-reward-switch';

/** 2026-12-03: Master → Payments, the joining reward on / off of the portal chosen. */
describe('JoiningRewardSwitchComponent', () => {
  let fixture: ComponentFixture<JoiningRewardSwitchComponent>;
  let http: HttpTestingController;
  let el: HTMLElement;

  const on = { enabled: true, from: null, to: null, status: 'on' };
  const off = { enabled: false, from: null, to: null, status: 'off' };

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function open(state: object) {
    fixture = TestBed.createComponent(JoiningRewardSwitchComponent);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/fees/joining-reward').flush(state);
    await settle();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [JoiningRewardSwitchComponent], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('shows the reward on and switches it off after the confirmation', async () => {
    await open({ ...on, updatedBy: null, updatedOn: null });
    expect(el.querySelector('[data-reward-state]')!.textContent!.trim()).toBe('On');
    expect(el.querySelector('.jr-note')!.textContent).toContain('On for ZED Certification');
    expect(el.querySelector('.jr-changed')).toBeNull();

    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    (el.querySelector('[data-reward-off]') as HTMLButtonElement).click();
    await settle();
    expect(ask.mock.calls[0][0]).toMatchObject({ title: 'Switch the Joining Reward Off?', danger: true });
    http.expectNone('/api/staff/fees/joining-reward');

    ask.mockResolvedValue(true);
    (el.querySelector('[data-reward-off]') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/fees/joining-reward');
    expect(put.request.body).toEqual({ enabled: false });
    put.flush({ message: 'The joining reward is off.' });
    await settle();
    http.expectOne((r) => r.method === 'GET' && r.url === '/api/staff/fees/joining-reward')
      .flush({ ...off, updatedBy: 'ADMIN1', updatedOn: '2026-12-03T04:00:00' });
    await settle();

    expect(el.querySelector('[data-reward-state]')!.textContent!.trim()).toBe('Off');
    expect(el.querySelector('.jr-switch')!.classList).toContain('is-off');
    expect(el.querySelector('.jr-note')!.textContent).toContain('Switched off for ZED Certification');
    // Who and when, in Indian time.
    expect(el.querySelector('.jr-changed')!.textContent).toContain('Last changed by ADMIN1 on 03-12-2026 09:30.');
    expect(el.querySelector('.alert-success')!.textContent).toContain('The joining reward is off.');
    expect(el.querySelector('[data-reward-on]')!.textContent!.trim()).toBe('Switch On');
  });

  it('switches a switched-off reward on again', async () => {
    await open({ ...off, updatedBy: 'ADMIN1', updatedOn: '2026-12-03T04:00:00' });
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    (el.querySelector('[data-reward-on]') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body).toEqual({ enabled: true });
    put.flush({ message: 'The joining reward is on.' });
    await settle();
    http.expectOne((r) => r.method === 'GET').flush({ ...on, updatedBy: 'ADMIN1', updatedOn: '2026-12-03T05:00:00' });
    await settle();
    expect(el.querySelector('[data-reward-state]')!.textContent!.trim()).toBe('On');
  });

  it('shows the error when the save is refused', async () => {
    await open({ ...on, updatedBy: null, updatedOn: null });
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    (el.querySelector('[data-reward-off]') as HTMLButtonElement).click();
    await settle();
    http.expectOne((r) => r.method === 'PUT').flush({ title: 'The setting could not be saved. Please try again.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('The setting could not be saved. Please try again.');
    expect(el.querySelector('[data-reward-state]')!.textContent!.trim()).toBe('On');
  });

  function pick(id: string, value: string) {
    const input = el.querySelector(id) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  it('saves the effective dates and says the fixed 1 year', async () => {
    await open({ ...on, updatedBy: null, updatedOn: null });
    expect(el.querySelector('[data-reward-year]')!.textContent).toContain('only within 1 year from its date of registration');
    const save = el.querySelector('[data-reward-save-dates]') as HTMLButtonElement;
    expect(save.disabled).toBe(true);

    pick('#jr-from', '2027-02-01');
    pick('#jr-to', '2027-01-31');
    expect(save.disabled).toBe(false);
    save.click();
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('The end date cannot be before the start date.');

    pick('#jr-to', '');
    save.click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/fees/joining-reward/dates');
    expect(put.request.body).toEqual({ from: '2027-02-01', to: null });
    put.flush({ message: 'Dates saved.' });
    await settle();
    http.expectOne((r) => r.method === 'GET').flush({ ...on, from: '2027-02-01', status: 'future', updatedBy: 'ADMIN1', updatedOn: '2026-12-29T05:00:00' });
    await settle();
    expect(el.querySelector('.alert-danger')).toBeNull();
    expect(el.querySelector('[data-reward-state]')!.textContent!.trim()).toBe('On, starts later');
    expect(el.querySelector('.jr-note')!.textContent).toContain('it starts on 01 Feb 2027');
    expect(save.disabled).toBe(true);
  });

  it('says when the end date is over', async () => {
    await open({ ...on, to: '2026-12-28', status: 'ended', updatedBy: 'ADMIN1', updatedOn: '2026-12-03T04:00:00' });
    expect(el.querySelector('[data-reward-state]')!.textContent!.trim()).toBe('On, but ended');
    expect(el.querySelector('.jr-note')!.textContent).toContain('it ended on 28 Dec 2026');
    expect(el.querySelector('.jr-switch')!.classList).toContain('is-off');
    expect((el.querySelector('#jr-to') as HTMLInputElement).value).toBe('2026-12-28');
    expect(el.querySelector('[data-reward-off]')).not.toBeNull();
  });

  it('keeps dates typed but not saved when the switch is changed', async () => {
    await open({ ...on, updatedBy: null, updatedOn: null });
    pick('#jr-to', '2027-03-31');
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    (el.querySelector('[data-reward-off]') as HTMLButtonElement).click();
    await settle();
    http.expectOne((r) => r.method === 'PUT').flush({ message: 'Off.' });
    await settle();
    http.expectOne((r) => r.method === 'GET').flush({ ...off, updatedBy: 'ADMIN1', updatedOn: '2026-12-29T05:00:00' });
    await settle();
    expect((el.querySelector('#jr-to') as HTMLInputElement).value).toBe('2027-03-31');
  });
});
