import { AfterViewInit, Component, ElementRef, OnDestroy, inject, signal, viewChild } from '@angular/core';
import { TextPipe } from '../../content/page-text';

/**
 * The Bhashini website translation plugin, as on zed.msme.gov.in (js/bhashini.js there). 2026-12-19 (security audit M-10): the
 * vendor publishes only this mutable "v3" file (changed on 2 Dec 2026, no versioned copy), so it cannot carry an integrity hash
 * that would not break at the vendor's next update; it is loaded only once the applicant asks for it (below), and the portal's
 * Content-Security-Policy allows scripts from this host only.
 */
export const BHASHINI_PLUGIN_SRC = 'https://translation-plugin.bhashini.co.in/v3/website_translation_utility.js';

/** Where the plugin keeps the language the applicant chose ("en" = the page's own). */
export const BHASHINI_LANGUAGE_KEY = 'preferredLanguage';

interface BhashiniWindow extends Window {
  /** The plugin's container, kept across sign-outs (the plugin looks it up once, when its script runs). */
  __zedBhashiniHost?: HTMLElement;
}

/**
 * 2026-11-17 (the user: "Implement Bhashini plugin as per ZED website"): the language menu of the applicant's header.
 * The plugin (Government of India's Bhashini translation) builds its menu inside <code>.bhashini-plugin-container</code>
 * when its script runs, and translates the page in place. The container it filled is kept and moved back into the header
 * when the header is drawn again (after signing out and in), since the plugin does not look for a new one.
 *
 * 2026-12-19 (security audit M-10): the third-party script no longer runs on every signed-in page. The header shows a language
 * button; the script is added when the applicant presses it (and its menu then opened), or at once when the applicant chose
 * another language before (the plugin's saved choice), so a translated portal stays translated.
 */
@Component({
  selector: 'zed-bhashini-menu',
  host: { class: 'bh' },
  imports: [TextPipe],
  template: `
    @if (!loaded()) {
      <button type="button" class="bh-open" [disabled]="loading()" (click)="open()"
              [attr.aria-label]="'Translate this page' | t: 'msme.layout.bhashini.openAria'"
              [attr.title]="'Translate this page' | t: 'msme.layout.bhashini.openAria'">
        <!-- 2026-12-22 (the user: "the icon is not as per the original one"): the plugin's own language icon, white, so the
             button looks the same before and after the plugin loads. -->
        <svg viewBox="0 0 24 24" width="32" height="32" aria-hidden="true"><path d="M14.125 3.735V12H12.91V3.735H11.815V2.67H15.685V3.735H14.125ZM8.47 2.52C9.25 2.52 9.845 2.715 10.255 3.105C10.675 3.495 10.885 3.985 10.885 4.575C10.885 5.005 10.77 5.395 10.54 5.745C10.32 6.085 9.99 6.355 9.55 6.555C9.11 6.755 8.56 6.865 7.9 6.885L7.825 5.835C8.505 5.815 8.985 5.695 9.265 5.475C9.555 5.255 9.7 4.96 9.7 4.59C9.7 4.23 9.58 3.97 9.34 3.81C9.11 3.65 8.84 3.57 8.53 3.57C8.16 3.57 7.825 3.62 7.525 3.72C7.225 3.82 6.905 3.955 6.565 4.125L6.19 3.09C6.45 2.95 6.77 2.82 7.15 2.7C7.54 2.58 7.98 2.52 8.47 2.52ZM11.05 8.73C11.05 9.19 10.945 9.575 10.735 9.885C10.525 10.195 10.24 10.425 9.88 10.575C9.53 10.725 9.13 10.8 8.68 10.8C8.11 10.8 7.58 10.66 7.09 10.38C6.61 10.1 6.15 9.655 5.71 9.045C5.28 8.435 4.855 7.64 4.435 6.66L5.5 6.27C5.79 6.98 6.09 7.595 6.4 8.115C6.72 8.625 7.06 9.02 7.42 9.3C7.78 9.57 8.165 9.705 8.575 9.705C8.955 9.705 9.265 9.62 9.505 9.45C9.745 9.27 9.865 8.985 9.865 8.595C9.865 8.115 9.7 7.7 9.37 7.35C9.04 7 8.64 6.68 8.17 6.39L9.055 6.345L9.7 6.21C9.84 6.33 9.995 6.475 10.165 6.645C10.335 6.815 10.47 6.985 10.57 7.155L10.645 7.44C10.775 7.63 10.875 7.83 10.945 8.04C11.015 8.25 11.05 8.48 11.05 8.73ZM11.29 6.75C11.77 6.75 12.185 6.715 12.535 6.645C12.885 6.565 13.295 6.44 13.765 6.27V7.35C13.335 7.54 12.945 7.665 12.595 7.725C12.255 7.785 11.88 7.815 11.47 7.815C11.32 7.815 11.145 7.805 10.945 7.785C10.745 7.755 10.555 7.725 10.375 7.695C10.205 7.655 10.08 7.62 10 7.59L9.295 6.75L9.385 6.525C9.675 6.595 9.98 6.65 10.3 6.69C10.62 6.73 10.95 6.75 11.29 6.75Z" fill="#ffffff"/><path d="M19.63 22L18.426 18.906H14.464L13.274 22H12L15.906 11.962H17.04L20.932 22H19.63ZM18.048 17.786L16.928 14.762C16.9 14.6873 16.8533 14.552 16.788 14.356C16.7227 14.16 16.6573 13.9593 16.592 13.754C16.536 13.5393 16.4893 13.376 16.452 13.264C16.3773 13.5533 16.298 13.838 16.214 14.118C16.1393 14.3887 16.074 14.6033 16.018 14.762L14.884 17.786H18.048Z" fill="#ffffff"/></svg>
      </button>
    }
    <span #slot class="bh-slot"></span>
  `,
  styles: `
    :host { display: inline-flex; align-items: center; min-width: 40px; min-height: 40px; }
    .bh-slot { display: inline-flex; align-items: center; }
    .bh-open { display: inline-flex; align-items: center; justify-content: center; width: 40px; height: 40px; padding: 0; border: 0;
      border-radius: 6px; background: transparent; cursor: pointer; }
    .bh-open:hover, .bh-open:focus-visible { background: rgba(255, 255, 255, 0.15); }
    .bh-open:disabled { opacity: 0.6; cursor: progress; }
  `,
})
export class BhashiniMenu implements AfterViewInit, OnDestroy {
  private readonly slot = viewChild.required<ElementRef<HTMLElement>>('slot');
  private readonly doc = inject(ElementRef<HTMLElement>).nativeElement.ownerDocument as Document;
  /** The plugin's menu is in the header (our button goes). */
  protected readonly loaded = signal(false);
  protected readonly loading = signal(false);

