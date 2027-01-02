import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  ElementRef,
  inject,
  input,
  OnDestroy,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { CaptchaMode, ClientConfig, ClientConfigService } from './client-config';
// 2026-12-14 (the user): the wording through Administration → Texts (main/content/page-text, built into all three portals).
import { TextPipe, t } from '../../../main/src/app/content/page-text';

interface GRecaptcha {
  ready(cb: () => void): void;
  render(el: HTMLElement, opts: { sitekey: string; callback: (t: string) => void; 'expired-callback': () => void }): number;
  reset(id?: number): void;
}

declare global {
  interface Window {
    grecaptcha?: GRecaptcha;
  }
}

let scriptLoading: Promise<GRecaptcha> | null = null;

function loadRecaptcha(): Promise<GRecaptcha> {
  scriptLoading ??= new Promise((resolve, reject) => {
    const script = document.createElement('script');
    script.src = 'https://www.google.com/recaptcha/api.js?render=explicit';
    script.async = true;
    script.onload = () => window.grecaptcha!.ready(() => resolve(window.grecaptcha!));
    script.onerror = () => {
      scriptLoading = null; // tried again the next time a captcha is shown
      reject(new Error('Could not load reCAPTCHA'));
    };
    document.head.appendChild(script);
  });
  return scriptLoading;
}

interface TextChallenge {
  id: string;
  image: string;
}

/**
 * The forms' captcha, as the Admin chose it (Captcha Settings): the portal's own picture of 6 letters and digits
 * (token "id.answer" once 6 characters are typed), or the Google reCAPTCHA v2 checkbox (token when solved). Emits ''
 * while unsolved and 'disabled' when the captcha is off; then nothing is shown, the optional `label` heading included.
 */
@Component({
  selector: 'zed-recaptcha',
  imports: [TextPipe],
  template: `
    @if (mode() !== 'off') {
      @if (label()) {
        <label>{{ label() }}</label>
      }
      @if (mode() === 'text') {
        <!-- Picture, refresh and answer on one line (they wrap only on a narrow screen). -->
        <div class="zed-text-captcha d-flex flex-wrap align-items-center gap-2">
          @if (challenge(); as c) {
            <img [src]="c.image" width="160" height="50" [alt]="'Captcha: type the 6 letters and numbers shown' | t: 'common.captcha.imageAlt'" class="zed-captcha-image" />
          }
          <button type="button" class="btn btn-link p-1 zed-captcha-refresh" [title]="'New captcha' | t: 'common.captcha.refreshTitle'" [attr.aria-label]="'Show a new captcha' | t: 'common.captcha.refreshAria'" (click)="refresh()">
            <svg width="22" height="22" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <path d="M21 12a9 9 0 1 1-2.64-6.36" /><path d="M21 3v6h-6" />
            </svg>
          </button>
          <input type="text" class="form-control zed-captcha-input" maxlength="6" autocomplete="off" autocapitalize="characters"
                 spellcheck="false" [placeholder]="'Enter captcha' | t: 'common.captcha.placeholder'" [attr.aria-label]="'Captcha' | t: 'common.captcha.aria'" [value]="answer()" (input)="onAnswer($event)" />
        </div>
      } @else {
        <div #host class="d-flex justify-content-center"></div>
      }
    }
    @if (loadError()) {
      <p class="text-danger small mt-1">{{ loadError() }}</p>
    }
  `,
  styles: `
    .zed-captcha-image { border: 1px solid #ccc; border-radius: 4px; height: 50px; width: auto; }
    .zed-captcha-refresh { color: var(--zt-mid); line-height: 1; }
    .zed-captcha-input { flex: 1 1 140px; min-width: 140px; max-width: 220px; height: 50px; letter-spacing: 3px; text-transform: uppercase; }
    .zed-captcha-input::placeholder { letter-spacing: normal; text-transform: none; }
  `,
})
export class Recaptcha implements OnDestroy {
  private readonly config = inject(ClientConfigService);
  private readonly http = inject(HttpClient);
  private readonly host = viewChild<ElementRef<HTMLElement>>('host');
  private widgetId: number | null = null;
  private api: GRecaptcha | null = null;

