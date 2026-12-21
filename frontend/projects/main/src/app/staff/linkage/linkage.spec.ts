import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { FindAnyone } from './find-anyone';
import { LinkagePanel, initialsOf, levelTone, niceName } from './linkage-panel';
import { LinkCase, LinkStatus, LinkUser, LinkageService, STATUS_PALETTE, canOpenMonitoring, canUseLinkage, caseLink, monitoringParams, monitoringStage, statusColours, userPageLink } from './linkage.api';
import { PersonLink } from './person-link';

type User = { roleId: number; subRoles?: string[]; permissionRoutes?: string[] | null };

function setup(user: User | null) {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
      { provide: AuthService, useValue: { currentUser: () => user } }],
  });
  return { service: TestBed.inject(LinkageService), http: TestBed.inject(HttpTestingController) };
}

const person: LinkUser = {
  kind: 'person', id: 'ASR001', name: 'Asha Rao', roleId: 3, active: true, blockReason: null, email: 'asha@example.in', mobile: '9876543210',
  pan: null, spoc: null, address: null, sectorActivity: null, createdOn: '2026-01-10T00:00:00', organisation: { id: 'AGY001', name: 'Alpha Agency' },
  levels: [{ code: 'L2', name: 'Silver', modes: ['Onsite'] }], states: ['Kerala'], sectors: [{ code: '25', name: 'Metal products' }],
  cases: [{
    zedId: 'ZED1', unitName: 'Unit One', level: 'L2', levelName: 'Silver', status: 9, statusName: 'Site assessment', open: true, state: 'Kerala',
    organisation: { id: 'AGY001', name: 'Alpha Agency' }, people: [{ id: 'ASR001', name: 'Asha Rao', part: 'Lead' }, { id: 'ASR002', name: 'Bala', part: 'Co' }],
    assessmentDate: null, statusDate: null,
  }],
  openCases: 1, byStatus: [], members: [], purchaseOrders: [], busy: [], rating: { overall: 4.2, month: '2026-11-01T00:00:00' },
  history: [{ Action: 'Created', Reason: null, ActionBy: 'MADMIN', ActionByRole: 7, ActionDate: '2026-01-10T00:00:00', ActionByName: null, Details: null }] as never,
};

describe('canUseLinkage', () => {
  it('lets the Master Admin and operation admins with the agencies screen in, nobody else', () => {
    expect(canUseLinkage({ roleId: 7 })).toBe(true);
    expect(canUseLinkage({ roleId: 7, permissionRoutes: ['/staff/users/agencies'] })).toBe(true);
    expect(canUseLinkage({ roleId: 7, permissionRoutes: ['/staff/users/surveillance-agencies'] })).toBe(true);
    expect(canUseLinkage({ roleId: 7, permissionRoutes: ['/staff/monitoring'] })).toBe(false);
    expect(canUseLinkage({ roleId: 7, subRoles: ['IncentivesOnly'] })).toBe(false);
    expect(canUseLinkage({ roleId: 2 })).toBe(false);
    expect(canUseLinkage({ roleId: 3 })).toBe(false);
    expect(canUseLinkage(null)).toBe(false);
  });

  it('opens the desktop or site details page by status, and the login pages', () => {
    expect(caseLink({ zedId: 'ZED 1', level: 'L2', status: 4 })).toBe('/staff/assessment/da-details/ZED%201/L2');
    expect(caseLink({ zedId: 'ZED1', level: 'L2', status: 9 })).toBe('/staff/assessment/sa-details/ZED1/L2');
    expect(userPageLink('organisation', 'AGY001')).toBe('/staff/users/agencies/AGY001');
    expect(userPageLink('person', 'ASR001')).toBe('/staff/users/assessors/ASR001');
  });
});

