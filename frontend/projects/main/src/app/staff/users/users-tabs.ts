import { Component, computed } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { TextPipe, t } from '../../content/page-text';
import { PORTAL_LABELS } from '../../portal-labels';
import { PORTAL_SYSTEM } from '../../portal-system';

/**
 * 2026-12-05 (people / organisation linkage): the tab strip over the Master Admin's Users pages: the organisations list, the
 * people list and the Organisation tree (organisation → its people, with counts). Surveillance uses its own list pages.
 */
@Component({
  selector: 'zed-users-tabs',
  imports: [RouterLink, RouterLinkActive, TextPipe],
  template: `
    <nav class="ut" [attr.aria-label]="'User lists' | t: 'staff.usersTabs.aria'">
      @for (tab of tabs(); track tab.link) {
        <a class="ut-tab" [routerLink]="tab.link" routerLinkActive="active" [routerLinkActiveOptions]="{ exact: true }"
           ariaCurrentWhenActive="page">{{ tab.label }}</a>
      }
    </nav>
  `,
  styles: `
    .ut { display: flex; flex-wrap: wrap; gap: 4px; margin: -8px 0 18px; border-bottom: 1px solid #d7e3e4; }
    .ut-tab { padding: 9px 16px; margin-bottom: -1px; border: 1px solid transparent; border-radius: 8px 8px 0 0; color: #3d5559;
      font-size: 13px; font-weight: 600; text-decoration: none; }
    .ut-tab:hover { color: #17373b; background: #f1f6f6; }
    .ut-tab.active { border-color: #d7e3e4; border-bottom-color: #fff; background: #fff; color: #1f6f78; }
  `,
})
export class UsersTabs {
  protected readonly tabs = computed(() => {
    const surveillance = PORTAL_SYSTEM === 'surveillance';
    return [
      { label: PORTAL_LABELS.agencies, link: surveillance ? '/staff/users/surveillance-agencies' : '/staff/users/agencies' },
      { label: PORTAL_LABELS.assessors, link: surveillance ? '/staff/users/surveillance-assessors' : '/staff/users/assessors' },
      { label: t('staff.usersTabs.tree', 'Organisation tree'), link: '/staff/users/organisation-tree' },
    ];
  });
}

