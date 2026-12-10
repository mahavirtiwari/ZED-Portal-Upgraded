import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { FindAnyone } from './find-anyone';
import { LinkagePanel, initialsOf, levelTone, niceName } from './linkage-panel';
import { LinkUser, LinkageService, canUseLinkage, caseLink, userPageLink } from './linkage.api';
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
