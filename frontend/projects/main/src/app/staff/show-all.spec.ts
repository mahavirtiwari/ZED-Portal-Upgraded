import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@zed/shared';
import { ShowAllState, showAllInterceptor } from './show-all';
import { DASHBOARD_REACH_API, OwnAgenciesNote, ShowAllTick } from './show-all-tick';

/** 2026-12-25 (the user: "There will be one button tick to see the all" … "through admin login it will be there"). */
describe('Show all', () => {
  const user = signal<{ userId: string; roleId: number } | null>({ userId: 'MA1', roleId: 7 });
  let http: HttpTestingController;

  beforeEach(() => {
    user.set({ userId: 'MA1', roleId: 7 });
    TestBed.configureTestingModule({ imports: [ShowAllTick, OwnAgenciesNote],
      providers: [provideHttpClient(withInterceptors([showAllInterceptor])), provideHttpClientTesting(), { provide: AuthService, useValue: { currentUser: user } }] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const asked = (url: string, method = 'GET') => {
    TestBed.inject(HttpClient).request(method, url).subscribe();
    const req = http.expectOne((r) => r.url === url);
    req.flush({});
    return req.request.params.get('all');
  };

  it('goes with every read of a dashboard while ticked, and with nothing else', () => {
    const state = TestBed.inject(ShowAllState);
    expect(asked('/api/staff/mis-dashboard')).toBeNull();
    state.set(true);
    for (const url of ['/api/staff/dashboard', '/api/staff/dashboard/analytics', '/api/staff/tat-dashboard/cases', '/api/staff/financial-dashboard/cases', '/api/staff/mis-dashboard/cards',
      '/api/staff/monitoring', '/api/staff/ratings/admin/leaderboard', '/api/staff/feedback/responses', '/api/staff/incentives-dashboard']) expect(asked(url)).toBe('true');
    expect(asked('/api/staff/dashboard-reach')).toBeNull();
    expect(asked('/api/staff/users/agencies')).toBeNull();
    expect(asked('/api/staff/monitoring', 'POST')).toBeNull();
  });

  it('is off again for another login', () => {
    TestBed.inject(ShowAllState).set(true);
    user.set({ userId: 'MA2', roleId: 7 });
    expect(TestBed.inject(ShowAllState).all()).toBe(false);
    expect(asked('/api/staff/dashboard')).toBeNull();
  });

  const make = async (reach: object | null) => {
    const f = TestBed.createComponent(ShowAllTick);
    f.detectChanges();
    if (reach) http.expectOne(DASHBOARD_REACH_API).flush(reach);
    await f.whenStable();
    f.detectChanges();
    return f;
  };

  it('is shown to a Master Admin only when the Admin allowed it, and taken back when the Admin takes it back', async () => {
    const note = TestBed.createComponent(OwnAgenciesNote);   // first: a new fixture takes the older ones out of the page
    let f = await make({ kind: 'agencies', canShowAll: true, ownAgencies: 1, notLinked: 4 });
    const box = f.nativeElement.querySelector('[data-show-all] input') as HTMLInputElement;
    note.detectChanges();
    expect(note.nativeElement.textContent).toContain('4 others were created by another login');
    const said: boolean[] = [];
    f.componentInstance.changed.subscribe((x) => said.push(x));
    box.click();
    note.detectChanges();
    expect(said).toEqual([true]);
    expect(note.nativeElement.textContent.trim()).toBe('');
    f.destroy();
    f = await make({ kind: 'agencies', canShowAll: false, ownAgencies: 0, notLinked: 4 });
    expect(f.nativeElement.querySelector('[data-show-all]')).toBeNull();
    expect(TestBed.inject(ShowAllState).all()).toBe(false);
    note.detectChanges();
    expect(note.nativeElement.textContent).toContain('No agency was created by your login, so this page shows none. The Admin can allow you to see all of them.');
  });

  it('asks nothing for an assessor or the Admin', async () => {
    user.set({ userId: 'DA1', roleId: 3 });
    expect((await make(null)).nativeElement.textContent.trim()).toBe('');
    user.set({ userId: 'ADM', roleId: 1 });
    expect((await make(null)).nativeElement.textContent.trim()).toBe('');
  });
});
