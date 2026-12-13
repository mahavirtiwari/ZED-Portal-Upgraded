import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { DATA_HEALTH_API, DataHealthPage, HealthItem, HealthSummary, MSME_APP } from './data-health';
import { TEST_RECORD_API } from './test-record-tick';

const item = (over: Partial<HealthItem>): HealthItem => ({
  kind: 'login', id: 'X', name: 'X', sub: null, problem: 'noType', value: null, hint: null, fixRoute: null, fixBy: null, isTest: false, roleId: 3, ...over,
});

const summary = (): HealthSummary => ({
  testLogins: 1, testPos: 0, checkedOn: '2026-12-05T10:00:00Z',
  checks: [
    { key: 'assessors', count: 1, more: false, error: false, items: [item({ id: 'ASR1', name: 'Ravi Kumar', fixBy: 'AGENCY1' })] },
    {
      key: 'emails', count: 1, more: false, error: false,
      items: [item({ id: 'OM1', name: 'Kashvi Suri', problem: 'emailName', value: 'kashvi.suir@qcin.org', hint: 'suri', fixRoute: '/staff/user-management', roleId: 17 })],
    },
    { key: 'tat', count: 0, more: false, error: false, items: [] },
    {
      key: 'test-data', count: 3, more: false, error: false,
      items: [
        item({ id: 'AGENCY7', name: 'fsdvsdg', problem: 'noVowels', roleId: 2, fixBy: 'MASTER1' }),
        item({ kind: 'po', id: '12', name: 'fsdvsdg', problem: 'noVowels', sub: 'Mahavir Agency · Silver · 2787', fixRoute: '/staff/expenditure', roleId: null }),
        item({ id: 'AGENCY8', name: 'Ticked Agency', problem: 'ticked', isTest: true, roleId: 2 }),
        item({ kind: 'document', id: '5', name: 'SAMPLE VIDEO', problem: 'testWord', fixRoute: '/staff/masters/documents', isTest: null, roleId: null }),
      ],
    },
    { key: 'units', count: 3, more: true, error: false, items: [item({ kind: 'unit', id: 'ZEDMSME000001', name: 'Unit 1', problem: 'noDistrict', fixBy: MSME_APP, isTest: null, roleId: null })] },
    { key: 'pos', count: 0, more: false, error: true, items: [] },
  ],
});

describe('DataHealthPage', () => {
  let fixture: ComponentFixture<DataHealthPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const card = (key: string) => el.querySelector(`[data-check="${key}"]`) as HTMLElement;
  const drawerRows = () => [...document.querySelectorAll('#data-health-drawer tbody tr[data-item]')] as HTMLElement[];

  async function open(key: string) {
    (el.querySelector(`[data-open="${key}"]`) as HTMLButtonElement).click();
    await settle();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DataHealthPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    TestBed.inject(AuthService).setUser({ userId: 'ADMIN1', userName: 'Admin', roleId: 1, role: 'Admin', subRoles: [] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(DataHealthPage);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(DATA_HEALTH_API).flush(summary());
    await settle();
  });

  afterEach(() => http.verify());

  it('shows each check with its count and the total', () => {
    expect(el.querySelectorAll('[data-check]').length).toBe(6);
    expect(card('assessors').querySelector('.dh-count')!.textContent!.trim()).toBe('1');
    expect(card('assessors').classList).toContain('is-bad');
    expect(card('tat').querySelector('.chip')!.textContent!.trim()).toBe('All clear');
    expect(card('pos').querySelector('.dh-count')!.textContent!.trim()).toBe('—');
    expect(card('pos').querySelector('.chip')!.textContent!.trim()).toBe('Not checked');
    expect((card('tat').querySelector('[data-open]') as HTMLButtonElement).disabled).toBe(true);
    expect(el.querySelector('.dh-total')!.textContent).toContain('8 record(s) need attention.');
    expect(el.querySelector('.dh-status')!.textContent).toContain('1 login(s), 0 purchase order(s)');
  });

  it('lists a check in the side panel with what looks wrong and where it is fixed', async () => {
    await open('emails');
    const [row] = drawerRows();
    expect(row.textContent).toContain('Kashvi Suri');
    expect(row.textContent).toContain('Does not match the name: did you mean "suri"?');
    expect(row.textContent).toContain('kashvi.suir@qcin.org');
    expect(row.querySelector('a')!.getAttribute('href')).toBe('/staff/user-management');
  });

  it('names who fixes it when it is not an Admin screen', async () => {
    await open('units');
    expect(document.querySelector('#data-health-drawer')!.textContent).toContain('3 in all; the latest 1 are listed');
    expect(drawerRows()[0].textContent).toContain('The unit, in the ZED MSME app');
    expect(drawerRows()[0].querySelector('[data-test-record]')).toBeNull();
  });

  it('searches the list', async () => {
    await open('test-data');
    expect(drawerRows().length).toBe(4);
    const search = document.querySelector('#data-health-drawer input[type="search"]') as HTMLInputElement;
    search.value = 'mahavir';
    search.dispatchEvent(new Event('input'));
    await settle();
    expect(drawerRows().map((r) => r.dataset['item'])).toEqual(['po:12']);
  });

  it('ticks a login as a test record from the list and the counts follow', async () => {
    await open('test-data');
    const row = drawerRows().find((r) => r.dataset['item'] === 'login:AGENCY7')!;
    expect(drawerRows().find((r) => r.dataset['item'] === 'document:5')!.querySelector('[data-test-record]')).toBeNull();
    (row.querySelector('[data-test-record]') as HTMLInputElement).click();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === TEST_RECORD_API);
    expect(put.request.body).toEqual({ kind: 'user', id: 'AGENCY7', isTest: true, portal: 'main' });
    put.flush({ message: 'Ticked as a test record' });
    await settle();
    expect(card('test-data').querySelector('.dh-count')!.textContent!.trim()).toBe('2');
    expect(el.querySelector('.dh-status')!.textContent).toContain('2 login(s)');
    expect(drawerRows().find((r) => r.dataset['item'] === 'login:AGENCY7')!.classList).toContain('is-test');
  });

  it('checks again', async () => {
    (el.querySelector('[data-health-refresh]') as HTMLButtonElement).click();
    http.expectOne(DATA_HEALTH_API).flush({ ...summary(), checks: [] });
    await settle();
    expect(el.querySelector('.dh-total')!.textContent).toContain('Nothing needs attention.');
  });
});
