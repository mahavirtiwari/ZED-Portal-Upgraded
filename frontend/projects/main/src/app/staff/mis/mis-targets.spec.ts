import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { ConfirmService } from '../confirm-dialog';
import { MisMyResponse, MisMyTargetsPage } from './mis-my-targets';
import { MisTargetsPage, MisTargetsResponse } from './mis-targets';
import { MIS_MY_API, MIS_TARGETS_API, MisHistory, MisScoreRow } from './mis.api';

/** 2026-12-03 (approved MIS module): Admin → MIS Targets and an owner's My Targets (the values and notes panel they share). */
describe('MIS targets', () => {
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (root: Element, text: string) => [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  const type = (root: Element, selector: string, value: string) => {
    const box = root.querySelector(selector) as HTMLInputElement | HTMLSelectElement;
    box.value = value;
    box.dispatchEvent(new Event(box.tagName === 'SELECT' ? 'change' : 'input'));
  };

  const thisMonth = () => {
    const d = new Date();
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`;
  };
  const fyNow = () => (new Date().getMonth() >= 3 ? new Date().getFullYear() : new Date().getFullYear() - 1);

  const page = (over: Partial<MisTargetsResponse> = {}): MisTargetsResponse => ({
    goals: [{ goalId: 1, code: 'GROW', name: 'Grow the base', sortOrder: 1, isActive: true }],
    indicators: [
      { indicatorId: 10, goalId: 1, code: 'REG', name: 'Registrations', kind: 'System', measure: 'registrations', unit: 'Count', targetScope: 'State', ownerId: 5,
        ownerName: 'Asha Rao', greenAt: 100, amberAt: 80, sortOrder: 1, isActive: true },
      { indicatorId: 11, goalId: 1, code: 'EVENTS', name: 'Awareness events', kind: 'Owner', measure: null, unit: 'Count', targetScope: 'National', ownerId: 6,
        ownerName: 'Ravi Kumar', greenAt: 95, amberAt: 70, sortOrder: 2, isActive: true },
    ],
    owners: [
      { ownerId: 5, userId: 'SC_UP', name: 'Asha Rao', designation: 'Director', email: 'asha@zed.test', mobileNo: '9876543210', isActive: true, indicators: 1 },
      { ownerId: 6, userId: null, name: 'Ravi Kumar', designation: null, email: 'ravi@zed.test', mobileNo: null, isActive: true, indicators: 1 },
    ],
    measures: [{ code: 'registrations', name: 'Registrations', unit: 'Count', counts: 'MSMEs registered' }],
    users: [{ userId: 'MIN1', userName: 'Ministry One', roleId: 8, email: 'min@zed.test', mobileNo: '9000000001' }],
    states: [{ code: '9', name: 'UTTAR PRADESH' }, { code: '27', name: 'MAHARASHTRA' }],
    settings: { monthlyMail: false, freezeDay: 1 },
    snapshots: [{ monthStart: '2026-10-01T00:00:00', frozenOn: '2026-11-01T01:15:00', frozenBy: 'Zed.Jobs', mailedOn: null }],
    freezableMonths: ['2026-11', '2026-09'],
    fys: [2024, 2025, 2026, 2027],
    currentFy: fyNow(),
    isAdmin: true,
    ...over,
  });

  const history = (over: Partial<MisHistory> = {}): MisHistory => ({ entries: [], notes: [], frozenMonths: [], ...over });

  describe('Admin → MIS Targets', () => {
    let fixture: ComponentFixture<MisTargetsPage>;

    async function open(response = page()) {
      await TestBed.configureTestingModule({ imports: [MisTargetsPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
      fixture = TestBed.createComponent(MisTargetsPage);
      http = TestBed.inject(HttpTestingController);
      el = fixture.nativeElement;
      await settle(fixture);
      http.expectOne(MIS_TARGETS_API).flush(response);
      await settle(fixture);
    }

    afterEach(() => http.verify());

    it('lists the indicators under their goals and adds an owner without a login in the right panel', async () => {
      await open();
      const reg = el.querySelector('[data-indicator="REG"]') as HTMLElement;
      expect(reg.textContent).toContain('Counted by the portal');
      expect(reg.textContent).toContain('Per state');
      expect(reg.textContent).toContain('Asha Rao');
      expect(el.querySelector('[data-indicator="EVENTS"] .mx-ragbar')!.getAttribute('title')).toBe('Green from 95% · amber from 70%');
      expect(el.querySelector('[data-indicator="EVENTS"]')!.textContent).toContain('Higher is better');

      (el.querySelector('[data-tab="owners"]') as HTMLButtonElement).click();
      await settle(fixture);
      // Contacts in full on a signed-in page.
      expect(el.querySelector('[data-owner="5"]')!.textContent).toContain('9876543210');
      expect(el.querySelector('[data-owner="6"]')!.textContent).toContain('No login');
      button(el, 'Add owner').click();
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-edit"]') as HTMLElement;
      expect(drawer.querySelector('h3')!.textContent).toBe('Add owner');
      type(drawer, '#mf-oname', 'Meena Iyer');
      type(drawer, '#mf-email', 'meena@zed.test');
      type(drawer, '#mf-mobile', '9123456780');
      await settle(fixture);
      button(drawer, 'Save').click();
      await settle(fixture);
      const post = http.expectOne(`${MIS_TARGETS_API}/owners`);
      expect(post.request.body).toEqual({ userId: null, name: 'Meena Iyer', designation: null, email: 'meena@zed.test', mobileNo: '9123456780', isActive: true });
      post.flush({ message: 'Owner saved.' });
      await settle(fixture);
      http.expectOne(MIS_TARGETS_API).flush(page());
      await settle(fixture);
      expect(el.querySelector('[data-drawer="mis-edit"]')).toBeNull();
      expect(el.textContent).toContain('Owner saved.');
    });

    it('edits an indicator: counted by the portal sends the measure, entered by the owner the unit', async () => {
      await open();
      button(el.querySelector('[data-indicator="EVENTS"]')!, 'Edit').click();
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-edit"]') as HTMLElement;
      expect(drawer.querySelector('#mf-measure')).toBeNull();
      button(drawer, 'Save').click();
      await settle(fixture);
      const put = http.expectOne(`${MIS_TARGETS_API}/indicators/11`);
      expect(put.request.body).toEqual(expect.objectContaining({ goalId: 1, code: 'EVENTS', kind: 'Owner', measure: null, unit: 'Count', targetScope: 'National', ownerId: 6, greenAt: 95, amberAt: 70 }));
      put.flush({ message: 'Indicator saved.' }, { status: 400, statusText: 'Bad Request' });
      await settle(fixture);
      expect(el.querySelector('[data-drawer="mis-edit"]')).not.toBeNull();
    });

    it('sets a state\'s target split by quarter in the targets panel', async () => {
      await open();
      button(el.querySelector('[data-indicator="REG"]')!, 'Targets').click();
      await settle(fixture);
      const get = http.expectOne((r) => r.url === `${MIS_TARGETS_API}/targets/10`);
      expect(get.request.params.get('fy')).toBe(String(fyNow()));
      get.flush({ indicatorId: 10, fyStart: fyNow(), targetScope: 'State', states: [{ stateCode: '27', stateName: 'MAHARASHTRA', split: 'Year', values: [500], year: 500 }] });
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-targets"]') as HTMLElement;
      expect(drawer.querySelector('[data-target="27"]')!.textContent).toContain('500');
      type(drawer, '#mt-state', '9');
      (drawer.querySelectorAll('input[name="mt-split"]')[1] as HTMLInputElement).click();
      await settle(fixture);
      ['100', '200', '300', '400'].forEach((v, i) => type(drawer, `#mt-v${i}`, v));
      await settle(fixture);
      expect(drawer.textContent).toContain('Year total: 1,000');
      button(drawer, 'Save target').click();
      await settle(fixture);
      const put = http.expectOne(`${MIS_TARGETS_API}/targets/10`);
      expect(put.request.body).toEqual({ fyStart: fyNow(), stateCode: '9', split: 'Quarter', values: [100, 200, 300, 400] });
      put.flush({ message: 'Target saved.' });
      await settle(fixture);
      http.expectOne((r) => r.url === `${MIS_TARGETS_API}/targets/10`).flush({ indicatorId: 10, fyStart: fyNow(), targetScope: 'State', states: [] });
      http.expectOne(MIS_TARGETS_API).flush(page());   // the page reloads: the Target column and the setup card
      await settle(fixture);
      expect(drawer.textContent).toContain('Target saved.');
    });

    it('enters a value for an owner without a login (multipart, the record says on behalf)', async () => {
      await open();
      button(el.querySelector('[data-indicator="EVENTS"]')!, 'Values and notes').click();
      await settle(fixture);
      http.expectOne((r) => r.url === `${MIS_TARGETS_API}/entries/11`).flush(history({
        entries: [{ entryId: 3, monthStart: '2026-04-01T00:00:00', stateCode: '', achieved: 2, remark: 'Two camps', proofName: 'camps.pdf', enteredBy: 'ADMIN1',
          enteredByName: 'Admin', onBehalf: true, enteredOn: '2026-05-02T10:00:00', frozen: true }],
        frozenMonths: ['2026-04-01T00:00:00'],
      }));
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-entries"]') as HTMLElement;
      expect(drawer.textContent).toContain('You are entering for the owner');
      const frozen = drawer.querySelector('[data-entry="2026-04:"]') as HTMLElement;
      expect(frozen.textContent).toContain('Frozen');
      expect(frozen.textContent).toContain('for the owner');
      expect(button(frozen, 'Remove')).toBeUndefined();
      type(drawer, '#me-achieved', '5');
      type(drawer, '#me-remark', 'Five camps');
      await settle(fixture);
      button(drawer, 'Save value').click();
      await settle(fixture);
      const put = http.expectOne(`${MIS_TARGETS_API}/entries/11`);
      const form = put.request.body as FormData;
      expect(form.get('month')).toBe(thisMonth());
      expect(form.get('achieved')).toBe('5');
      expect(form.get('remark')).toBe('Five camps');
      expect(form.get('stateCode')).toBe('');
      put.flush({ message: 'Value saved.' });
      await settle(fixture);
      http.expectOne((r) => r.url === `${MIS_TARGETS_API}/entries/11`).flush(history());
      await settle(fixture);
      expect(drawer.textContent).toContain('Value saved.');
    });

    it('lets the Admin switch the monthly mail on and freeze a past month', async () => {
      await open();
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      (el.querySelector('[data-tab="snapshots"]') as HTMLButtonElement).click();
      await settle(fixture);
      http.expectOne(`${MIS_TARGETS_API}/owner-links`).flush({
        settings: { enabled: false, day: 25, days: 14 }, canChangeSettings: true, currentMonth: '2026-12-01T00:00:00', links: [], owners: [],
      });
      await settle(fixture);
      expect(el.querySelector('[data-snapshot="2026-10"]')!.textContent).toContain('Zed.Jobs');
      (el.querySelector('input[name="mt-mail"]') as HTMLInputElement).click();
      type(el, '#mt-day', '5');
      await settle(fixture);
      button(el, 'Save settings').click();
      await settle(fixture);
      const put = http.expectOne(`${MIS_TARGETS_API}/settings`);
      expect(put.request.body).toEqual({ monthlyMail: true, freezeDay: 5 });
      put.flush({ message: 'Settings saved.' });
      await settle(fixture);
      http.expectOne(MIS_TARGETS_API).flush(page({ settings: { monthlyMail: true, freezeDay: 5 } }));
      await settle(fixture);

      button(el.querySelector('[data-freeze]')!, 'Freeze now').click();
      await settle(fixture);
      const post = http.expectOne(`${MIS_TARGETS_API}/freeze`);
      expect(post.request.body).toEqual({ month: '2026-11' });
      post.flush({ message: 'Nov 2026 frozen: 40 figure(s) kept.' });
      await settle(fixture);
      http.expectOne(MIS_TARGETS_API).flush(page());
      await settle(fixture);
      expect(el.textContent).toContain('Nov 2026 frozen');
    });

    it('shows the setup checklist until all is done, each item opening its tab', async () => {
      await open(page({ targetsSet: [{ fyStart: fyNow(), withTarget: 1, indicators: 2 }], settings: { monthlyMail: false, freezeDay: 1, freezeDaySet: false } }));
      const strip = el.querySelector('[data-setup]') as HTMLElement;
      expect(strip.querySelector('[data-step="targets"]')!.textContent).toContain('Targets set: 1 of 2 indicators');
      expect(strip.querySelector('[data-step="owners"]')!.classList).toContain('done');
      expect(strip.querySelector('[data-step="freezeDay"]')!.classList).not.toContain('done');
      expect(strip.querySelector('[data-step="frozen"]')!.classList).toContain('done');
      (strip.querySelector('[data-step="freezeDay"] button') as HTMLButtonElement).click();
      await settle(fixture);
      expect(el.querySelector('[data-settings]')).not.toBeNull();
      fixture.destroy();
      TestBed.resetTestingModule();
      await open(page({ targetsSet: [{ fyStart: fyNow(), withTarget: 2, indicators: 2 }], settings: { monthlyMail: false, freezeDay: 3, freezeDaySet: true } }));
      expect(el.querySelector('[data-setup]')).toBeNull();
    });

    it('saves only the changed rows of the targets grid, for the state picked and the split', async () => {
      await open();
      (el.querySelector('[data-tab="grid"]') as HTMLButtonElement).click();
      await settle(fixture);
      const grid = (state: string) => {
        const req = http.expectOne((r) => r.url === `${MIS_TARGETS_API}/grid`);
        expect(req.request.params.get('state')).toBe(state);
        return req;
      };
      const row = (over: object) => ({
        indicatorId: 11, code: 'EVENTS', name: 'Awareness events', goalId: 1, goalName: 'Grow the base', unit: 'Count', targetScope: 'National', direction: 'Higher',
        aggregate: 'Sum', editable: true, split: 'Year', values: [24], year: 24, ...over,
      });
      grid('').flush({ fyStart: fyNow(), stateCode: '', rows: [
        row({ indicatorId: 10, code: 'REG', name: 'Registrations', targetScope: 'State', editable: false, split: null, values: null, year: 180 }),
        row({}),
        row({ indicatorId: 12, code: 'DAYS', name: 'Days to certificate', unit: 'Days', direction: 'Lower', aggregate: 'Ratio', split: null, values: null, year: null }),
      ] });
      await settle(fixture);
      const g = el.querySelector('[data-grid]') as HTMLElement;
      expect(g.querySelector('[data-row="REG"]')!.classList).toContain('off');
      expect(g.querySelector('[data-row="REG"]')!.textContent).toContain('set per state');
      expect(g.querySelector('[data-row="DAYS"]')!.textContent).toContain('Lower is better');

      // By quarter: the year of 24 is spread; a share's quarters are averaged.
      (g.querySelectorAll('input[name="tg-split"]')[1] as HTMLInputElement).click();
      await settle(fixture);
      const cells = (code: string) => [...g.querySelectorAll(`[data-row="${code}"] input`)] as HTMLInputElement[];
      expect(cells('EVENTS').map((c) => c.value)).toEqual(['6', '6', '6', '6']);
      ['40', '44', '48', '52'].forEach((v, i) => { cells('DAYS')[i].value = v; cells('DAYS')[i].dispatchEvent(new Event('input')); });
      await settle(fixture);
      expect(g.querySelector('[data-row="DAYS"] .tg-year')!.textContent).toContain('46 days');
      expect(button(g, 'Save 1 changed').disabled).toBe(false);
      button(g, 'Save 1 changed').click();
      await settle(fixture);
      const put = http.expectOne(`${MIS_TARGETS_API}/grid`);
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ fyStart: fyNow(), stateCode: '', split: 'Quarter', rows: [{ indicatorId: 12, values: [40, 44, 48, 52] }] });
      put.flush({ message: '1 target saved.' });
      await settle(fixture);
      grid('').flush({ fyStart: fyNow(), stateCode: '', rows: [row({})] });
      await settle(fixture);
      http.expectOne(MIS_TARGETS_API).flush(page());
      await settle(fixture);
      expect(el.textContent).toContain('1 target saved.');
    });

    it('turns the RAG limits when an indicator is made lower is better', async () => {
      await open();
      button(el.querySelector('[data-indicator="REG"]')!, 'Edit').click();
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-edit"]') as HTMLElement;
      (drawer.querySelector('input[name="mf-direction"][value="Lower"]') as HTMLInputElement).click();
      await settle(fixture);
      expect(drawer.textContent).toContain('Green up to (%)');
      expect(drawer.textContent).toContain('Above amber is red.');
      button(drawer, 'Save').click();
      await settle(fixture);
      const put = http.expectOne(`${MIS_TARGETS_API}/indicators/10`);
      expect(put.request.body).toEqual(expect.objectContaining({ direction: 'Lower', greenAt: 100, amberAt: 120 }));
      put.flush({ message: 'Indicator saved.' });
      await settle(fixture);
      http.expectOne(MIS_TARGETS_API).flush(page());
      await settle(fixture);
    });

    it('opens "Upload targets (Excel)" on the targets upload with the year picked', async () => {
      await open();
      button(el, 'Upload targets (Excel)').click();
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-upload"]') as HTMLElement;
      expect(drawer.querySelector('h3')!.textContent).toBe('Upload targets');
      expect(drawer.querySelector('#mu-fy')).not.toBeNull();
      button(drawer, 'Download template').click();
      await settle(fixture);
      const get = http.expectOne((r) => r.url === `${MIS_TARGETS_API}/targets-upload/template`);
      expect(get.request.params.get('fy')).toBe(String(fyNow()));
      get.flush(new Blob());
      await settle(fixture);
    });

    it('shows no settings to an editor who is not the Admin', async () => {
      await open(page({ isAdmin: false }));
      (el.querySelector('[data-tab="snapshots"]') as HTMLButtonElement).click();
      await settle(fixture);
      // 2026-12-05 (0141): the owner links under the snapshots; their settings are the Admin's only.
      http.expectOne(`${MIS_TARGETS_API}/owner-links`).flush({
        settings: { enabled: true, day: 25, days: 14 }, canChangeSettings: false, currentMonth: '2026-12-01T00:00:00', links: [],
        owners: [{ ownerId: 6, name: 'Ravi Kumar', email: 'ravi@zed.test', sentThisMonth: false }],
      });
      await settle(fixture);
      expect((el.querySelector('#ol-day') as HTMLInputElement).disabled).toBe(true);
      expect(el.textContent).toContain('Ravi Kumar');
      expect(el.querySelector('[data-settings]')).toBeNull();
      expect(el.querySelector('[data-freeze]')).toBeNull();
      expect(el.querySelector('[data-snapshot="2026-10"]')).not.toBeNull();
    });
  });

  describe('My Targets', () => {
    let fixture: ComponentFixture<MisMyTargetsPage>;

    const score = (over: Partial<MisScoreRow>): MisScoreRow => ({
      indicatorId: 11, code: 'EVENTS', name: 'Awareness events', goalId: 1, goalName: 'Reach', kind: 'Owner', unit: 'Count', measure: null, targetScope: 'National',
      ownerId: 6, ownerName: 'Ravi Kumar', greenAt: 100, amberAt: 80, target: 24, achieved: 10, percent: 41.7, rag: 'red', trend: [], projected: 15,
      projectedPercent: 62.5, projectedRag: 'red', frozen: false, unavailable: false, ...over,
    });

    const mine = (): MisMyResponse => ({
      owner: { ownerId: 6, name: 'Ravi Kumar', designation: 'Deputy Director', email: 'ravi@zed.test', mobileNo: null },
      fyStart: fyNow(), fyLabel: 'FY', fys: [fyNow() - 1, fyNow()],
      indicators: [
        { score: score({}), history: history({ notes: [{ noteId: 1, indicatorId: 11, monthStart: '2026-05-01T00:00:00', note: 'Rains', action: null, enteredBy: 'OWN', enteredByName: null, onBehalf: false, enteredOn: '2026-06-01T00:00:00' }] }) },
        { score: score({ indicatorId: 10, code: 'REG', name: 'Registrations', kind: 'System', rag: 'green' }), history: history() },
      ],
      states: [], unavailable: [],
    });

    afterEach(() => http.verify());

    it('lists the owner\'s indicators and saves a monthly note from the right panel', async () => {
      await TestBed.configureTestingModule({ imports: [MisMyTargetsPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
      fixture = TestBed.createComponent(MisMyTargetsPage);
      http = TestBed.inject(HttpTestingController);
      el = fixture.nativeElement;
      await settle(fixture);
      http.expectOne(MIS_MY_API).flush(mine());
      await settle(fixture);
      http.expectOne(`${MIS_MY_API}/actions`).flush([]);
      await settle(fixture);
      expect(el.textContent).toContain('No action items are given to you');
      const events = el.querySelector('[data-indicator="EVENTS"]') as HTMLElement;
      expect(events.textContent).toContain('41.7%');
      expect(events.textContent).toContain('Rains');
      expect(el.textContent).toContain('Ravi Kumar · Deputy Director');

      button(el.querySelector('[data-indicator="REG"]')!, 'Notes').click();
      await settle(fixture);
      http.expectOne((r) => r.url === `${MIS_MY_API}/entries/10`).flush(history());
      await settle(fixture);
      const drawer = el.querySelector('[data-drawer="mis-entries"]') as HTMLElement;
      expect(drawer.querySelector('#me-achieved')).toBeNull();
      expect(drawer.textContent).not.toContain('You are entering for the owner');
      type(drawer, '#me-note', 'Two new camps');
      type(drawer, '#me-action', 'Visit the clusters');
      await settle(fixture);
      button(drawer, 'Save note').click();
      await settle(fixture);
      const put = http.expectOne(`${MIS_MY_API}/notes/10`);
      expect(put.request.body).toEqual({ month: thisMonth(), note: 'Two new camps', action: 'Visit the clusters' });
      put.flush({ message: 'Note saved.' });
      await settle(fixture);
      // The page reloads its figures (the year shown) and the panel its notes.
      http.expectOne((r) => r.url === MIS_MY_API && r.params.get('fy') === String(fyNow())).flush(mine());
      http.expectOne((r) => r.url === `${MIS_MY_API}/entries/10`).flush(history());
      await settle(fixture);
    });
  });
});
