import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService, PORTAL_LINK_DEFAULTS, PortalLinkKey, PortalLinksService } from '@zed/shared';
import { ATTENTION_API } from './attention';
import { StaffLayout, closeButtonOf, escapeIsForDropDown, topDialog } from './staff-layout';

/** jsdom has no ResizeObserver (the menu row measures its entries on resize). */
class NoResizeObserver {
  observe(): void {}
  disconnect(): void {}
}

describe('StaffLayout (2026-11-18 designs)', () => {
  beforeAll(() => {
    (globalThis as { ResizeObserver?: unknown }).ResizeObserver ??= NoResizeObserver;
  });

  type SignedIn = { userId: string; userName: string; roleId: number; role: string; subRoles?: string[] };
  const MASTER_ADMIN: SignedIn = { userId: 'ZEDV4MA01', userName: 'MASTER ADMIN', roleId: 7, role: 'MasterAdmin' };

  async function render(links: Partial<Record<PortalLinkKey, string | null>> = {}, user: SignedIn = MASTER_ADMIN) {
    TestBed.configureTestingModule({
      imports: [StaffLayout],
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: PortalLinksService, useValue: { url: (k: PortalLinkKey) => (k in links ? links[k]! : PORTAL_LINK_DEFAULTS[k]) } },
      ],
    });
    TestBed.inject(AuthService).setUser({ subRoles: [], ...user });
    const fixture = TestBed.createComponent(StaffLayout);
    fixture.detectChanges();
    const http = TestBed.inject(HttpTestingController);
    for (const r of http.match(() => true)) r.flush(r.request.url === ATTENTION_API ? { total: 4, items: [] } : { legacyPortalUrl: '' });
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows the user with the role, the search box and the bell with its count', async () => {
    const el = await render();
    expect(el.querySelector('.user-menu .avatar')!.textContent!.trim()).toBe('M');
    expect(el.querySelector('.user-menu .who b')!.textContent!.trim()).toBe('MASTER ADMIN');
    // 2026-12-02: the user ID beside the role.
    expect(el.querySelector('.user-menu .who small')!.textContent!.replace(/\s+/g, ' ').trim()).toBe('Master Admin · ZEDV4MA01');
    expect(el.querySelector('.nav-tools zed-zed-id-search .zs-key')!.textContent!.trim()).toBe('Ctrl K');
    expect(el.querySelector('.nav-tools zed-attention-bell [data-total]')!.textContent!.trim()).toBe('4');
    // The menu starts with the login's home, named "Dashboard" when that is the dashboard (2026-11-27); no "|" separators.
    const first = el.querySelector('#staff-menu .nav > li:first-child a') as HTMLAnchorElement;
    expect(first.textContent!.trim()).toBe('Dashboard');
    expect(first.getAttribute('href')).toBe('/staff/dashboard');
    expect(el.querySelector('#staff-menu')!.textContent).not.toContain('|');
  });

  // 2026-12-02 (the user, assessor login: "please show there profile which assessor ID"): the account menu's header.
  // 2026-12-16 (the user: "remove the highlighted part"): no role / sub-role and no agency lines in the menu.
  it('heads the account menu with the name and user ID only, then My profile', async () => {
    const el = await render({}, { userId: 'ZEDBA3653', userName: 'Asha Rao', roleId: 3, role: 'DesktopAssessor', subRoles: ['DesktopVerification'] });
    (el.querySelector('.user-menu > button') as HTMLButtonElement).click();
    TestBed.inject(HttpTestingController).expectNone('/api/staff/profile/me');
    TestBed.tick();
    const head = el.querySelector('[data-user-head]')!;
    const text = head.textContent!.replace(/\s+/g, ' ');
    expect(head.querySelector('.um-name')!.textContent!.trim()).toBe('Asha Rao');
    expect(head.querySelector('[data-user-id]')!.textContent!.trim()).toBe('ZEDBA3653');
    expect(text).not.toContain('Desktop verification');
    expect(head.querySelector('[data-user-org]')).toBeNull();
    const links = [...el.querySelectorAll('.user-menu .dropdown-item')].map((a) => a.textContent!.trim());
    expect(links).toEqual(['My profile', 'Change Password', 'Logout']);
    expect(el.querySelector('.user-menu a[href="/staff/profile"]')).not.toBeNull();
    expect(el.querySelector('[data-chip-id]')!.textContent!.trim()).toBe('ZEDBA3653');
  });

  it('reads no profile for the menu of a login without an organisation', async () => {
    const el = await render();
    (el.querySelector('.user-menu > button') as HTMLButtonElement).click();
    TestBed.inject(HttpTestingController).expectNone('/api/staff/profile/me');
    expect(el.querySelector('[data-user-id]')!.textContent!.trim()).toBe('ZEDV4MA01');
    expect(el.querySelector('[data-user-org]')).toBeNull();
  });

  // 2026-11-27 (UI review): a login whose home is the card home (the MSME DFO on main) keeps "Home".
  it('names the first entry Home when the login has no dashboard', async () => {
    const el = await render({}, { userId: 'DFO1', userName: 'DFO', roleId: 6, role: 'StateCoordinator', subRoles: [] });
    const first = el.querySelector('#staff-menu .nav > li:first-child a') as HTMLAnchorElement;
    expect(first.textContent!.trim()).toBe('Home');
    expect(first.getAttribute('href')).toBe('/staff');
  });

  // 2026-11-25: the Incentives Master Admin's home is its Dashboard entry; "Home" opened the same page beside it.
  it('has no Home link for the Incentives Master Admin', async () => {
    const el = await render({}, { userId: 'INC1', userName: 'Incentive Desk', roleId: 7, role: 'MasterAdmin', subRoles: ['IncentivesOnly'] });
    const first = el.querySelector('#staff-menu .nav > li:first-child')!.textContent!.trim();
    expect(first).toBe('Dashboard');
    expect(el.querySelector('#staff-menu .nav')!.textContent).not.toContain('Home');
  });

  // 2026-12-08 (approved Admin menu regroup): the Admin's Dashboard is in its Dashboards drop-down; "All settings" is a search box.
  it('gives the Admin six drop-downs, no separate home link, and the Find a screen box', async () => {
    const el = await render({}, { userId: 'ZEDV4AD01', userName: 'ADMIN', roleId: 1, role: 'Admin' });
    const tops = [...el.querySelectorAll('#staff-menu .nav > li.dropdown:not(.user-menu):not(.more) > button')].map((b) => b.textContent!.trim());
    expect(tops).toEqual(['Dashboards', 'Assessment', 'Fees & Finance', 'Incentives & TU', 'Content & Messages', 'Users & System']);
    expect(el.querySelector('#staff-menu .nav > li:first-child button')!.textContent!.trim()).toBe('Dashboards');
    expect(el.querySelector('#staff-menu')!.textContent).not.toContain('All settings');
    const box = el.querySelector('.nav-tools zed-screen-search input') as HTMLInputElement;
    expect(box.placeholder).toBe('Find a screen');
    box.value = 'incentive tat';
    box.dispatchEvent(new Event('input'));
    TestBed.inject(ApplicationRef).tick();
    const hits = [...el.querySelectorAll('.ss-list li[role="option"] a')];
    expect(hits.map((a) => a.querySelector('b')!.textContent!.trim())).toEqual(['Incentive TAT']);
    expect(hits[0].querySelector('small')!.textContent!.trim()).toBe('Dashboards › TAT (turnaround time)');
    expect(hits[0].getAttribute('href')).toBe('/staff/settings/tat/incentives');
    expect(el.querySelector('.ss-all a')!.getAttribute('href')).toBe('/staff/administration?q=incentive%20tat');
  });

  // 2026-12-24 (the user: the "More" list was cut at the left of a narrower window): a list opens rightwards, and leftwards only
  // when it would pass the window's right edge.
  it.each([[900, false], [1100, true]])('keeps an open menu list inside the window (right edge at %i: to the left %s)', async (right, toLeft) => {
    const width = vi.spyOn(document.documentElement, 'clientWidth', 'get').mockReturnValue(1000);
    const box = vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue({ right } as DOMRect);
    try {
      const el = await render({}, { userId: 'ZEDV4AD01', userName: 'ADMIN', roleId: 1, role: 'Admin' });
      (el.querySelector('#staff-menu .nav > li.dropdown:not(.user-menu) > button') as HTMLButtonElement).click();
      TestBed.inject(ApplicationRef).tick();
      TestBed.inject(ApplicationRef).tick();
      const list = el.querySelector('#staff-menu .nav > li.dropdown:not(.user-menu) > .dropdown-menu')!;
      expect(list.classList).toContain('show');
      expect(list.classList.contains('to-left')).toBe(toLeft);
    } finally {
      width.mockRestore();
      box.mockRestore();
    }
  });

  // 2026-12-25 (assessor audit): the open menu stayed over the bell's list, the list stayed over a menu, and Esc did not close a menu.
  it('has one list of the bar open at a time and closes it with Esc', async () => {
    const el = await render();
    document.body.appendChild(el);
    try {
      const tick = () => TestBed.inject(ApplicationRef).tick();
      const tab = el.querySelector('#staff-menu .nav > li.dropdown:not(.user-menu) > button') as HTMLButtonElement;
      const bell = el.querySelector('zed-attention-bell .ab-btn') as HTMLButtonElement;
      const menuOpen = () => !!el.querySelector('#staff-menu .nav > li.dropdown > .dropdown-menu.show');
      const bellOpen = () => bell.getAttribute('aria-expanded') === 'true';
      tab.click(); tick();
      expect([menuOpen(), bellOpen()]).toEqual([true, false]);
      bell.click(); tick();
      expect([menuOpen(), bellOpen()]).toEqual([false, true]);
      tab.click(); tick();
      expect([menuOpen(), bellOpen()]).toEqual([true, false]);
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); tick();
      expect(menuOpen()).toBe(false);
    } finally {
      el.remove();
    }
  });

  // 2026-11-23 (the user, staff dashboard: "remove highlighted part"): the footer has the copyright and the logo, no links.
  it('shows the footer with the copyright and the logo only', async () => {
    const el = await render();
    const footer = el.querySelector('.sfoot')!;
    expect(footer.textContent).toContain('All Rights Reserved');
    expect(footer.querySelector('img')).not.toBeNull();
    expect(footer.querySelectorAll('a').length).toBe(0);
    for (const word of ['Scheme guidelines', 'Privacy policy', 'Terms of use', 'Help desk']) expect(footer.textContent).not.toContain(word);
  });

  // 2026-11-19 (the user, Admin login: 'make the buttons in dark color'): the dark buttons are scoped to .zed-admin.
  it('marks the frame zed-admin for every staff login (the scope of the dark buttons)', async () => {
    const admin = await render({}, { userId: 'ZEDV4AD01', userName: 'ADMIN', roleId: 1, role: 'Admin' });
    expect(admin.classList).toContain('zed-legacy');
    expect(admin.classList).toContain('zed-v4');
    expect(admin.classList).toContain('zed-admin');
    TestBed.resetTestingModule();
    // 2026-11-21 (the user): the Master Admin's pages have the dark buttons too.
    const master = await render({}, { userId: 'ZEDV4MA01', userName: 'MASTER ADMIN', roleId: 7, role: 'MasterAdmin' });
    expect(master.classList).toContain('zed-admin');
    TestBed.resetTestingModule();
    // 2026-11-21 (the user): agencies, assessors and the other staff logins too.
    const agency = await render({}, { userId: 'ZEDAA0001', userName: 'AGENCY', roleId: 2, role: 'Agency' });
    expect(agency.classList).toContain('zed-admin');
    TestBed.resetTestingModule();
    const assessor = await render({}, { userId: 'ZEDBA0001', userName: 'ASSESSOR', roleId: 3, role: 'DesktopAssessor' });
    expect(assessor.classList).toContain('zed-admin');
  });
});

