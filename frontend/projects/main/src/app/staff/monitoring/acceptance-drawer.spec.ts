import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { ToastService } from '../toast';
import { ACCEPTANCE_LIST_API, AcceptanceList, AcceptanceRow, AcceptanceWaiting } from './acceptance-drawer';

/** 2026-12-04 (agency acceptance window): the Master Admin's units waiting for their agency, on Monitoring. */
describe('AcceptanceWaiting', () => {
  let fixture: ComponentFixture<AcceptanceWaiting>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const text = (e: Element | null) => e!.textContent!.replace(/\s+/g, ' ').trim();

  const row = (more: Partial<AcceptanceRow>): AcceptanceRow => ({
    zedId: 'ZEDM000001', certification: 'Silver', levelName: 'Silver', unitName: 'Acme Unit 1', state: 'UTTAR PRADESH', agencyId: 'AG01',
    agencyName: 'Alpha Certifiers', stage: 'Desktop', allottedOn: '2026-12-01T10:00:00', days: 3, dueOn: '2026-12-04T10:00:00', daysPending: 3,
    overdue: true, auto: true, reminders: 2, ...more,
  });

  const list = (): AcceptanceList => ({
    enabled: true, autoReallot: true,
    rows: [
      row({}),
      row({ zedId: 'ZEDM000002', unitName: 'Beta Works', stage: 'Site', daysPending: 1, overdue: false, reminders: 1 }),
      row({ zedId: 'ZEDM000003', unitName: 'Old Unit', daysPending: 9, auto: false }),
    ],
  });

  async function create(roleId: number, system: 'main' | 'consultancy' | 'surveillance' = 'main') {
    await TestBed.configureTestingModule({
      imports: [AcceptanceWaiting],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: ASSESSMENT_SYSTEM, useValue: system }],
    }).compileComponents();
    TestBed.inject(AuthService).setUser({ userId: 'MASTER1', userName: 'Master', roleId, role: 'Role' });
    fixture = TestBed.createComponent(AcceptanceWaiting);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
  }

  afterEach(() => http.verify());

  it('is only for the Master Admin, and not on Consultancy', async () => {
    await create(2);
    http.expectNone(ACCEPTANCE_LIST_API);
    expect(el.querySelector('[data-acceptance-open]')).toBeNull();
    TestBed.resetTestingModule();
    await create(7, 'consultancy');
    http.expectNone(ACCEPTANCE_LIST_API);
  });

  it('lists the waiting units in a side drawer with the days pending, chips and Re-allot now for the overdue ones', async () => {
    await create(7);
    http.expectOne(ACCEPTANCE_LIST_API).flush(list());
    await settle();
    const open = el.querySelector('[data-acceptance-open]') as HTMLButtonElement;
    expect(text(open)).toBe('Waiting for agency acceptance 3');
    open.click();
    await settle();

    const drawer = el.querySelector('[data-drawer="acceptance-drawer"]')!;
    expect(text(drawer.querySelector('h3'))).toBe('Waiting for agency acceptance');
    expect(text(drawer.querySelector('tr[data-zed="ZEDM000001"]'))).toContain('3 days of 3');
    expect(text(drawer.querySelector('tr[data-zed="ZEDM000002"]'))).toContain('1 day of 3');
    expect(text(drawer.querySelector('tr[data-zed="ZEDM000002"]'))).toContain('Site assessment');
    expect(drawer.querySelector('tr[data-zed="ZEDM000002"] [data-acceptance-reallot]')).toBeNull();
    expect(text(drawer.querySelector('tr[data-zed="ZEDM000003"]'))).toContain('Allotted before the start');

    const chip = (label: string) => [...drawer.querySelectorAll<HTMLButtonElement>('.cf-chip')].find((b) => text(b).startsWith(label))!;
    chip('Within time').click();
    await settle();
    expect(drawer.querySelectorAll('tbody tr').length).toBe(1);
    chip('Allotted before the start').click();
    await settle();
    expect([...drawer.querySelectorAll('tbody tr')].map((r) => r.getAttribute('data-zed'))).toEqual(['ZEDM000003']);
    chip('All').click();
    await settle();

    // Two steps: Re-allot now, then Yes.
    (drawer.querySelector('tr[data-zed="ZEDM000001"] [data-acceptance-reallot]') as HTMLButtonElement).click();
    await settle();
    http.expectNone(`${ACCEPTANCE_LIST_API}/reallot`);
    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    (drawer.querySelector('tr[data-zed="ZEDM000001"] [data-acceptance-confirm]') as HTMLButtonElement).click();
    await settle();
    const post = http.expectOne(`${ACCEPTANCE_LIST_API}/reallot`);
    expect(post.request.body).toEqual({ zedId: 'ZEDM000001', certification: 'Silver' });
    post.flush({ message: 'Taken back from the agency and allotted to Beta Assessors.' });
    await settle();
    http.expectOne(ACCEPTANCE_LIST_API).flush({ ...list(), rows: list().rows.slice(1) });
    await settle();
    expect(toast).toHaveBeenCalledWith('Re-allot now', 'Taken back from the agency and allotted to Beta Assessors.');
    expect(text(el.querySelector('[data-acceptance-open]'))).toBe('Waiting for agency acceptance 2');
  });
});
