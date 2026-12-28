import { Component, computed, inject } from '@angular/core';
import { PortalLinksService } from '@zed/shared';
import { BrandingService } from '../../branding';
import { PublicLevels, levelLogo } from '../shared/levels';
import { ContentService, ContentTextComponent } from '../../content/content-text';
import { ApnaengeBanner } from './apnaenge-banner';
import { TextPipe } from '../../content/page-text';

/** 2026-11-17 (the design): the bar colour of each level by code. */
const LEVEL_COLOURS: Readonly<Record<string, string>> = { BRONZE: '#b0683a', SILVER: '#9aa3a8', GOLD: '#d4a12a', ZEDX: '#3d8fa6' };

/** The levels of the login hero: the numbered steps (Bronze, Silver, Gold and any other) and ZED-X (Export) apart, coloured. */
export function loginLevels(list: readonly { code: string; name: string }[]) {
  // 2026-11-17 (the user): each level with its certification logo (the Admin's, else the built-in picture).
  // 2026-11-18 (the user): ZED-X reads "ZED-X (Export)" once, also when the Admin's name already says "(Export)".
  const shown = list.map((l) => ({
    ...l,
    color: LEVEL_COLOURS[l.code.toUpperCase()] ?? 'var(--zt-mid2, #2a8a8c)',
    logo: levelLogo(l.code),
    label: l.code.toUpperCase() === 'ZEDX' && !/export/i.test(l.name) ? `${l.name} (Export)` : l.name,
  }));
  return { steps: shown.filter((l) => l.code.toUpperCase() !== 'ZEDX'), export: shown.filter((l) => l.code.toUpperCase() === 'ZEDX') };
}

/**
 * Frame of the MSME login pages (login, forgot password, reset password).
 * 2026-11-17 (the user's design "ZED Login 3a", approved): flat and square. On the left a light hero — the ministry and ZED
 * logos over a rule, who it is for, the title, "Apnaenge ZED!" in a dark band, the benefits of ZED in a 2 × 2 grid and the
 * enabled levels (coloured bars: Bronze, Silver, Gold numbered; ZED-X, Export, apart). On the right "Need help?" over a
 * rule, the page's form, and the page's [mlBottom] content (New to ZED?) in a light band at the foot. A dark footer band
 * across the page. Every text of the hero is the Admin's (Administration → Texts, "MSME: Registration"). On a phone the
 * hero becomes a short band above the form.
 */
