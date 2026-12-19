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
        <svg viewBox="0 0 24 24" width="26" height="26" aria-hidden="true"><path fill="#ffffff" d="M12.87 15.07l-2.54-2.51.03-.03A17.52 17.52 0 0 0 14.07 6H17V4h-7V2H8v2H1v1.99h11.17C11.5 7.92 10.44 9.75 9 11.35 8.07 10.32 7.3 9.19 6.69 8h-2c.73 1.63 1.73 3.17 2.98 4.56l-5.09 5.02L4 19l5-5 3.11 3.11.76-2.04zM18.5 10h-2L12 22h2l1.12-3h4.75L21 22h2l-4.5-12zm-2.62 7l1.62-4.33L19.12 17h-3.24z" /></svg>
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
