import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '@zed/shared';
import { LOGIN_SCOPE_API, LoginScopeService } from './login-scope';
import { StaffRole } from './staff-menu';
import { ListFiltersBar } from './dashboard/list-controls';
import { STATES } from './dashboard/dashboard-filters';

describe('LoginScopeService (2026-12-12: the filter bars offer a scoped login its own states and levels)', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  const flushAll = async () => {
    await new Promise((r) => setTimeout(r));
    TestBed.tick();
  };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => http.verify());

  function signIn(roleId: number, actingUserId: string | null = null) {
    auth.setUser({ userId: 'U1', userName: 'User', roleId, role: '', subRoles: [], actingUserId });
  }

  it('reads the scope of a Master Admin and narrows states and levels', async () => {
    signIn(StaffRole.MasterAdmin);
    const scope = TestBed.inject(LoginScopeService);
    TestBed.tick();
    http.expectOne(LOGIN_SCOPE_API).flush({ states: ['9'], levels: ['Bronze', 'Silver'], sector: 'Manufacturing' });
    await flushAll();
    expect(scope.allowsState('9')).toBe(true);
    expect(scope.allowsState('7')).toBe(false);
    expect(scope.allowsLevel('silver')).toBe(true);
    expect(scope.allowsLevel('Gold')).toBe(false);
  });

  it('asks nothing for an agency or an assessor, and narrows nothing', async () => {
    signIn(StaffRole.Agency);
    const scope = TestBed.inject(LoginScopeService);
    TestBed.tick();
    await flushAll();
    http.expectNone(LOGIN_SCOPE_API);
    expect(scope.allowsState('7')).toBe(true);
    expect(scope.allowsLevel('Gold')).toBe(true);
  });

  it('reads an agency sub-user\'s scope (its own states)', async () => {
    signIn(StaffRole.Agency, 'SUB1');
    const scope = TestBed.inject(LoginScopeService);
    TestBed.tick();
    http.expectOne(LOGIN_SCOPE_API).flush({ states: [], levels: [], sector: null });
    await flushAll();
    expect(scope.allowsState('7')).toBe(true);
  });

  it('the list filter bar offers only the scope\'s states and levels', async () => {
    STATES.splice(0, STATES.length, { value: '7', label: 'DELHI' }, { value: '9', label: 'UTTAR PRADESH' });
    signIn(StaffRole.SuperAdmin);
    const fixture = TestBed.createComponent(ListFiltersBar);
    fixture.componentRef.setInput('filter', {});
    fixture.detectChanges();
    TestBed.tick();
    http.expectOne(LOGIN_SCOPE_API).flush({ states: ['9'], levels: ['Gold'], sector: null });
    await flushAll();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    const options = (id: string) => [...el.querySelectorAll(`#${id} option`)].map((o) => (o as HTMLOptionElement).value).filter(Boolean);
    expect(options('f-state')).toEqual(['9']);
    expect(options('f-cert')).toEqual(['Gold']);
  });
});