@Component({
  selector: 'zed-login-shell',
  imports: [ContentTextComponent, ApnaengeBanner, TextPipe],
  host: { class: 'zed-login d-block' },
  template: `
    <div class="ml-page">
      <div class="ml-cols">
        <aside class="ml-hero" [attr.aria-label]="'About ZED certification' | t: 'public.msmeLogin.hero.aria'">
          <div class="ml-logos">
            @if (links.url('ministry'); as u) {
              <a [href]="u" target="_blank" rel="noopener"><img [src]="brand.logo('login-left', '/Images/header/ministry.png')" [alt]="'Ministry of MSME' | t: 'public.msmeLogin.hero.ministryLogoAlt'" class="ml-ministry" /></a>
            } @else {
              <img [src]="brand.logo('login-left', '/Images/header/ministry.png')" [alt]="'Ministry of MSME' | t: 'public.msmeLogin.hero.ministryLogoAlt'" class="ml-ministry" />
            }
            <img class="ml-zed" [src]="brand.logo('login-right', '/Images/header/zed-logo.png?ui=1')" [alt]="'ZED' | t: 'public.msmeLogin.hero.zedLogoAlt'" />
          </div>
          <div class="ml-hero-body">
            <div class="ml-blk">
            <p class="ml-kicker"><zed-text key="msme.login.hero.kicker" [inline]="true">For manufacturing and service MSMEs</zed-text></p>
            <p class="ml-title"><zed-text key="msme.login.hero.title" [inline]="true">MSME Sustainable (ZED) Certification</zed-text></p>
            <p class="ml-sub"><zed-text key="msme.login.hero.subtitle" [inline]="true">Raise your quality and sustainability, get certified and unlock incentives.</zed-text></p>
            </div>

            <zed-apnaenge-banner />

            <div class="ml-blk">
            <p class="ml-label ml-label-rule"><zed-text key="msme.login.hero.benefitsHeading" [inline]="true">Benefits of ZED</zed-text></p>
            <ul class="ml-benefits">
              @for (i of shownBenefits(); track i) {
                @let b = benefits[i];
                <li>
                  <span class="ml-ic" aria-hidden="true">
                    <svg viewBox="0 0 24 24">
                      @switch (i) {
                        @case (0) { <line x1="19" x2="5" y1="5" y2="19" /><circle cx="6.5" cy="6.5" r="2.5" /><circle cx="17.5" cy="17.5" r="2.5" /> }
                        @case (1) { <rect x="3" y="8" width="18" height="4" rx="1" /><path d="M12 8v13M19 12v7a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2v-7M7.5 8a2.5 2.5 0 0 1 0-5A4.8 8 0 0 1 12 8a4.8 8 0 0 1 4.5-5 2.5 2.5 0 0 1 0 5" /> }
                        @case (2) { <path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75" /><circle cx="9" cy="7" r="4" /> }
                        @default { <path d="M3 22h18M6 18v-7M10 18v-7M14 18v-7M18 18v-7" /><polygon points="12 2 20 7 4 7" /> }
                      }
                    </svg>
                  </span>
                  <span>
                    <strong><zed-text [key]="'msme.login.hero.benefit' + (i + 1) + '.title'" [inline]="true">{{ b.title }}</zed-text></strong>
                    <small><zed-text [key]="'msme.login.hero.benefit' + (i + 1) + '.text'" [inline]="true">{{ b.text }}</zed-text></small>
                  </span>
                </li>
              }
            </ul>
            </div>

            <div class="ml-blk">
            <p class="ml-label"><zed-text key="msme.login.hero.levelsHeading" [inline]="true">Certification levels</zed-text></p>
            <div class="ml-levels">
              @if (levels().steps.length) {
                <ul class="ml-lv-box" [style.--lv-n]="levels().steps.length">
                  @for (l of levels().steps; track l.name) {
                    <li class="ml-level"><span class="ml-lv-name"><img [src]="l.logo" alt="" />{{ l.name }}</span></li>
                  }
                </ul>
              }
              @for (l of levels().export; track l.name) {
                <ul class="ml-lv-box ml-lv-x">
                  <li class="ml-level"><span class="ml-lv-name"><img [src]="l.logo" alt="" />{{ l.label }}</span></li>
                </ul>
              }
            </div>
            </div>
          </div>
        </aside>
        <main class="ml-side">
          <div class="ml-side-top">
            @if (links.url('contact'); as c) {
              <a class="ml-help" [href]="c" target="_blank" rel="noopener">
                <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="10" /><path d="M9.09 9a3 3 0 0 1 5.83 1c0 2-3 3-3 3M12 17h.01" /></svg>
                {{ 'Need help?' | t: 'public.msmeLogin.helpLink' }}
              </a>
            }
          </div>
          <section class="ml-card">
            <ng-content />
          </section>
          <ng-content select="[mlBottom]" />
        </main>
      </div>
      <footer class="ml-footer">
        <small>{{ '© {year} Ministry of MSME, Government of India' | t: 'public.msmeLogin.footer.copyrightText' : { year } }}</small>
      </footer>
    </div>
  `,
  styleUrl: './login-frame.scss',
})
export class LoginShell {
  /** Links to pages outside the portal, as the Admin set them (Admin → Links). */
  protected readonly links = inject(PortalLinksService);
  /** 2026-11-15: the Admin's logos (Branding); today's files when none is saved. */
  protected readonly brand = inject(BrandingService);
  protected readonly year = new Date().getFullYear();
  /** 2026-11-16 (approved option A; 2026-11-17 the design's wording): the defaults until the Admin changes them (Administration → Texts, "MSME: Registration"). */
  protected readonly benefits = [
    { title: 'Up to 80% subsidy', text: 'On certification cost: micro 80%, small 60%, medium 50%' },
    { title: 'Joining reward', text: 'Once, within 1 year of registration' },
    { title: 'Handholding', text: 'Expert support to reach the next level' },
    { title: 'Incentives', text: 'Technology upgradation, state and bank benefits' },
  ];
  private readonly content = inject(ContentService);
  /**
   * 2026-12-24 (Admin audit): the benefits by number, without those whose title is not shown (Texts). The joining reward stands only
   * once the server says it is on (Admin → Fees): it was offered here while switched off.
   */
  protected readonly shownBenefits = computed(() => this.benefits.map((_, i) => i).filter((i) => {
    const title = this.content.text(`msme.login.hero.benefit${i + 1}.title`);
    return i === 1 ? title?.enabled === true : title?.enabled !== false;
  }));
  /**
   * The enabled levels as the Admin named them (Certification Levels; built-in until they arrive), coloured as the design:
   * the numbered steps (Bronze, Silver, Gold and any other) and ZED-X (Export) apart.
   */
  private readonly publicLevels = inject(PublicLevels);
  protected readonly levels = computed(() => {
    const all = this.publicLevels.levels() ?? [];
    const list = all.length
      ? all.map((l) => ({ code: l.code, name: l.name }))
      : [['Bronze', 'Bronze'], ['Silver', 'Silver'], ['Gold', 'Gold'], ['ZEDX', 'ZED-X']].map(([code, name]) => ({ code, name }));
    return loginLevels(list);
  });
}
