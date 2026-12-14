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
    /* 2026-12-15 (the user: "Put some dark color in the section"): a white bar, the open tab dark teal (the milestone page's tabs). */
    .ut { display: flex; flex-wrap: wrap; gap: 6px; margin: -8px 0 18px; padding: 6px; border-radius: 14px; background: #fff;
      box-shadow: 0 2px 10px rgba(23, 55, 59, .06); }
    .ut-tab { padding: 9px 18px; border-radius: 10px; color: #17373b; font-size: 13.5px; font-weight: 600; text-decoration: none; }
    .ut-tab:hover { background: #e3f0f1; color: #17373b; }
    .ut-tab.active { background: #1f5c61; color: #fff; font-weight: 700; }
  `,
})
export class UsersTabs {
  protected readonly tabs = computed(() => {
    const surveillance = PORTAL_SYSTEM === 'surveillance';
    const consultancy = PORTAL_SYSTEM === 'consultancy';
    return [
      // 2026-12-15: the Consultancy portal's own addresses (users.routes.ts consultancyPaths), so the open tab is marked.
      { label: PORTAL_LABELS.agencies, link: surveillance ? '/staff/users/surveillance-agencies' : consultancy ? '/staff/users/consultant-organisations' : '/staff/users/agencies' },
      { label: PORTAL_LABELS.assessors, link: surveillance ? '/staff/users/surveillance-assessors' : consultancy ? '/staff/users/consultants' : '/staff/users/assessors' },
      { label: t('staff.usersTabs.tree', 'Organisation tree'), link: '/staff/users/organisation-tree' },
    ];
  });
}