describe('2026-12-22: View all on Monitoring and the status colours', () => {
  it('maps a case status to the Monitoring stage that lists it, per portal; else the agency only', () => {
    expect(monitoringStage(8, 'main')).toBe(2);
    expect(monitoringStage(6, 'main')).toBe(2);
    expect(monitoringStage(13, 'main')).toBe(3);
    expect(monitoringStage(14, 'main')).toBe(4);
    expect(monitoringStage(15, 'main')).toBe(5);
    expect(monitoringStage(9, 'main')).toBeNull();
    expect(monitoringStage(1, 'main')).toBeNull();
    expect(monitoringStage(1, 'surveillance')).toBe(2);
    expect(monitoringStage(2, 'surveillance')).toBe(3);
    expect(monitoringStage(8, 'consultancy')).toBe(2);
    expect(monitoringStage(13, 'consultancy')).toBe(3);
    expect(monitoringStage(15, 'consultancy')).toBe(5);
    expect(monitoringStage(9, 'consultancy')).toBeNull();
    expect(monitoringParams('AGY001', 15, 'main')).toEqual({ status: 5, agency: 'AGY001' });
    expect(monitoringParams('AGY001', 9, 'main')).toEqual({ agency: 'AGY001' });
  });

  it('offers Monitoring to the Master Admin and an operation admin given it, not to one without it', () => {
    expect(canOpenMonitoring({ roleId: 7 })).toBe(true);
    expect(canOpenMonitoring({ roleId: 7, permissionRoutes: ['/staff/users/agencies', '/staff/monitoring'] })).toBe(true);
    expect(canOpenMonitoring({ roleId: 7, permissionRoutes: ['/staff/users/agencies'] })).toBe(false);
    expect(canOpenMonitoring({ roleId: 3 })).toBe(false);
    expect(canOpenMonitoring(null)).toBe(false);
  });

  it('gives each status a fixed colour, whatever the counts, and different colours within a panel', () => {
    const a = statusColours([{ status: 8, name: 'SA scheduled' }, { status: 3, name: 'Desktop in progress' }]);
    const b = statusColours([{ status: 3, name: 'Desktop in progress' }, { status: 8, name: 'SA scheduled' }]);
    expect(a.get('8|SA scheduled')).toBe(b.get('8|SA scheduled'));
    const many = statusColours(Array.from({ length: STATUS_PALETTE.length }, (_, i) => ({ status: i, name: `S${i}` })));
    expect(new Set(many.values()).size).toBe(STATUS_PALETTE.length);
  });
});

describe('LinkageService', () => {
  it('keeps a chain: open adds a step, start begins anew, Back returns, search replaces its own step', () => {
    const { service } = setup({ roleId: 7 });
    service.start({ kind: 'user', id: 'AGY001' });
    service.open({ kind: 'user', id: 'ASR001' });
    service.open({ kind: 'user', id: 'asr001' });
    expect(service.depth()).toBe(2);
    expect(service.canGoBack()).toBe(true);
    service.back();
    expect(service.current()).toEqual({ kind: 'user', id: 'AGY001' });
    service.setSearch('ash');
    service.setSearch('asha');
    expect(service.depth()).toBe(2);
    expect(service.current()).toEqual({ kind: 'search', text: 'asha' });
    service.start({ kind: 'msme', id: 'ZED1' });
    expect(service.depth()).toBe(1);
    service.close();
    expect(service.current()).toBeNull();
  });

  it('does nothing for a login that may not use it', () => {
    const { service } = setup({ roleId: 2 });
    service.start({ kind: 'user', id: 'AGY001' });
    expect(service.current()).toBeNull();
  });
});

@Component({
  imports: [PersonLink],
  template: `<zed-person-link [id]="id" [name]="name" />`,
})
class LinkHost {
  id: unknown = 'ASR001';
  name: unknown = 'Asha Rao';
}

