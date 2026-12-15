import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { LinkTree } from '../linkage/linkage.api';
import { OrganisationTreePage } from './organisation-tree';
import { UsersTabs } from './users-tabs';

const tree: LinkTree = {
  levels: ['Bronze', 'Silver'],
  states: ['Kerala', 'Goa'],
  organisations: [
    {
      id: 'AGY001', name: 'Alpha Agency', active: true, email: null, mobile: null, states: ['Kerala'], levels: ['Bronze', 'Silver'], openCases: 5,
      members: [
        { id: 'ASR001', name: 'Asha Rao', roleId: 3, active: true, states: ['Kerala'], levels: ['Silver'], openCases: 3 },
        { id: 'ASR002', name: 'Bala Nair', roleId: 3, active: false, states: ['Kerala'], levels: ['Bronze'], openCases: 0 },
      ],
    },
    {
      id: 'AGY002', name: 'Beta Agency', active: true, email: null, mobile: null, states: ['Goa'], levels: ['Bronze'], openCases: 1,
      members: [{ id: 'ASR003', name: 'Chitra', roleId: 3, active: true, states: ['Goa'], levels: ['Bronze'], openCases: 1 }],
    },
  ],
  unlinked: [{ id: 'ASR009', name: 'Loose One', roleId: 3, active: true, states: [], levels: [], openCases: 0 }],
};

describe('OrganisationTreePage', () => {
  function create() {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AuthService, useValue: { currentUser: () => ({ roleId: 7 }) } }],
    });
    const f = TestBed.createComponent(OrganisationTreePage);
    f.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/staff/linkage/tree').flush(tree);
    return f;
  }

  async function settle(f: ReturnType<typeof create>) {
    await f.whenStable();
    f.detectChanges();
  }

  // 2026-12-15 (the user): the counts in the tabs bar (no count cards), the people in a side panel (no expanding rows).
  it('lists each organisation with the counts in the tabs, and its people in the side panel', async () => {
    const f = create();
    await settle(f);
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelectorAll('[data-org]').length).toBe(3);
    expect([...el.querySelectorAll('.ut-n')].map((x) => x.textContent!.trim())).toEqual(['2', '4', '6']);
    expect(el.querySelector('[data-open-count]')!.textContent).toContain('6');
    expect(el.querySelector('[data-member]')).toBeNull();
    (el.querySelector('[data-org="AGY001"] .ot-people') as HTMLButtonElement).click();
    f.detectChanges();
    const panel = el.querySelector('[data-drawer="org-people"]')!;
    expect(panel.querySelector('h3')!.textContent).toBe('Alpha Agency');
    expect(panel.querySelectorAll('[data-member]').length).toBe(2);
    expect(panel.querySelector('[data-link-id="ASR001"]')).not.toBeNull();
    expect(el.querySelector('[data-org="AGY001"]')!.classList).toContain('sel');
    expect(panel.querySelector('.op-all')!.getAttribute('href')).toBe('/staff/users/assessors?agencyId=AGY001');
  });

  it('lists the states of the chosen level only and clears a state the level does not have', async () => {
    const f = create();
    await settle(f);
    const page = f.componentInstance as unknown as { states(): string[]; state: { (): string; set(v: string): void }; setLevel(v: string): void };
    expect(page.states()).toEqual(['Kerala', 'Goa']);
    page.state.set('Goa');
    page.setLevel('Silver');
    expect(page.states()).toEqual(['Kerala']);
    expect(page.state()).toBe('');
    page.state.set('Kerala');
    page.setLevel('Bronze');
    expect(page.states()).toEqual(['Kerala', 'Goa']);
    expect(page.state()).toBe('Kerala');
  });

  it('filters by level, state, status and text', async () => {
    const f = create();
    await settle(f);
    const page = f.componentInstance as unknown as { level: { set(v: string): void }; state: { set(v: string): void }; active: { set(v: string): void }; text: { set(v: string): void } };
    const el = f.nativeElement as HTMLElement;

    page.state.set('Goa');
    f.detectChanges();
    expect([...el.querySelectorAll('[data-org]')].map((x) => x.getAttribute('data-org'))).toEqual(['AGY002']);

    page.state.set('');
    page.active.set('disabled');
    f.detectChanges();
    expect([...el.querySelectorAll('[data-org]')].map((x) => x.getAttribute('data-org'))).toEqual(['AGY001']);
    (el.querySelector('[data-org="AGY001"] .ot-people') as HTMLButtonElement).click();
    f.detectChanges();
    expect([...el.querySelectorAll('[data-member]')].map((x) => x.getAttribute('data-member'))).toEqual(['ASR002']);

    page.active.set('');
    page.level.set('Silver');
    page.text.set('asha');
    f.detectChanges();
    expect([...el.querySelectorAll('[data-member]')].map((x) => x.getAttribute('data-member'))).toEqual(['ASR001']);
  });
});

describe('UsersTabs', () => {
  it('links the lists and the Organisation tree', () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const f = TestBed.createComponent(UsersTabs);
    f.detectChanges();
    const links = [...(f.nativeElement as HTMLElement).querySelectorAll('a')].map((a) => a.getAttribute('href'));
    expect(links).toEqual(['/staff/users/agencies', '/staff/users/assessors', '/staff/users/organisation-tree']);
  });
});
