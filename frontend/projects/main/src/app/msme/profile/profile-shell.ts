import { Component, computed, input, output } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { TextPipe, t } from '../../content/page-text';

/** The sections of the applicant's profile: four on the profile page, two pages of their own. */
export type ProfileSection = 'enterprise' | 'contact' | 'units' | 'activity' | 'security' | 'history';

/** The sections shown on the profile page itself (the menu scrolls to them). */
export const PROFILE_PAGE_SECTIONS: readonly ProfileSection[] = ['enterprise', 'contact', 'units', 'activity'];

interface MenuItem {
  id: ProfileSection;
  label: string;
  note: string;
  /** A page of its own (Change password, Edit history). */
  link?: string;
}

/**
 * 2026-11-17 (the user's approved design "Enterprise profile"): the profile's left section menu, which replaces one long
 * scroll, with the page's content on its right. Used by the profile (`here`: the menu scrolls to its sections), Change
 * password ("Account & security") and Edit history, which keep their own routes. Below 992px the menu is a row of tabs
 * above the content. 2026-11-18 (the user's applicant designs): the design's sizes (280px menu, 46px rows, 13.5px labels and
 * 11.5px hints) and, under the menu, what the page puts in `[ps-aside]` (the profile's completeness card).
 */
@Component({
  selector: 'zed-profile-shell',
  imports: [RouterLink, TextPipe, NgTemplateOutlet],
  host: { class: 'd-block' },
  template: `
    <div class="ps">
      <div class="ps-side">
        <nav class="ps-nav" [attr.aria-label]="'Profile sections' | t: 'msme.profile.menu.aria'">
          <ul>
            @for (i of items(); track i.id) {
              <li>
                @if (i.link) {
                  <a [routerLink]="i.link" [class.on]="active() === i.id" [attr.aria-current]="active() === i.id ? 'page' : null">
                    <ng-container *ngTemplateOutlet="lbl; context: { $implicit: i }" />@if (i.note) { <small>{{ i.note }}</small> }
                  </a>
                } @else if (here()) {
                  <button type="button" [class.on]="active() === i.id" [attr.aria-current]="active() === i.id ? 'true' : null" (click)="pick.emit(i.id)">
                    <ng-container *ngTemplateOutlet="lbl; context: { $implicit: i }" />@if (i.note) { <small>{{ i.note }}</small> }
                  </button>
                } @else {
                  <a routerLink="/msme/profile" [fragment]="i.id"><ng-container *ngTemplateOutlet="lbl; context: { $implicit: i }" />@if (i.note) { <small>{{ i.note }}</small> }</a>
                }
              </li>
            }
          </ul>
        </nav>
        <ng-content select="[ps-aside]" />
      </div>
      <div class="ps-main"><ng-content /></div>
    </div>
    <!-- 2026-12-14 (the user approved the profile redesign): each section with its coloured icon. -->
    <ng-template #lbl let-i>
      <span class="ps-l"><span class="ps-ic" [attr.data-id]="i.id" aria-hidden="true"><svg viewBox="0 0 24 24">
                  @switch (i.id) {
                    @case ('enterprise') { <path d="M3 21h18M5 21V8l7-5 7 5v13M9 21v-6h6v6" /> }
                    @case ('contact') { <path d="M3 6h18v12H3zM3 7l9 6 9-6" /> }
                    @case ('units') { <path d="M12 21s-7-6.2-7-11.5a7 7 0 0 1 14 0C19 14.8 12 21 12 21z" /><circle cx="12" cy="9.5" r="2.5" /> }
                    @case ('activity') { <path d="M3 21V9l6 4V9l6 4V5h6v16z" /> }
                    @case ('security') { <path d="M6 11h12v9H6zM8 11V8a4 4 0 0 1 8 0v3" /> }
                    @default { <circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /> }
                  }
                </svg></span><span>{{ i.label }}</span></span>
    </ng-template>
  `,
  styles: `
    .ps { display: grid; grid-template-columns: 280px minmax(0, 1fr); gap: 20px; align-items: start; }
    .ps-side { position: sticky; top: 12px; display: flex; flex-direction: column; gap: 20px; min-width: 0; }
    .ps-nav { background: #fff; border: 1px solid #dde7e8; border-radius: 14px; padding: 12px 8px 6px; box-shadow: 0 3px 10px rgba(23, 63, 68, .06); }
    .ps-nav ul { list-style: none; margin: 0; padding: 0; }
    .ps-nav li { margin-bottom: 6px; }
    .ps-nav a, .ps-nav button { display: flex; align-items: center; justify-content: space-between; gap: 10px; width: 100%; height: 40px; padding: 0 12px 0 16px;
      border: 0; border-left: 4px solid transparent; border-radius: 8px; background: none; color: var(--zt-ink); font-size: 13.5px;
      font-weight: 500; text-align: left; text-decoration: none; }
    .ps-nav a:hover, .ps-nav button:hover { background: #f1f7f6; }
    .ps-nav .on { background: var(--zt-tint); border-left-color: var(--zt-dark, #24666b); color: var(--zt-dark, #24666b); font-weight: 700; }
    .ps-nav small { color: #6f8487; font-size: 11.5px; font-weight: 500; white-space: nowrap; }
    .ps-nav a, .ps-nav button { height: 48px; }
    .ps-l { display: inline-flex; align-items: center; gap: 10px; min-width: 0; }
    .ps-ic { flex: none; width: 30px; height: 30px; border-radius: 9px; display: grid; place-items: center; background: var(--zt-dark); color: #fff; }
    .ps-ic[data-id='contact'] { background: #2f6fb0; }
    .ps-ic[data-id='units'], .ps-ic[data-id='activity'] { background: #c08a2b; }
    .ps-ic[data-id='security'] { background: #7a56b8; }
    .ps-ic[data-id='history'] { background: #b8455a; }
    .ps-ic svg { width: 16px; height: 16px; fill: none; stroke: currentColor; stroke-width: 1.9; stroke-linecap: round; stroke-linejoin: round; }
    .ps-main { min-width: 0; display: flex; flex-direction: column; gap: 20px; }
    @media (max-width: 991.98px) {
      .ps { grid-template-columns: minmax(0, 1fr); gap: 14px; }
      .ps-side { position: static; gap: 14px; }
      .ps-nav { padding: 6px; }
      .ps-nav li { margin-bottom: 0; }
      .ps-nav ul { display: flex; gap: 4px; overflow-x: auto; }
      .ps-nav li { flex: none; }
      .ps-nav a, .ps-nav button { height: auto; padding: 8px 12px; border-left: 0; border-bottom: 3px solid transparent; white-space: nowrap; }
      .ps-nav .on { border-bottom-color: var(--zt-dark, #1f5c61); }
      .ps-nav small { display: none; }
    }
  `,
})
export class ProfileShell {
  /** The section shown (highlighted in the menu). */
  readonly active = input<ProfileSection>('enterprise');
  /** On the profile page: the menu's first four entries are buttons that emit `pick`; elsewhere links to the profile. */
  readonly here = input(false);
  /** The number of units (plants), when known. */
  readonly units = input<number | null>(null);
  /** The number of recorded changes, when known. */
  readonly changes = input<number | null>(null);
  readonly pick = output<ProfileSection>();