describe('PersonLink', () => {
  it('is a button that starts the panel for the Master Admin', () => {
    const { service } = setup({ roleId: 7 });
    const f = TestBed.createComponent(LinkHost);
    f.detectChanges();
    const btn = f.nativeElement.querySelector('button.zpl-btn') as HTMLButtonElement;
    expect(btn.textContent!.trim()).toBe('Asha Rao');
    btn.click();
    expect(service.current()).toEqual({ kind: 'user', id: 'ASR001', name: 'Asha Rao' });
  });

  it('is plain bold text for other logins, and falls back to the ID without a name', () => {
    setup({ roleId: 2 });
    const f = TestBed.createComponent(LinkHost);
    f.componentInstance.name = null;
    f.detectChanges();
    expect(f.nativeElement.querySelector('button')).toBeNull();
    expect(f.nativeElement.querySelector('b').textContent.trim()).toBe('ASR001');
  });
});

describe('FindAnyone', () => {
  it('opens the panel on its search box, also with Ctrl+Shift+F', () => {
    const { service } = setup({ roleId: 7 });
    const f = TestBed.createComponent(FindAnyone);
    f.detectChanges();
    (f.nativeElement.querySelector('button') as HTMLButtonElement).click();
    expect(service.current()).toEqual({ kind: 'search', text: '' });
    service.close();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'F', ctrlKey: true, shiftKey: true }));
    expect(service.current()).toEqual({ kind: 'search', text: '' });
  });
});

