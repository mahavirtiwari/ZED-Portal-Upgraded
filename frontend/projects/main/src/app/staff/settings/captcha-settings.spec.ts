import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CaptchaSettingsPage } from './captcha-settings';

describe('CaptchaSettingsPage', () => {
  let fixture: ComponentFixture<CaptchaSettingsPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(settings: object) {
    await TestBed.configureTestingModule({
      imports: [CaptchaSettingsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(CaptchaSettingsPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne('/api/staff/settings/captcha').flush(settings);
    await settle();
  }

  const radio = (id: string) => el.querySelector(`#${id}`) as HTMLInputElement;

  afterEach(() => http.verify());

  it('enables the 6-character captcha', async () => {
    await create({ mode: 'off', googleAvailable: false });
    expect(radio('captcha-off').checked).toBe(true);
    // Google is offered only when its keys are configured.
    expect(radio('captcha-google')).toBeNull();
    const saveButton = () => el.querySelector('button[type=submit]') as HTMLButtonElement;
    expect(el.querySelector('.captcha-option.is-on .status-badge')!.textContent!.trim()).toBe('Current');
    expect(saveButton().disabled).toBe(true);
    // The protection now, where it applies, and a note on Google while it has no keys.
    expect(el.querySelector('.cap-status')!.classList).toContain('off');
    expect(el.querySelector('.cap-status')!.textContent).toContain('No captcha on the forms');
    expect([...el.querySelectorAll('.where-chip')].map((c) => c.textContent!.trim()))
      .toEqual(['Login', 'Registration', 'Contact ZED', 'Forgot password', 'Not the MSME mobile app']);
    expect(el.textContent).toContain('offered here once its keys are set');

    radio('captcha-text').click();
    await settle();
    expect(saveButton().disabled).toBe(false);
    expect(el.querySelector('.form-actions')!.textContent).toContain('Not saved yet. Captcha off → Captcha on');
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/staff/settings/captcha');
    expect(put.request.body).toEqual({ mode: 'text' });
    put.flush({ message: 'Captcha setting saved.' });
    await settle();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Captcha setting saved.');
    expect(el.querySelector('.cap-status')!.textContent).toContain("Forms protected by the portal's own captcha");
  });

  it('offers Google reCAPTCHA when the server has its keys and shows refusals', async () => {
    await create({ mode: 'google', googleAvailable: true });
    expect(radio('captcha-google').checked).toBe(true);
    radio('captcha-off').click();
    await settle();
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await settle();
    http.expectOne((r) => r.method === 'PUT').flush({ title: 'Please select a captcha option.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-danger')!.textContent).toContain('Please select a captcha option.');
  });

  it('saves Google only after its box is ticked, and asks for a new tick when refused', async () => {
    let tick: (token: string) => void = () => undefined;
    let sitekey = '';
    let resets = 0;
    window.grecaptcha = {
      ready: (cb) => cb(),
      render: (_el, opts) => {
        sitekey = opts.sitekey;
        tick = opts.callback;
        return 1;
      },
      reset: () => void resets++,
    };
    const append = document.head.appendChild.bind(document.head);
    const spy = vi.spyOn(document.head, 'appendChild').mockImplementation((node) => {
      if (!(node instanceof HTMLScriptElement)) return append(node);
      setTimeout(() => node.onload?.(new Event('load')));
      return node;
    });
    try {
      await create({ mode: 'text', googleAvailable: true, googleSiteKey: 'public-key' });
      const saveButton = () => el.querySelector('button[type=submit]') as HTMLButtonElement;
      expect(el.querySelector('.google-test')).toBeNull();
      radio('captcha-google').click();
      await settle();
      await settle();
      await settle();
      // The box of the server's own key, though another captcha is in force; no Save before it is ticked.
      expect(sitekey).toBe('public-key');
      expect(saveButton().disabled).toBe(true);
      tick('ticked');
      await settle();
      expect(saveButton().disabled).toBe(false);

      (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
      await settle();
      const put = http.expectOne((r) => r.method === 'PUT');
      expect(put.request.body).toEqual({ mode: 'google', googleToken: 'ticked' });
      put.flush({ title: 'Not saved. Google did not accept the test.' }, { status: 400, statusText: 'Bad Request' });
      await settle();
      expect(el.querySelector('.alert-danger')!.textContent).toContain('Not saved.');
      expect(el.querySelector('.cap-status')!.textContent).toContain("the portal's own captcha");
      expect(resets).toBe(1);
      expect(saveButton().disabled).toBe(true);

      // Off and the own captcha are saved without Google.
      radio('captcha-off').click();
      await settle();
      expect(el.querySelector('.google-test')).toBeNull();
      expect(saveButton().disabled).toBe(false);
    } finally {
      spy.mockRestore();
      delete window.grecaptcha;
    }
  });
});