  protected readonly items = computed<MenuItem[]>(() => {
    const u = this.units();
    const c = this.changes();
    return [
      { id: 'enterprise', label: t('msme.profile.menu.enterpriseLabel', 'Enterprise'), note: t('msme.profile.menu.enterpriseNote', 'From Udyam') },
      { id: 'contact', label: t('msme.profile.menu.contactLabel', 'Contact'), note: t('msme.profile.menu.contactNote', 'E-mail & mobile') },
      { id: 'units', label: t('msme.profile.menu.unitsLabel', 'Units / plants'),
        note: !u ? '' : u === 1 ? t('msme.profile.menu.unitNote', '{count} unit', { count: u }) : t('msme.profile.menu.unitsNote', '{count} units', { count: u }) },
      { id: 'activity', label: t('msme.profile.menu.activityLabel', 'Unit activity (NIC)'), note: '' },
      { id: 'security', label: t('msme.profile.menu.securityLabel', 'Account & security'), note: t('msme.profile.menu.securityNote', 'Password'), link: '/msme/change-password' },
      { id: 'history', label: t('msme.profile.menu.historyLabel', 'Edit history'),
        note: c === null ? '' : c === 1 ? t('msme.profile.menu.changeNote', '{count} change', { count: c }) : t('msme.profile.menu.changesNote', '{count} changes', { count: c }), link: '/msme/edit-history' },
    ];
  });
}
