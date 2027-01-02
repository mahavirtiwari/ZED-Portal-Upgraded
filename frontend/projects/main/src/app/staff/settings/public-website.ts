import { NgComponentOutlet } from '@angular/common';
import { Component, Type, signal } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { CertifiedListSettings } from './certified-list-settings';
import { IncentivesGivenSettings } from './incentives-given-settings';
import { PublicCountersSettings } from './public-counters-settings';

/** One public page's settings: a component with its own On/Off, switches and Save. */
export interface PublicWebsiteTab { key: string; label: () => string; component: Type<unknown> }

/** The tabs, in order. */
export const PUBLIC_WEBSITE_TABS: PublicWebsiteTab[] = [
  { key: 'counters', label: () => t('staff.publicWebsite.tab.counters', 'Counters'), component: PublicCountersSettings },
  { key: 'incentives', label: () => t('staff.publicWebsite.tab.incentives', 'Incentives given'), component: IncentivesGivenSettings },
  { key: 'certified', label: () => t('staff.publicWebsite.tab.certified', 'Certified units list'), component: CertifiedListSettings },
];

/**
 * 2027-01-02 (rule 108): Admin → Content & Messages → Public website: what people can see without login. One page for the public pages of the
 * ZED website, a tab each ({@link PUBLIC_WEBSITE_TABS}); the tab bar shows from the second one on. Every tab stays alive while another is
 * open, so changes not saved yet are kept.
 */
@Component({
  selector: 'zed-staff-public-website',
  imports: [TextPipe, NgComponentOutlet],
  template: `
    <h3 class="registration-title">{{ 'Public website' | t: 'staff.publicWebsite.title' }}</h3>
    <p class="page-sub">{{ 'Choose what people can see without login. Nothing here changes the ZED website.' | t: 'staff.publicWebsite.sub' }}</p>
    @if (tabs.length > 1) {
      <div class="pw-tabs" role="tablist">
        @for (x of tabs; track x.key) {
          <button type="button" role="tab" class="pw-tab" [id]="'pw-tab-' + x.key" [attr.aria-controls]="'pw-' + x.key" [class.active]="tab() === x.key" [attr.aria-selected]="tab() === x.key" (click)="tab.set(x.key)">{{ x.label() }}</button>
        }
      </div>
    }
    @for (x of tabs; track x.key) {
      <div [id]="'pw-' + x.key" [attr.role]="tabs.length > 1 ? 'tabpanel' : null" [attr.aria-labelledby]="tabs.length > 1 ? 'pw-tab-' + x.key : null" [hidden]="tab() !== x.key"><ng-container [ngComponentOutlet]="x.component" /></div>
    }
  `,
  styles: `
    .pw-tabs { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 12px; }
    .pw-tab { padding: 7px 18px; border: 1px solid var(--zt-soft, #d9eef0); border-radius: 6px; background: var(--zt-soft, #d9eef0); color: var(--zt-ink, #174a4e); font-size: 14px; font-weight: 600; }
    .pw-tab:hover { background: var(--zt-soft-2, #c5e5e8); }
    .pw-tab.active { background: var(--zt-dark, #23656b); border-color: var(--zt-dark, #23656b); color: #fff; }
  `,
})
export class PublicWebsitePage {
  protected readonly tabs = PUBLIC_WEBSITE_TABS;
  protected readonly tab = signal(PUBLIC_WEBSITE_TABS[0].key);
}
