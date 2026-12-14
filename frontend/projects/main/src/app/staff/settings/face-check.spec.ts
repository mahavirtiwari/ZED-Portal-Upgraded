import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FaceCheckSettingsPage } from './face-check';

describe('FaceCheckSettingsPage', () => {
  let fixture: ComponentFixture<FaceCheckSettingsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const settings = { threshold: 0.363, attempts: 3, defaultThreshold: 0.363, defaultAttempts: 3, minThreshold: 0.2, maxThreshold: 0.9, minAttempts: 1, maxAttempts: 5,
    liveness: 0.08, defaultLiveness: 0.08, minLiveness: 0.02, maxLiveness: 0.4 };

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [FaceCheckSettingsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(FaceCheckSettingsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/settings/face-check').flush(settings);
    await settle();
  });

  afterEach(() => http.verify());

  const save = () => el.querySelector('button[type=submit]') as HTMLButtonElement;

  function type(id: string, value: string) {
    const input = el.querySelector(`#${id}`) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();
  }

  it('saves the threshold and the selfies per punch after a change', async () => {
    expect((el.querySelector('#fc-threshold') as HTMLInputElement).value).toBe('0.363');
    expect(save().disabled).toBe(true);
    type('fc-threshold', '0.45');
    type('fc-attempts', '2');
    expect(save().disabled).toBe(false);
    save().click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/settings/face-check');
    expect(put.request.body).toEqual({ threshold: 0.45, attempts: 2, liveness: 0.08 });
    put.flush({ message: 'Face check settings saved.' });
    await settle();
    expect(el.querySelector('.alert-success')?.textContent).toContain('saved');
    expect(save().disabled).toBe(true);
  });

  it('shows the refusal of the server', async () => {
    type('fc-attempts', '4');
    save().click();
    http.expectOne((r) => r.method === 'PUT').flush({ title: 'The setting could not be saved.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')).not.toBeNull();
  });

  // 2026-12-13 (Admin audit follow-up): the server's checks on the page, with its messages; what was stored is shown.
  it('checks the ranges before saving and shows the stored (rounded) threshold', async () => {
    type('fc-attempts', '2.5');
    save().click();
    await settle();
    expect(el.querySelector('.alert-danger')?.textContent).toContain('Please enter the selfies allowed per punch, from 1 to 5.');
    type('fc-attempts', '2');
    type('fc-threshold', '0.95');
    save().click();
    await settle();
    expect(el.querySelector('.alert-danger')?.textContent).toContain('Please enter a match threshold from 0.20 to 0.90.');
    http.expectNone((r) => r.method === 'PUT');

    type('fc-threshold', '0.4567');
    save().click();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body).toEqual({ threshold: 0.4567, attempts: 2, liveness: 0.08 });
    put.flush({ message: 'Face check settings saved.', threshold: 0.457, attempts: 2 });
    await settle();
    expect((el.querySelector('#fc-threshold') as HTMLInputElement).value).toBe('0.457');
    expect(save().disabled).toBe(true);
  });

  // 2026-12-14 (the user: a photo of a screen was accepted): the liveness minimum of the head-turned second selfie.
  it('saves the liveness minimum within its range', async () => {
    expect((el.querySelector('#fc-liveness') as HTMLInputElement).value).toBe('0.08');
    type('fc-liveness', '0.5');
    save().click();
    await settle();
    expect(el.querySelector('.alert-danger')?.textContent).toContain('Please enter a liveness minimum from 0.02 to 0.40.');
    http.expectNone((r) => r.method === 'PUT');
    type('fc-liveness', '0.12');
    save().click();
    const put = http.expectOne((r) => r.method === 'PUT');
    expect(put.request.body).toEqual({ threshold: 0.363, attempts: 3, liveness: 0.12 });
    put.flush({ message: 'Face check settings saved.', threshold: 0.363, attempts: 3, liveness: 0.12 });
    await settle();
    expect(save().disabled).toBe(true);
    expect(el.textContent).toContain('Not a live photo');
  });
  // 2026-12-14 (the user: "Add a minimum app version"): the least version of each app, saved on its own; blank is no minimum.
  it('saves the minimum app versions on their own, blank meaning none', async () => {
    const saveVersions = () => el.querySelector('.fc-versions button[type=submit]') as HTMLButtonElement;
    expect((el.querySelector('#fc-min-assessor') as HTMLInputElement).value).toBe('');
    expect(saveVersions().disabled).toBe(true);
    type('fc-min-assessor', 'v2.0');
    saveVersions().click();
    await settle();
    expect(el.querySelector('.alert-danger')?.textContent).toContain('Please enter a version such as 2.0.790 (numbers with dots), or leave it blank for no minimum.');
    http.expectNone((r) => r.method === 'PUT');
    type('fc-min-assessor', ' 2.0.790 ');
    saveVersions().click();
    const put = http.expectOne('/api/staff/settings/face-check/app-versions');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ assessorAppMinimum: '2.0.790', consultantAppMinimum: '' });
    put.flush({ message: 'Minimum app versions saved.', assessorAppMinimum: '2.0.790', consultantAppMinimum: '' });
    await settle();
    expect(el.querySelector('.alert-success')?.textContent).toContain('Minimum app versions saved.');
    expect(saveVersions().disabled).toBe(true);
    // The face check's own Save is untouched.
    expect(save().disabled).toBe(true);
  });
});
