import { Component, Provider, computed, inject, input } from '@angular/core';
import { AuthService, CurrentUser } from '@zed/shared';
import { AdminPortalService, PortalSwitchComponent, PortalSwitchExtra, dashboardPortals, isDashboardAdmin } from './admin-portal';
import { INCENTIVES_DASHBOARD_ROUTE, STAFF_SYSTEM } from './staff-menu';
import { t } from '../content/page-text';

/** The portals' names on a Dashboard Admin's switch. */
export const DASHBOARD_PORTAL_LABELS: { readonly main: string; readonly consultancy: string; readonly surveillance: string; readonly incentives: string } = {
  get main() { return t('staff.portalSwitch.dashboard.mainLabel', 'ZED Certification'); },
  get consultancy() { return t('staff.portalSwitch.dashboard.consultancyLabel', 'Handholding'); },
  get surveillance() { return t('staff.portalSwitch.dashboard.surveillanceLabel', 'Surveillance'); },
  get incentives() { return t('staff.portalSwitch.dashboard.incentivesLabel', 'Incentives'); },
};

/** The dashboard tabs (Zed.Core DashboardScreens) and the Incentives dashboard's screen key. */
export const DASHBOARD_TAB_SCREENS: readonly string[] = ['dash-registered', 'dash-certified'];
export const INCENTIVES_DASHBOARD_SCREEN = 'incentives-dashboard';

/** A Dashboard Admin given the Incentives dashboard (main only; no list = every screen). */
export function hasIncentivesDashboard(user: CurrentUser | null | undefined): boolean {
  return isDashboardAdmin(user) && (!user!.screens || user!.screens.includes(`main:${INCENTIVES_DASHBOARD_SCREEN}`));
}

/**
 * One Dashboard Admin (2026-11-07): the portal switch on its screens (dashboard, registered MSMEs, reports, ...), listing the
 * portals where the Admin ticked the screen. Nothing for other users or with a single main portal.
 */
@Component({
  selector: 'zed-dashboard-portal-switch',
  imports: [PortalSwitchComponent],
  template: `
    @if (shown()) {
      <zed-portal-switch [portals]="portals()" [labels]="labels" [extra]="extra()" />
    }
  `,
})
export class DashboardPortalSwitchComponent {
  private readonly user = inject(AuthService).currentUser;
  /** The screen keys of the page (Zed.Core DashboardScreens). */
  readonly screens = input.required<readonly string[]>();
  /**
   * 2026-12-09 (the user: "Incentive dashboard is missing"): the page offers the Incentives dashboard as one more choice (the
   * dashboard and the Incentives dashboard itself), when the Admin ticked it; `incentivesOn`: this is the Incentives dashboard.
   */
  readonly incentives = input(false);
  readonly incentivesOn = input(false);
  protected readonly labels = DASHBOARD_PORTAL_LABELS;
  protected readonly portals = computed(() => dashboardPortals(this.user(), this.screens()));
  protected readonly extra = computed<PortalSwitchExtra | null>(() =>
    this.incentives() && hasIncentivesDashboard(this.user())
      ? { label: this.labels.incentives, route: INCENTIVES_DASHBOARD_ROUTE, on: this.incentivesOn(), back: '/staff/dashboard' }
      : null,
  );
  protected readonly shown = computed(() => {
    const p = this.portals();
    return isDashboardAdmin(this.user()) && (p.length > 1 || (p.length === 1 && (p[0] !== 'main' || !!this.extra())));
  });
}

/**
 * For a page whose layout differs per portal (STAFF_SYSTEM): a Dashboard Admin on main gets the layout of the portal it
 * chose on the page; everybody else the build's.
 */
export function dashboardSystemProvider(screens: readonly string[]): Provider {
  return {
    provide: STAFF_SYSTEM,
    useFactory: () => {
      const build = inject(STAFF_SYSTEM, { skipSelf: true });
      const user = inject(AuthService).currentUser();
      return isDashboardAdmin(user) ? inject(AdminPortalService).effective(dashboardPortals(user, screens)) : build;
    },
  };
}