  ngAfterViewInit(): void {
    const win = this.win();
    if (!win) return;
    if (win.__zedBhashiniHost) {
      this.slot().nativeElement.appendChild(win.__zedBhashiniHost);
      this.loaded.set(true);
      return;
    }
    if (chosenLanguage(win)) this.load(false);
  }

  /** The applicant asked for the menu: load the plugin and open its language list. */
  protected open(): void {
    if (!this.loading() && !this.loaded()) this.load(true);
  }

  private win(): BhashiniWindow | null {
    return this.doc.defaultView as BhashiniWindow | null;
  }

  private load(openMenu: boolean): void {
    const win = this.win();
    if (!win) return;
    this.loading.set(true);
    const host = this.doc.createElement('div');
    host.className = 'bhashini-plugin-container';
    this.slot().nativeElement.appendChild(host);
    win.__zedBhashiniHost = host;

    const script = this.doc.createElement('script');
    script.src = BHASHINI_PLUGIN_SRC;
    script.async = true;
    script.referrerPolicy = 'strict-origin-when-cross-origin';
    // White on the menu strip, as on the ZED website.
    script.setAttribute('language-icon-color', '#ffffff');
    script.setAttribute('data-zed-bhashini', '');
    script.onload = () => {
      this.loading.set(false);
      this.loaded.set(true);
      // The plugin's own button toggles its list.
      if (openMenu) setTimeout(() => (host.querySelector('#bhashini-translation') as HTMLElement | null)?.click());
    };
    script.onerror = () => {
      // Not reachable: the button stays, a later press tries again.
      script.remove();
      host.remove();
      delete win.__zedBhashiniHost;
      this.loading.set(false);
    };
    this.doc.body.appendChild(script);
  }

  ngOnDestroy(): void {
    // Keep the plugin's menu for the next header (it is not built again).
    this.win()?.__zedBhashiniHost?.remove();
  }
}

/** Whether the applicant picked a language other than the page's own earlier (the plugin then translates on load). */
function chosenLanguage(win: Window): boolean {
  try {
    const lang = win.localStorage?.getItem(BHASHINI_LANGUAGE_KEY);
    return !!lang && lang !== 'en';
  } catch {
    return false;
  }
}
