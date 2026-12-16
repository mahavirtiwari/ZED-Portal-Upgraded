import { Component, computed, input } from '@angular/core';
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
           ariaCurrentWhenActive="page">{{ tab.label }}@if (tab.count !== null) { <b class="ut-n">{{ tab.count }}</b> }</a>
      }
      @if (counts(); as c) { <span class="ut-open" data-open-count>{{ 'Open cases of the organisations' | t: 'staff.orgTree.openCases' }} <b class="ut-n warn">{{ c.open }}</b></span> }
    </nav>
  `,
  styles: `
    /* 2026-12-15 (the user: "Put some dark color in the section"): a white bar, the open tab dark teal (the milestone page's tabs). */
    .ut { display: flex; flex-wrap: wrap; gap: 6px; margin: -8px 0 18px; padding: 6px; border-radius: 14px; background: #fff;
      box-shadow: 0 2px 10px rgba(23, 55, 59, .06); }
    .ut-tab { padding: 9px 18px; border-radius: 10px; color: var(--zt-ink); font-size: 13.5px; font-weight: 600; text-decoration: none; }
    .ut-tab:hover { background: var(--zt-tint); color: var(--zt-ink); }
    .ut-tab.active { background: var(--zt-dark); color: #fff; font-weight: 700; }
    .ut { align-items: center; }
    .ut-n { display: inline-block; min-width: 24px; margin-left: 6px; padding: 1px 8px; border-radius: 999px; background: var(--zt-tint); color: var(--zt-dark); font-size: 12px;
      font-weight: 800; text-align: center; }
    .ut-tab.active .ut-n { background: rgba(255, 255, 255, .2); color: #fff; }
    .ut-n.warn { background: #fdf1d8; color: #8a5a00; }
    .ut-open { margin-left: auto; padding: 0 10px; color: #3d5559; font-size: 13.5px; font-weight: 600; }
  `,
})
export class UsersTabs {
  /** 2026-12-15: the Organisation tree's counts, shown in the tabs (organisations, people, open cases). */
  readonly counts = input<{ organisations: number; people: number; open: number } | null>(null);

  protected readonly tabs = computed(() => {
    const surveillance = PORTAL_SYSTEM === 'surveillance';
    const consultancy = PORTAL_SYSTEM === 'consultancy';
    return [
      // 2026-12-15: the Consultancy portal's own addresses (users.routes.ts consultancyPaths), so the open tab is marked.
      { count: this.counts()?.organisations ?? null, label: PORTAL_LABELS.agencies, link: surveillance ? '/staff/users/surveillance-agencies' : consultancy ? '/staff/users/consultant-organisations' : '/staff/users/agencies' },
      { count: this.counts()?.people ?? null, label: PORTAL_LABELS.assessors, link: surveillance ? '/staff/users/surveillance-assessors' : consultancy ? '/staff/users/consultants' : '/staff/users/assessors' },
      { count: null, label: t('staff.usersTabs.tree', 'Organisation tree'), link: '/staff/users/organisation-tree' },
    ];
  });
}

