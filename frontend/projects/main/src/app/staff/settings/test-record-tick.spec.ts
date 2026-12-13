import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { AuthService } from '@zed/shared';
import { AdminPortalService } from '../admin-portal';
import { TEST_RECORD_API, TestRecordTick } from './test-record-tick';

describe('TestRecordTick', () => {
  let fixture: ComponentFixture<TestRecordTick>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function create(roleId: number, inputs: Record<string, unknown>) {
    await TestBed.configureTestingModule({ imports: [TestRecordTick], providers: [provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    TestBed.inject(AuthService).setUser({ userId: 'U1', userName: 'U', roleId, role: roleId === 1 ? 'Admin' : 'MasterAdmin', subRoles: [] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(TestRecordTick);
    for (const [k, v] of Object.entries(inputs)) fixture.componentRef.setInput(k, v);
    el = fixture.nativeElement;
    await settle();
  }

  const box = () => el.querySelector('input[type="checkbox"]') as HTMLInputElement | null;

  afterEach(() => http.verify());

  it('reads the stored value when none is given, then saves the tick', async () => {
    await create(1, { kind: 'user', id: 'AGENCY9' });
    http.expectOne((r) => r.url === TEST_RECORD_API && r.params.get('kind') === 'user' && r.params.get('id') === 'AGENCY9').flush({ found: true, isTest: false });
    await settle();
    expect(box()!.checked).toBe(false);
    expect(box()!.disabled).toBe(false);
    const changed: boolean[] = [];
    fixture.componentInstance.changed.subscribe((v) => changed.push(v));

    box()!.click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === TEST_RECORD_API);
    expect(put.request.body).toEqual({ kind: 'user', id: 'AGENCY9', isTest: true, portal: 'main' });
    put.flush({ message: 'Ticked as a test record' });
    await settle();
    expect(changed).toEqual([true]);
    expect(el.querySelector('.trt')!.classList).toContain('on');
  });

  it('goes back to the stored value when the save fails', async () => {
    await create(1, { kind: 'po', id: 12, value: true, compact: true });
    expect(box()!.checked).toBe(true);
    expect(el.querySelector('small')).toBeNull();
    box()!.click();
    http.expectOne((r) => r.method === 'PUT').flush({ title: 'The tick could not be saved.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(box()!.checked).toBe(true);
  });

  it('is shown to the Admin only', async () => {
    await create(7, { kind: 'po', id: 12, value: false });
    expect(box()).toBeNull();
  });

  // 2026-12-13 (Admin audit follow-up): the Consultancy portal's logins too (written from main); none on Surveillance.
  it('on the portal switch screens, on main and the Consultancy portal', async () => {
    await create(1, { kind: 'user', id: 'AGENCY9', value: false, followPortal: true });
    expect(box()).toBeTruthy();
    const portals = TestBed.inject(AdminPortalService);
    try {
      portals.current.set('consultancy');
      await settle();
      box()!.click();
      const put = http.expectOne((r) => r.method === 'PUT' && r.url === TEST_RECORD_API);
      expect(put.request.body).toEqual({ kind: 'user', id: 'AGENCY9', isTest: true, portal: 'consultancy' });
      put.flush({ message: 'Ticked' });
      await settle();
      portals.current.set('surveillance');
      await settle();
      expect(box()).toBeNull();
    } finally {
      portals.current.set('main');
    }
  });

  it('reads a Consultancy PO from the Consultancy portal', async () => {
    await create(1, { kind: 'po', id: 7, portal: 'consultancy' });
    http.expectOne((r) => r.url === TEST_RECORD_API && r.params.get('portal') === 'consultancy' && r.params.get('id') === '7').flush({ found: true, isTest: true });
    await settle();
    expect(box()!.checked).toBe(true);
  });
});