  readonly token = output<string>();
  /** Heading above the captcha (e.g. "Verification"), shown only with it. */
  readonly label = input('');
  /** Google's box with this key, whatever captcha is in force: the Admin tests the keys with it before choosing Google. */
  readonly testSiteKey = input('');
  protected readonly mode = signal<CaptchaMode>('off');
  protected readonly challenge = signal<TextChallenge | null>(null);
  protected readonly answer = signal('');
  protected readonly loadError = signal('');

  constructor() {
    // A page opened by a click (after Logout, Forgot password?) asks for the setting again, unless it was just loaded.
    afterNextRender(() => void this.show(this.inForce(5_000)));
  }

  private inForce(maxAge = 0): Promise<ClientConfig> {
    const key = this.testSiteKey();
    return key ? Promise.resolve({ captchaEnabled: true, captchaMode: 'google', captchaSiteKey: key, legacyPortalUrl: '' }) : this.config.current(maxAge);
  }

  /** Shows the captcha of `config`; the one already shown stays when the Admin's choice is the same. */
  private async show(config: Promise<ClientConfig>, keep = false): Promise<void> {
    let changed = !keep;
    try {
      const cfg = await config;
      const mode: CaptchaMode = cfg.captchaEnabled ? (cfg.captchaMode ?? 'google') : 'off';
      if (keep && mode === this.mode()) return;
      changed = true;
      this.widgetId = null;
      this.loadError.set('');
      this.mode.set(mode);
      if (mode === 'off') {
        this.token.emit('disabled');
        return;
      }
      this.token.emit('');
      if (mode === 'text') {
        await this.refresh(false);
        return;
      }
      this.api = await loadRecaptcha();
      // Wait one tick for the @if block to render the host element.
      setTimeout(() => {
        const el = this.host()?.nativeElement;
        if (!el || !this.api) return;
        this.widgetId = this.api.render(el, {
          sitekey: cfg.captchaSiteKey,
          callback: (t) => this.token.emit(t),
          'expired-callback': () => this.token.emit(''),
        });
      });
    } catch {
      if (changed) this.loadError.set(t('common.captcha.widgetError', 'The verification widget could not be loaded. Please refresh the page.'));
    }
  }

  /**
   * A new picture (each one is checked once only, so the forms call reset() after every failed submit). The server has no
   * picture (404) once the Admin chose another captcha: that one is shown then (`follow`).
   */
  async refresh(follow = true): Promise<void> {
    this.answer.set('');
    this.token.emit('');
    try {
      this.challenge.set(await firstValueFrom(this.http.get<TextChallenge>('/api/captcha')));
      this.loadError.set('');
    } catch (err) {
      this.challenge.set(null);
      this.loadError.set(t('common.captcha.loadError', 'The captcha could not be loaded. Please click the refresh button or reload the page.'));
      if (follow && err instanceof HttpErrorResponse && err.status === 404) await this.show(this.inForce(), true);
    }
  }

  protected onAnswer(event: Event): void {
    const input = event.target as HTMLInputElement;
    const value = input.value.toUpperCase().replace(/[^A-Z0-9]/g, '').slice(0, 6);
    input.value = value;
    this.answer.set(value);
    const c = this.challenge();
    this.token.emit(c && value.length === 6 ? `${c.id}.${value}` : '');
  }

  /**
   * After every failed submit. 2027-01-02 (rule 102): the Admin may have changed the captcha since the page was opened (the
   * form then got "Invalid Captcha." each time, without a captcha to answer): the one in force now is shown.
   */
  reset(): void {
    if (this.mode() === 'text') {
      void this.refresh();
      return;
    }
    if (this.api && this.widgetId !== null) {
      this.api.reset(this.widgetId);
      this.token.emit('');
    }
    void this.show(this.inForce(), true);
  }

  ngOnDestroy(): void {
    if (this.api && this.widgetId !== null) this.api.reset(this.widgetId);
  }
}
