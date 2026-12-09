import { vi } from 'vitest';
import { Component, input } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { AdminPortalService } from './admin-portal';
import { DashboardPortalSwitchComponent, hasIncentivesDashboard } from './dashboard-portal-switch';

@Component({
  imports: [DashboardPortalSwitchComponent],
  template: `<zed-dashboard-portal-switch [screens]="['dash-registered', 'dash-certified']" [incentives]="true" [incentivesOn]="on()" />`,
})
class Host {
  readonly on = input(false);
}

/** 2026-12-09 (the user: "Incentive dashboard is missing"): the Dashboard Admin's "Incentives" choice. */
describe('DashboardPortalSwitchComponent: Incentives', () => {
  function render(screens: string[] | null, on = false) {
    sessionStorage.clear();
    TestBed.configureTestingModule({ imports: [Host], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    TestBed.inject(AuthService).setUser({ userId: 'DASH1', userName: 'Dashboard', roleId: 10, role: 'SuperAdmin', subRoles: [], screens });
    const router = TestBed.inject(Router);
    const go = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const fixture = TestBed.createComponent(Host);
    fixture.componentRef.setInput('on', on);
    fixture.detectChanges();
    const tabs = [...(fixture.nativeElement as HTMLElement).querySelectorAll('.ps-tab')] as HTMLButtonElement[];
    return { fixture, tabs, go };
  }

  it('offers Incentives after the portals when ticked and opens the Incentives dashboard', () => {
    const { tabs, go } = render(['main:dash-registered', 'consultancy:dash-certified', 'main:incentives-dashboard']);
    expect(tabs.map((t) => t.textContent!.trim())).toEqual(['ZED Certification', 'Handholding', 'Incentives']);
    expect(tabs[0].getAttribute('aria-pressed')).toBe('true');
    expect(tabs[2].getAttribute('aria-pressed')).toBe('false');
    tabs[2].click();
    expect(go).toHaveBeenCalledWith('/staff/incentives/dashboard');
  });

  it('shows the switch with the main portal alone when Incentives is ticked, and no Incentives without the tick', () => {
    expect(render(['main:dash-registered', 'main:incentives-dashboard']).tabs.map((t) => t.textContent!.trim())).toEqual(['ZED Certification', 'Incentives']);
    TestBed.resetTestingModule();
    expect(render(['main:dash-registered']).tabs.length).toBe(0);
    TestBed.resetTestingModule();
    expect(render(['main:dash-registered', 'surveillance:dash-registered']).tabs.map((t) => t.textContent!.trim())).toEqual(['ZED Certification', 'Surveillance']);
  });

  it('on the Incentives dashboard, Incentives is chosen and a portal goes back to the dashboard on that portal', async () => {
    const { tabs, go } = render(null, true);
    expect(tabs.map((t) => t.textContent!.trim())).toEqual(['ZED Certification', 'Handholding', 'Surveillance', 'Incentives']);
    expect(tabs[3].getAttribute('aria-pressed')).toBe('true');
    expect(tabs.slice(0, 3).every((t) => t.getAttribute('aria-pressed') === 'false')).toBe(true);
    tabs[1].click();
    await Promise.resolve();
    expect(TestBed.inject(AdminPortalService).current()).toBe('consultancy');
    expect(go).toHaveBeenCalledWith('/staff/dashboard');
  });

  it('is a Dashboard Admin tick (no list = every screen)', () => {
    expect(hasIncentivesDashboard({ userId: 'D', userName: 'D', roleId: 10, role: 'SuperAdmin', screens: null })).toBe(true);
    expect(hasIncentivesDashboard({ userId: 'D', userName: 'D', roleId: 10, role: 'SuperAdmin', screens: ['main:reports'] })).toBe(false);
    expect(hasIncentivesDashboard({ userId: 'M', userName: 'M', roleId: 7, role: 'MasterAdmin', screens: null })).toBe(false);
  });
});