describe('LinkagePanel', () => {
  async function settle(f: { detectChanges(): void; whenStable(): Promise<unknown> }) {
    f.detectChanges();
    await f.whenStable();
    f.detectChanges();
  }

  it('shows a person in full with their organisation, cases, rating and history, and Back returns', async () => {
    const { service, http } = setup({ roleId: 7 });
    const f = TestBed.createComponent(LinkagePanel);
    f.detectChanges();
    expect(f.nativeElement.querySelector('[data-drawer="linkage-panel"]')).toBeNull();

    service.start({ kind: 'user', id: 'AGY001', name: 'Alpha Agency' });
    f.detectChanges();
    http.expectOne('/api/staff/linkage/users/AGY001').flush({ ...person, kind: 'organisation', id: 'AGY001', name: 'Alpha Agency', roleId: 2, organisation: null, cases: [] });
    await settle(f);
    service.open({ kind: 'user', id: 'ASR001' });
    f.detectChanges();
    http.expectOne('/api/staff/linkage/users/ASR001').flush(person);
    await settle(f);

    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('[data-drawer="linkage-panel"]')).not.toBeNull();
    expect(el.textContent).toContain('asha@example.in');
    expect(el.textContent).toContain('9876543210');
    expect(el.querySelector('[data-rating]')!.textContent).toContain('4.2');
    expect(el.querySelector('[data-link-id="AGY001"]')).not.toBeNull();
    expect(el.querySelector('[data-link-id="ASR002"]')).not.toBeNull();
    expect(el.querySelector('a[href="/staff/assessment/sa-details/ZED1/L2"]')).not.toBeNull();

    (el.querySelector('.lk-back') as HTMLButtonElement).click();
    f.detectChanges();
    http.expectOne('/api/staff/linkage/users/AGY001').flush({ ...person, kind: 'organisation', id: 'AGY001', name: 'Alpha Agency', roleId: 2, organisation: null, cases: [] });
    await settle(f);
    expect(service.current()).toEqual({ kind: 'user', id: 'AGY001', name: 'Alpha Agency' });
    expect(el.querySelector('.lk-back')).toBeNull();
    http.verify();
  });

  it('searches after three characters and lists the hits as links', async () => {
    const { service, http } = setup({ roleId: 7 });
    const f = TestBed.createComponent(LinkagePanel);
    service.start({ kind: 'search', text: 'as' });
    await settle(f);
    http.expectNone((r) => r.url.includes('/search'));
    expect(f.nativeElement.textContent).toContain('Type at least 3 characters');

    service.setSearch('asha');
    f.detectChanges();
    http.expectOne((r) => r.url === '/api/staff/linkage/search' && r.params.get('q') === 'asha').flush({
      text: 'asha', tooShort: false,
      hits: [{ type: 'person', id: 'ASR001', name: 'Asha Rao', roleId: 3, active: false, email: null, mobile: null, pan: null, organisation: { id: 'AGY001', name: 'Alpha Agency' }, state: 'Kerala' }],
    });
    await settle(f);
    const hits = f.nativeElement.querySelector('[data-hits]') as HTMLElement;
    expect(hits.querySelectorAll('li').length).toBe(1);
    expect(hits.textContent).toContain('Blocked');
    (hits.querySelector('[data-link-id="ASR001"]') as HTMLButtonElement).click();
    expect(service.depth()).toBe(2);
    f.detectChanges();
    http.expectOne('/api/staff/linkage/users/ASR001');
  });

  it('shows an organisation with initials, workload, a contact card, coloured levels and compact states (2026-12-10 redesign)', async () => {
    const { service, http } = setup({ roleId: 7 });
    const f = TestBed.createComponent(LinkagePanel);
    service.start({ kind: 'user', id: 'AGY001', name: 'Alpha Agency' });
    f.detectChanges();
    const states = Array.from({ length: 12 }, (_, i) => `STATE NUMBER ${i + 1}`);
    http.expectOne('/api/staff/linkage/users/AGY001').flush({
      ...person, kind: 'organisation', id: 'AGY001', name: 'WTC Agency', roleId: 2, organisation: null, cases: [], states, allStates: false,
      levels: [{ code: 'Bronze', name: 'Bronze', modes: [] }, { code: 'ZED-X (Export)', name: 'ZED-X (Export)', modes: [] }],
      workload: { openCases: 6, allottedThisMonth: 3, waiting: 2, overdue: 1, lapses: 0 },
    });
    await settle(f);
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('.sd-avatar')!.textContent!.trim()).toBe('WA');
    expect(el.querySelector('.lk-search')).toBeNull();
    expect(el.querySelector('a.lk-act[href="mailto:asha@example.in"]')).not.toBeNull();
    expect(el.querySelector('a.lk-act[href="tel:9876543210"]')).not.toBeNull();
    const stats = el.querySelector('[data-workload]')!;
    expect(stats.querySelectorAll('.lk-stat').length).toBe(4);
    expect(stats.querySelector('.lk-stat.bad')!.textContent).toContain('1');
    expect(Array.from(el.querySelectorAll('[data-levels] .lk-lvl')).map((x) => x.getAttribute('data-level'))).toEqual(['bronze', 'zedx']);
    const list = el.querySelector('[data-states]') as HTMLElement;
    expect(list.querySelectorAll('.lk-chip').length).toBe(8);
    expect(list.textContent).toContain('State Number 1');
    (list.querySelector('.lk-more-btn') as HTMLButtonElement).click();
    f.detectChanges();
    expect(list.querySelectorAll('.lk-chip').length).toBe(12);
    const foot = Array.from(el.querySelectorAll('.lk-foot .btn')).map((b) => b.textContent!.trim());
    expect(foot).toEqual(['Close', 'Open full page']);
    expect(el.querySelector('.lk-foot a.btn-primary')).not.toBeNull();
  });

  it('shows "All states (n)" as one chip, and no workload for a person', async () => {
    const { service, http } = setup({ roleId: 7 });
    const f = TestBed.createComponent(LinkagePanel);
    service.start({ kind: 'user', id: 'ASR001' });
    f.detectChanges();
    http.expectOne('/api/staff/linkage/users/ASR001').flush({ ...person, states: ['GOA', 'KERALA'], allStates: true, workload: null });
    await settle(f);
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('[data-all-states]')!.textContent).toContain('All states (2)');
    expect(el.querySelector('[data-states]')).toBeNull();
    expect(el.querySelector('[data-workload]')).toBeNull();
  });

  it('writes initials, level colours and state names', () => {
    expect(initialsOf('M/S PARAS ENGINEERS')).toBe('PE');
    expect(initialsOf('QCI')).toBe('Q');
    expect(levelTone('L2', 'Silver')).toBe('silver');
    expect(levelTone('ZEDX', 'ZED-X (Export)')).toBe('zedx');
    expect(levelTone('L9', 'Platinum')).toBe('');
    expect(niceName('ANDAMAN AND NICOBAR ISLANDS')).toBe('Andaman and Nicobar Islands');
    expect(niceName('Kerala')).toBe('Kerala');
  });

  it('2026-12-22: a person\'s open cases are cards: ZED ID link, level chip, since, unit · state, Part and people rows', async () => {
    const { service, http } = setup({ roleId: 7 });
    const f = TestBed.createComponent(LinkagePanel);
    service.start({ kind: 'user', id: 'ASR001' });
    f.detectChanges();
    const second: LinkCase = { ...person.cases[0], zedId: 'ZED2', level: 'L3', levelName: 'Gold', statusDate: '2026-12-12T10:00:00', state: 'MAHARASHTRA',
      organisation: { id: 'AGY009', name: 'Other Agency' }, people: [{ id: 'ASR009', name: 'Desk Person', part: 'Desktop' }] };
    http.expectOne('/api/staff/linkage/users/ASR001').flush({ ...person, cases: [...person.cases, second], openCases: 2 });
    await settle(f);
    const cards = Array.from((f.nativeElement as HTMLElement).querySelectorAll('[data-cases] zed-link-case-card')) as HTMLElement[];
    expect(cards.length).toBe(2);
    expect(cards[0].querySelector('a.cc-id')!.getAttribute('href')).toBe('/staff/assessment/sa-details/ZED1/L2');
    expect(cards[0].querySelector('.cc-lvl')!.getAttribute('data-level')).toBe('silver');
    expect(cards[0].querySelector('.cc-since')).toBeNull();
    expect(cards[0].textContent).toContain('Part: Lead assessor');
    expect(Array.from(cards[0].querySelectorAll('.cc-ppl dt')).map((d) => d.textContent!.trim())).toEqual(['Co-assessor']);
    expect(cards[0].querySelector('.cc-ppl [data-link-id="ASR002"]')).not.toBeNull();
    // The person's own organisation is not repeated; another organisation is.
    expect(cards[0].textContent).not.toContain('Agency:');
    expect(cards[1].querySelector('.cc-since')!.textContent).toContain('since 12 Dec 2026');
    expect(cards[1].querySelector('.cc-unit')!.textContent).toContain('Unit One · Maharashtra');
    expect(cards[1].querySelector('.cc-lvl')!.getAttribute('data-level')).toBe('gold');
    expect(cards[1].querySelector('[data-part="Desktop"]')!.textContent).toContain('Desktop assessor');
    expect(cards[1].textContent).toContain('Agency:');
    expect(cards[1].querySelector('[data-link-id="AGY009"]')).not.toBeNull();
  });

  describe('2026-12-22: an organisation\'s open cases by status', () => {
    const caseOf = (n: number, status: number, statusName: string): LinkCase => ({
      zedId: `ZEDM${String(n).padStart(6, '0')}`, unitName: `Unit ${n}`, level: 'Bronze', levelName: 'Bronze', status, statusName, open: true, state: 'GUJARAT',
      organisation: { id: 'AGY001', name: 'Alpha Agency' }, people: [{ id: 'ASR001', name: 'Asha Rao', part: 'Desktop' }], assessmentDate: null,
      statusDate: '2026-12-20T00:00:00',
    });
    // Eight statuses in the server's order (by status code); counts not sorted.
    const statuses: [number, string, number][] = [
      [2, 'Desktop scheduled', 3], [3, 'Desktop in progress', 64], [4, 'Desktop NC', 1], [5, 'Desktop QC', 2],
      [8, 'SA scheduled', 30], [13, 'SA submitted through mobile app', 37], [14, 'Site NC', 4], [15, 'Site QC', 45],
    ];
    let n = 0;
    const byStatus: LinkStatus[] = statuses.map(([status, name, cases]) => ({
      status, name, cases, latest: Array.from({ length: Math.min(5, cases) }, () => caseOf(++n, status, name)),
    }));
    const total = statuses.reduce((sum, s) => sum + s[2], 0);
    const org = (openCases = total, list = byStatus): LinkUser => ({ ...person, kind: 'organisation', id: 'AGY001', name: 'Alpha Agency', roleId: 2, organisation: null, cases: [], openCases, byStatus: list });

    async function openOrg(user: { roleId: number; permissionRoutes?: string[] | null }, view = org()) {
      const { service, http } = setup(user);
      const f = TestBed.createComponent(LinkagePanel);
      service.start({ kind: 'user', id: 'AGY001' });
      f.detectChanges();
      http.expectOne('/api/staff/linkage/users/AGY001').flush(view);
      await settle(f);
      return { f, http, el: f.nativeElement as HTMLElement };
    }
    const names = (el: HTMLElement) => Array.from(el.querySelectorAll('[data-status] .oc-name')).map((x) => x.textContent!.trim());

    it('shows the total, the bar, six closed rows by count and "+ N more statuses", which opens the rest', async () => {
      const { f, el } = await openOrg({ roleId: 7 });
      expect(el.querySelector('[data-total]')!.textContent!.trim()).toBe(String(total));
      expect(names(el)).toEqual(['Desktop in progress', 'Site QC', 'SA submitted through mobile app', 'SA scheduled', 'Site NC', 'Desktop scheduled']);
      expect(el.querySelectorAll('[data-status].open').length).toBe(0);
      expect(el.querySelectorAll('zed-link-case-card').length).toBe(0);
      expect(el.querySelectorAll('.oc-bar span').length).toBe(7);
      // The dot and the count chip share the status's colour.
      const first = el.querySelector('[data-status]')!;
      expect((first.querySelector('.oc-dot') as HTMLElement).style.background).not.toBe('');
      const more = el.querySelector('.oc-more') as HTMLButtonElement;
      expect(more.textContent).toContain('+ 2 more statuses (3 cases)');
      more.click();
      await settle(f);
      expect(names(el).length).toBe(8);
      expect(names(el).slice(6)).toEqual(['Desktop QC', 'Desktop NC']);
      expect(el.querySelectorAll('.oc-bar span').length).toBe(8);
      expect(el.querySelector('.oc-more')!.textContent).toContain('Show fewer statuses');
      // No old status list or hidden case list.
      expect(el.querySelector('.lk-status-list')).toBeNull();
      expect(el.querySelector('details')).toBeNull();
    });

    it('opens one status at a time with its 5 newest cards and View all on Monitoring', async () => {
      const { f, el } = await openOrg({ roleId: 7 });
      const row = (name: string) => Array.from(el.querySelectorAll('[data-status]')).find((g) => g.querySelector('.oc-name')!.textContent!.trim() === name)!;
      (row('Site QC').querySelector('.oc-row') as HTMLButtonElement).click();
      await settle(f);
      expect(row('Site QC').classList).toContain('open');
      expect(row('Site QC').querySelector('.oc-row')!.getAttribute('aria-expanded')).toBe('true');
      expect(row('Site QC').querySelectorAll('zed-link-case-card').length).toBe(5);
      expect(row('Site QC').querySelector('.cc-chip')).toBeNull();
      const all = row('Site QC').querySelector('a.oc-all')!;
      expect(all.textContent).toContain('View all 45 cases in the list');
      expect(all.getAttribute('href')).toBe('/staff/monitoring?status=5&agency=AGY001');

      (row('SA scheduled').querySelector('.oc-row') as HTMLButtonElement).click();
      await settle(f);
      expect(el.querySelectorAll('[data-status].open').length).toBe(1);
      expect(row('SA scheduled').classList).toContain('open');
      expect(row('Site QC').querySelectorAll('zed-link-case-card').length).toBe(0);
      expect(row('SA scheduled').querySelector('a.oc-all')!.getAttribute('href')).toBe('/staff/monitoring?status=2&agency=AGY001');

      // A status with 5 or fewer: its cards, no View all; a second click closes it.
      (row('Site NC').querySelector('.oc-row') as HTMLButtonElement).click();
      await settle(f);
      expect(row('Site NC').querySelectorAll('zed-link-case-card').length).toBe(4);
      expect(row('Site NC').querySelector('.oc-all')).toBeNull();
      (row('Site NC').querySelector('.oc-row') as HTMLButtonElement).click();
      await settle(f);
      expect(el.querySelectorAll('[data-status].open').length).toBe(0);
    });

    it('says "Showing 5 of N" instead of View all to an operation admin without Monitoring', async () => {
      const { f, el } = await openOrg({ roleId: 7, permissionRoutes: ['/staff/users/agencies'] });
      (el.querySelector('[data-status] .oc-row') as HTMLButtonElement).click();
      await settle(f);
      expect(el.querySelector('a.oc-all')).toBeNull();
      expect(el.querySelector('.oc-some')!.textContent).toContain('Showing 5 of 64');
    });

    it('above 10 open cases, Find a case searches the organisation on the server; clearing it returns to the statuses', async () => {
      const { f, el, http } = await openOrg({ roleId: 7 });
      const box = el.querySelector('.oc-search input') as HTMLInputElement;
      expect(box.placeholder).toBe('Find a case: ZED ID or unit name');
      box.value = 'ze';
      box.dispatchEvent(new Event('input'));
      await new Promise((r) => setTimeout(r, 350));
      await settle(f);
      http.expectNone((r) => r.url.includes('/cases'));
      expect(names(el).length).toBe(6);

      box.value = 'zedm1';
      box.dispatchEvent(new Event('input'));
      await new Promise((r) => setTimeout(r, 350));
      await settle(f);
      http.expectOne((r) => r.url === '/api/staff/linkage/users/AGY001/cases' && r.params.get('q') === 'zedm1')
        .flush({ text: 'zedm1', tooShort: false, cases: [caseOf(1, 15, 'Site QC')] });
      await settle(f);
      expect(el.querySelectorAll('[data-status]').length).toBe(0);
      const found = el.querySelectorAll('[data-found] zed-link-case-card');
      expect(found.length).toBe(1);
      expect(found[0].querySelector('.cc-chip')!.textContent).toContain('Site QC');

      box.value = '';
      box.dispatchEvent(new Event('input'));
      await settle(f);
      expect(el.querySelector('[data-found]')).toBeNull();
      expect(names(el).length).toBe(6);
    });

    it('has no search box with 10 open cases or fewer, and says when there is no open case', async () => {
      const few = byStatus.slice(2, 4);
      const { el } = await openOrg({ roleId: 7 }, org(3, few));
      expect(el.querySelector('.oc-search')).toBeNull();
      expect(el.querySelector('.oc-more')).toBeNull();
      TestBed.resetTestingModule();
      const none = await openOrg({ roleId: 7 }, org(0, []));
      expect(none.el.querySelector('zed-link-open-cases')!.textContent).toContain('No open case.');
      expect(none.el.querySelector('.oc-bar')).toBeNull();
    });
  });

  it('says when a record is outside what the login may see', async () => {
    const { service, http } = setup({ roleId: 7 });
    const f = TestBed.createComponent(LinkagePanel);
    service.start({ kind: 'user', id: 'AGYB' });
    f.detectChanges();
    http.expectOne('/api/staff/linkage/users/AGYB').flush(null, { status: 404, statusText: 'Not Found' });
    await settle(f);
    expect(f.nativeElement.querySelector('[role="alert"]').textContent).toContain('outside what your login may see');
  });
});