describe('Esc on staff pop-ups (UI audit F1/F2/F5)', () => {
  it('finds the pop-up on top and its close button', () => {
    const root = document.createElement('div');
    root.innerHTML = `
      <div class="modal d-block" id="a"><button class="btn btn-primary">Save</button><button class="btn-close" aria-label="Close"></button></div>
      <div class="modal d-block" id="b"><button class="btn btn-default">Cancel</button><button class="su-x" aria-label="Close">x</button></div>`;
    const top = topDialog(root)!;
    expect(top.id).toBe('b');
    expect(closeButtonOf(top)!.className).toBe('su-x');
    const labelled = document.createElement('div');
    labelled.innerHTML = '<div role="dialog" aria-modal="true"><button>Save</button><button class="btn btn-link p-0" aria-label="Close">x</button></div>';
    expect(closeButtonOf(topDialog(labelled)!)!.getAttribute('aria-label')).toBe('Close');
    expect(topDialog(document.createElement('div'))).toBeNull();
  });

  it('skips hidden and nested pop-ups, falls back to the x or footer Close, and lets a drop-down in the pop-up take the Esc (audit item 3)', () => {
    const root = document.createElement('div');
    document.body.appendChild(root);
    root.innerHTML = `
      <button id="opener" aria-expanded="true">Menu</button>
      <div class="xd-back"></div>
      <div class="xd wide" role="dialog" aria-modal="true" id="cases">
        <div role="dialog" aria-modal="true" id="inner"><button class="btn">Export</button></div>
        <input id="combo" role="combobox" aria-expanded="true" />
        <div class="xd-foot"><button class="btn btn-default">Close</button></div>
      </div>
      <div class="modal d-block" id="kept" style="visibility: hidden"><button class="btn-close"></button></div>
      <div role="dialog" aria-modal="true" id="gone" hidden><button class="btn-close"></button></div>`;
    const top = topDialog(root)!;
    expect(top.id).toBe('cases');
    expect(closeButtonOf(top)!.textContent).toBe('Close');
    // An expanded control outside the pop-up (its opener) does not stop the Esc; one inside it does.
    expect(escapeIsForDropDown(root.querySelector('#opener'), top)).toBe(false);
    expect(escapeIsForDropDown(root.querySelector('#combo'), top)).toBe(true);
    expect(escapeIsForDropDown(null, top)).toBe(false);

    const marked = document.createElement('div');
    marked.innerHTML = '<div class="modal d-block"><button class="btn btn-link" aria-label="Fermer">x</button><button class="btn" data-dismiss>y</button></div>';
    expect(closeButtonOf(topDialog(marked)!)!.textContent).toBe('y');
    const times = document.createElement('div');
    times.innerHTML = '<div role="dialog" aria-modal="true"><button class="btn">Save</button><button class="btn">×</button></div>';
    expect(closeButtonOf(topDialog(times)!)!.textContent).toBe('×');
    // The one painted on top wins over the one later in the page.
    const layered = document.createElement('div');
    layered.innerHTML = '<div class="xd" role="dialog" aria-modal="true" id="high" style="position: fixed; z-index: 1070"></div><div class="modal d-block" id="low" style="z-index: 1055"></div>';
    expect(topDialog(layered)!.id).toBe('high');
    root.remove();
  });
});
