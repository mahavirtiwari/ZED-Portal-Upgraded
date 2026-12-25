import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { INCENTIVE_TAT_API, TAT_API, TatPage, TatResponse } from './tat';
import { ToastService } from '../toast';
import { AdminPortalService, SWITCHED_APIS } from '../admin-portal';
import { ACCEPTANCE_API, AcceptanceSettings } from './tat-acceptance';
import { BANDS_API, BandsSettings } from './tat-bands';
import { INCENTIVE_OVERDUE_MAIL_API, OVERDUE_MAIL_API, OverdueMailSettings } from './tat-overdue-mail';

const overdue = (o: Partial<OverdueMailSettings> = {}): OverdueMailSettings =>
  ({ on: false, at: '09:00', defaultAt: '09:00', lastDay: null, overdueCases: 12, owners: 4, noEmail: 1, ...o });

/** 2026-11-18: Administration → TAT (Turnaround Time). */
describe('TatPage', () => {
  let fixture: ComponentFixture<TatPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (root: ParentNode, text: string) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;

  const chip = (label: string) => [...el.querySelectorAll<HTMLButtonElement>('.cf-chip')].find((b) => b.textContent!.trim().startsWith(label))!;

  const data = (): TatResponse => ({
    module: 'Assessment',
    levels: [{ code: 'Bronze', name: 'Bronze' }, { code: 'Silver', name: 'Silver' }],
    statuses: [
      { code: '5', name: 'Desktop assessment quality check', track: 'desktop', final: false, systemText: 'Quality Check' },
      { code: '15', name: 'Site assessment quality check', track: 'site', final: false, systemText: null },
      { code: '16', name: 'Certified', track: null, final: true, systemText: null },
    ],
    points: [
      { code: 'registered', name: 'Registration (application received)', kind: 'milestone', track: null },
      { code: '5', name: 'Desktop assessment quality check', kind: 'status', track: 'desktop' },
      { code: '15', name: 'Site assessment quality check', kind: 'status', track: 'site' },
      { code: '16', name: 'Certified', kind: 'status', track: null },
    ],
    days: { Silver: { '15': 3 } },
    relations: [{ id: 4, name: 'Registration to certification', certification: null, fromStatus: 'registered', toStatus: '16', days: 90, isActive: true, sortOrder: 1 }],
    suggestions: [
      { name: 'Registration to certification', fromStatus: 'registered', toStatus: '16', days: 90, added: true },
      { name: 'Site QC', fromStatus: '15', toStatus: '16', days: 5, added: false },
    ],
  });

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [TatPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    fixture = TestBed.createComponent(TatPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(TAT_API).flush(data());
    await settle();
    http.expectOne(ACCEPTANCE_API).flush(acceptance());
    http.expectOne(BANDS_API).flush(bands());
    http.expectOne(OVERDUE_MAIL_API).flush(overdue());
    await settle();
  });

  // 2026-12-05 (daily overdue mail): off until the Admin turns it on; the time of day; today's count.
  it('shows and saves the daily overdue mail', async () => {
    const card = el.querySelector('[data-overdue-mail]') as HTMLElement;
    expect(card.textContent).toContain('Daily overdue mail');
    expect(card.textContent).toContain('agency, assessor, consulting organisation and consultant');
    expect(card.querySelector('[data-overdue-now]')!.textContent).toContain('Past the TAT right now: 12. Holders who would get a mail today: 4.');
    expect(card.textContent).toContain('Holders without an e-mail on their login (no mail for them): 1.');
    expect(card.textContent).toContain('Not sent yet.');
    const on = card.querySelector('[data-overdue-on]') as HTMLInputElement;
    const at = card.querySelector('[data-overdue-at]') as HTMLInputElement;
    expect(on.checked).toBe(false);
    expect(at.value).toBe('09:00');
    on.click();
    at.value = '18:30';
    at.dispatchEvent(new Event('input'));
    await settle();
    (card.querySelector('[data-save-overdue]') as HTMLButtonElement).click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === OVERDUE_MAIL_API);
    expect(put.request.body).toEqual({ on: true, at: '18:30' });
    put.flush({ message: 'Daily overdue mail saved.' });
    await settle();
    http.expectOne(OVERDUE_MAIL_API).flush(overdue({ on: true, at: '18:30', lastDay: '2026-12-05' }));
    await settle();
    expect(card.textContent).toContain('Last sent on 5 Dec 2026.');
  });

  afterEach(() => http.verify());

  // 2026-12-25 (the user: "Keep option to disable or enable any status that will not be the part of the TAT dashboard").
  it('switches a status off the TAT dashboard at once, not a final one, and puts the switch back when refused', async () => {
    const box = (code: string) => el.querySelector(`[data-status="${code}"] .tat-on input`) as HTMLInputElement;
    expect(el.querySelector('[data-dashboard-note]')).not.toBeNull();
    expect([box('5').checked, box('15').checked]).toEqual([true, true]);
    expect(box('16')).toBeNull();
    box('5').click();
    await settle();
    let put = http.expectOne((r) => r.method === 'PUT' && r.url === `${TAT_API}/dashboard-statuses`);
    expect(put.request.body).toEqual({ status: '5', shown: false });
    put.flush({ message: 'Saved.', offDashboard: ['5'] });
    await settle();
    expect(box('5').checked).toBe(false);
    box('15').click();
    await settle();
    put = http.expectOne((r) => r.method === 'PUT' && r.url === `${TAT_API}/dashboard-statuses`);
    put.flush({ message: 'No' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(box('15').checked).toBe(true);
  });

  const bands = (): BandsSettings => ({ minChecks: 10, withinBelow: 20, breachingFrom: 50, defaultMinChecks: 10, defaultWithinBelow: 20, defaultBreachingFrom: 50, maxMinChecks: 1000 });

  // 2026-12-05 (TAT console views): the limits of the TAT dashboard's agency ranking, on the main portal.
  it('shows and saves the agency rating bands, the Breaching limit above the Within limit', async () => {
    const card = el.querySelector('[data-agency-bands]') as HTMLElement;
    expect(card.textContent).toContain('Agency rating bands');
    const input = (k: string) => card.querySelector(`[data-band-${k}]`) as HTMLInputElement;
    expect([input('within').value, input('breaching').value, input('min').value]).toEqual(['20', '50', '10']);
    const save = card.querySelector('[data-save-bands]') as HTMLButtonElement;
    expect(save.disabled).toBe(true);
    const error = vi.spyOn(TestBed.inject(ToastService), 'error');

    input('breaching').value = '20';
    input('breaching').dispatchEvent(new Event('input'));
    await settle();
    save.click();
    await settle();
    http.expectNone(BANDS_API);
    expect(error).toHaveBeenCalled();

    input('breaching').value = '40';
    input('breaching').dispatchEvent(new Event('input'));
    input('min').value = '6';
    input('min').dispatchEvent(new Event('input'));
    await settle();
    save.click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === BANDS_API);
    expect(put.request.body).toEqual({ minChecks: 6, withinBelow: 20, breachingFrom: 40 });
    put.flush({ message: 'Agency rating bands saved.' });
    await settle();
    http.expectOne(BANDS_API).flush({ ...bands(), minChecks: 6, breachingFrom: 40 });
    await settle();
    expect(input('min').value).toBe('6');
  });

  const acceptance = (): AcceptanceSettings => ({
    autoReallot: true, startedOn: '2026-12-04T08:48:24', defaultDays: 3, maxDays: 30,
    levels: [{ code: 'Bronze', name: 'Bronze', days: null }, { code: 'Silver', name: 'Silver', days: 5 }],
  });

  it('is switched per portal (Assessment, Handholding, Surveillance)', () => {
    expect(SWITCHED_APIS.find((a) => a.prefix === TAT_API)?.portals).toEqual(['main', 'consultancy', 'surveillance']);
  });

  // 2026-12-04 (agency acceptance window): the days per level to accept or reject an allotment, and the automatic re-allotment switch.
  it('shows and saves the agency acceptance window (blank = the default days)', async () => {
    const card = el.querySelector('[data-acceptance-window]') as HTMLElement;
    expect(card.textContent).toContain('Agency acceptance window');
    expect(card.textContent).toContain('Units allotted before 4 Dec 2026');
    const days = (code: string) => card.querySelector(`tr[data-level="${code}"] input`) as HTMLInputElement;
    expect(days('Bronze').value).toBe('');
    expect(days('Bronze').placeholder).toBe('3 (default)');
    expect(days('Silver').value).toBe('5');
    expect((card.querySelector('[data-auto-reallot]') as HTMLInputElement).checked).toBe(true);
    const save = card.querySelector('[data-save-acceptance]') as HTMLButtonElement;
    expect(save.disabled).toBe(true);

    days('Bronze').value = '31';
    days('Bronze').dispatchEvent(new Event('input'));
    await settle();
    save.click();
    await settle();
    http.expectNone(ACCEPTANCE_API);   // over the 30 days: refused before the call

    days('Bronze').value = '2';
    days('Bronze').dispatchEvent(new Event('input'));
    const auto = card.querySelector('[data-auto-reallot]') as HTMLInputElement;
    auto.click();
    await settle();
    save.click();
    await settle();
    const put = http.expectOne((r) => r.method === 'PUT' && r.url === ACCEPTANCE_API);
    expect(put.request.body).toEqual({ autoReallot: false, levels: [{ code: 'Bronze', days: 2 }, { code: 'Silver', days: 5 }] });
    put.flush({ message: 'Agency acceptance window saved.' });
    await settle();
    http.expectOne(ACCEPTANCE_API).flush({ ...acceptance(), autoReallot: false });
    await settle();
  });

  // 2026-12-08 (STATUS-NAMESv2): main's levels give their flow, and the statuses of the level shown are named by it.
  it('names the statuses by the flow of the level shown', async () => {
    const page = fixture.componentInstance as unknown as { data: { set(v: TatResponse): void } };
    page.data.set({ ...data(), levels: [{ code: 'Bronze', name: 'Bronze', flow: 'Desktop' }, { code: 'Silver', name: 'Silver', flow: 'DesktopRemote' }] });
    await settle();
    const names = () => [...el.querySelector('.tat-table')!.querySelectorAll('tbody tr td:first-child b')].map((b) => b.textContent!.trim());
    expect(names()).toEqual(['Desktop assessment done', 'Quality check (SA) pending', 'Certified']);
    chip('Silver').click();
    await settle();
    expect(names()).toEqual(['Quality check (DV) pending', 'Quality check (RA) pending', 'Certified']);
  });

  it('lists every status per level with its days; a final status takes none', async () => {
    const days = (code: string) => el.querySelector(`tr[data-status="${code}"] input`) as HTMLInputElement | null;
    expect(el.textContent).toContain('Days allowed per status · Assessment');
    expect(days('15')!.value).toBe('');   // Bronze first: nothing set
    expect(days('16')).toBeNull();
    expect(el.querySelector('tr[data-status="16"]')!.textContent).toContain('Final status');
    expect(el.querySelector('tr[data-status="5"]')!.textContent).not.toContain('Quality Check'.repeat(2));

    chip('Silver').click();   // the level chip shows how many statuses have days
    expect(chip('Silver').textContent!.replace(/\s+/g, ' ').trim()).toBe('Silver 1');
    await settle();
    expect(days('15')!.value).toBe('3');
  });

  it('shows one section at a time, the days by stage with a summary, and discards edits', async () => {
    // 2026-12-09 (the user: "Please improve the design of this page").
    const tabs = [...el.querySelectorAll('[role=tab]')].map((b) => b.textContent!.replace(/\s+/g, ' ').trim());
    expect(tabs).toEqual(['Days per status', 'Relations 1', 'Agency acceptance', 'Agency rating bands', 'Daily overdue mail']);
    const shown = (sel: string) => !(el.querySelector(sel)!.closest('[hidden]'));
    expect(shown('tr[data-status="5"]')).toBe(true);
    expect(shown('tr[data-id="4"]')).toBe(false);
    button(el, 'Relations 1').click();
    await settle();
    expect(shown('tr[data-id="4"]')).toBe(true);
    expect(shown('tr[data-status="5"]')).toBe(false);
    expect(el.querySelector('tr[data-id="4"]')!.textContent).toContain('Registration (application received) → Certified');
    [...el.querySelectorAll<HTMLButtonElement>('[role=tab]')][0].click();
    await settle();

    chip('Silver').click();
    await settle();
    const groups = () => [...el.querySelectorAll('.tat-group')].map((g) => g.textContent!.replace(/\s+/g, ' ').trim());
    expect(groups()).toEqual(['Desktop stage', 'Site stage 3 days in all', 'Final statuses (no TAT)']);
    const kpis = () => [...el.querySelectorAll('.tat-kpis dd')].map((d) => d.textContent!.replace(/\s+/g, ' ').trim());
    expect(kpis()).toEqual(['1 of 2', '3', '3 days Site assessment quality check']);
    const input = el.querySelector('tr[data-status="5"] input') as HTMLInputElement;
    input.value = '9';
    input.dispatchEvent(new Event('input'));
    await settle();
    expect(el.querySelector('.tat-foot')!.textContent).toContain('Unsaved changes for Silver');
    expect(el.querySelector('tr[data-status="5"] .tat-input.changed')).not.toBeNull();
    expect(kpis()[2]).toContain('9 days');
    button(el, 'Discard').click();
    await settle();
    expect(button(el, 'Save days').disabled).toBe(true);
    expect((el.querySelector('tr[data-status="5"] input') as HTMLInputElement).value).toBe('');
  });

  // 2026-12-13 (Admin audit follow-up): no blank tab — the rating bands on main only. 2026-12-15 (0179): the CO acceptance on Consultancy.
  it('shows the agency tabs only where their cards show', async () => {
    const portals = TestBed.inject(AdminPortalService);
    try {
      for (const [portal, tabs] of [
        ['consultancy', ['Days per status', 'Relations 1', 'CO acceptance', 'Daily overdue mail']],
        ['surveillance', ['Days per status', 'Relations 1', 'Agency acceptance', 'Daily overdue mail']],
      ] as const) {
        portals.select(portal);
        const f = TestBed.createComponent(TatPage);
        const step = async () => { f.detectChanges(); await new Promise((r) => setTimeout(r)); await f.whenStable(); f.detectChanges(); };
        await step();
        http.expectOne(TAT_API).flush(data());
        await step();
        http.expectOne(ACCEPTANCE_API).flush(acceptance());
        if (portal === 'consultancy') {
          await step();
          const card = f.nativeElement.querySelector('[data-acceptance-window]') as HTMLElement;
          expect(card.textContent).toContain('Consultant Organisation acceptance window');
          expect(card.textContent).toContain('by allotting its lead consultant');
        }
        http.expectNone(BANDS_API);
        http.expectOne(OVERDUE_MAIL_API).flush(overdue());
        await step();
        expect([...f.nativeElement.querySelectorAll('[role=tab]')].map((b: Element) => b.textContent!.replace(/\s+/g, ' ').trim())).toEqual([...tabs]);
        f.destroy();
      }
    } finally {
      portals.select('main');
    }
  });

  // 2026-12-15 (0167): Handholding keeps the days per milestone; Milestone 2 / 3 without their own days use Milestone 1's.
  it('shows Milestone 1 / 2 / 3 days on Handholding and saves each milestone, a cleared one as same as Milestone 1', async () => {
    const portals = TestBed.inject(AdminPortalService);
    portals.select('consultancy');
    try {
      const f = TestBed.createComponent(TatPage);
      const root = f.nativeElement as HTMLElement;
      const step = async () => { f.detectChanges(); await new Promise((r) => setTimeout(r)); await f.whenStable(); f.detectChanges(); };
      const handholding = (): TatResponse => ({
        ...data(),
        module: 'Handholding',
        levels: [{ code: 'Silver', name: 'Silver' }, { code: 'Gold', name: 'Gold' }],
        statuses: [
          { code: '8', name: 'Allotted to the consulting organisation', track: null, final: false, systemText: null },
          { code: '15', name: 'Quality check by the consulting organisation', track: null, final: false, systemText: null },
          { code: '100', name: 'Deliverables accepted by the MSME', track: null, final: true, systemText: null },
        ],
        days: { Silver: { '8': 7, '15': 5 } },
        milestoneDays: { Silver: { '2': { '8': 10 } } },
      });
      await step();
      http.expectOne(TAT_API).flush(handholding());
      await step();
      http.expectOne(ACCEPTANCE_API).flush(acceptance());
      http.expectOne(OVERDUE_MAIL_API).flush(overdue());
      await step();

      expect([...root.querySelectorAll('[data-milestone-head]')].map((h) => h.textContent!.trim())).toEqual(['Milestone 1', 'Milestone 2', 'Milestone 3']);
      expect(root.querySelector('[data-milestone-note]')!.textContent).toContain('Milestone 1 days count for every milestone');
      const cell = (status: string, m: number) => root.querySelector(`tr[data-status="${status}"] td[data-milestone="${m}"]`) as HTMLElement;
      const input = (status: string, m: number) => cell(status, m).querySelector('input') as HTMLInputElement;
      expect([input('8', 1).value, input('8', 2).value, input('8', 3).value]).toEqual(['7', '10', '']);
      expect(input('8', 3).placeholder).toBe('7');
      expect(cell('8', 3).textContent).toContain('Same as Milestone 1');
      expect(cell('8', 2).textContent).not.toContain('Same as Milestone 1');
      expect(root.querySelector('tr[data-status="100"]')!.querySelectorAll('td[data-milestone]').length).toBe(0);
      expect(root.querySelector('.tat-kpis')!.textContent).toContain('12 · 15 · 12');

      input('8', 2).value = '';
      input('8', 2).dispatchEvent(new Event('input'));
      input('8', 3).value = '12';
      input('8', 3).dispatchEvent(new Event('input'));
      await step();
      expect(cell('8', 2).textContent).toContain('Same as Milestone 1');
      button(root, 'Save days').click();
      await step();
      const put = http.expectOne(`${TAT_API}/days/Silver`);
      expect(put.request.body).toEqual({ days: [
        { status: '8', days: 7, milestone: 1 }, { status: '8', days: null, milestone: 2 }, { status: '8', days: 12, milestone: 3 },
        { status: '15', days: 5, milestone: 1 }, { status: '15', days: null, milestone: 2 }, { status: '15', days: null, milestone: 3 },
      ] });
      put.flush({ message: 'Days allowed for Silver saved.' });
      await step();
      http.expectOne(TAT_API).flush(handholding());
      await step();
      f.destroy();
    } finally {
      portals.select('main');
    }
  });

  it('keeps one days column without milestones on the other portals', () => {
    expect(el.querySelectorAll('[data-milestone-head]').length).toBe(0);
    expect(el.querySelector('[data-milestone-note]')).toBeNull();
  });

  it('saves the chosen level’s days, blank as no TAT', async () => {
    chip('Silver').click();
    await settle();
    expect(button(el, 'Save days').disabled).toBe(true);
    const input = el.querySelector('tr[data-status="5"] input') as HTMLInputElement;
    input.value = '2';
    input.dispatchEvent(new Event('input'));
    await settle();
    button(el, 'Save days').click();
    await settle();
    const put = http.expectOne(`${TAT_API}/days/Silver`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ days: [{ status: '5', days: 2 }, { status: '15', days: 3 }] });
    put.flush({ message: 'Days allowed for Silver saved.' });
    await settle();
    http.expectOne(TAT_API).flush(data());
    await settle();
  });

  it('adds a relation after checking it, and edits and deactivates one', async () => {
    button(el, 'Add Relation').click();
    await settle();
    const dialog = el.querySelector('[role=dialog]') as HTMLElement;
    button(dialog, 'Save').click();
    await settle();
    expect(dialog.textContent).toContain("Please enter the relation's name.");
    http.expectNone(`${TAT_API}/relations`);

    const set = (sel: string, value: string, ev = 'input') => {
      const f = dialog.querySelector(sel) as HTMLInputElement | HTMLSelectElement;
      f.value = value;
      f.dispatchEvent(new Event(ev));
    };
    set('#tatName', 'Site QC to certification');
    set('#tatLevel', 'Silver', 'change');
    set('#tatFrom', '15', 'change');
    set('#tatTo', '16', 'change');
    set('#tatDays', '7');
    await settle();
    // A relation cannot start from a final status.
    expect([...(dialog.querySelector('#tatFrom') as HTMLSelectElement).options].map((o) => o.value)).not.toContain('16');
    button(dialog, 'Save').click();
    await settle();
    const post = http.expectOne(`${TAT_API}/relations`);
    expect(post.request.body).toEqual({ name: 'Site QC to certification', certification: 'Silver', fromStatus: '15', toStatus: '16', days: 7, isActive: true });
    post.flush({ message: 'Relation added.' });
    await settle();
    http.expectOne(TAT_API).flush(data());
    await settle();
    expect(el.querySelector('[role=dialog]')).toBeNull();

    const row = el.querySelector('tr[data-id="4"]') as HTMLElement;
    expect(row.textContent).toContain('Registration (application received) → Certified');
    expect(row.textContent).toContain('All levels');
    button(row, 'Deactivate').click();
    await settle();
    const put = http.expectOne(`${TAT_API}/relations/4`);
    expect(put.request.body.isActive).toBe(false);
    put.flush({ message: 'Relation saved.' });
    await settle();
    http.expectOne(TAT_API).flush(data());
    await settle();
  });

  it('deletes a relation and adds the suggested ones only after confirming', async () => {
    button(el.querySelector('tr[data-id="4"]')!, 'Delete').click();
    await settle();
    expect(el.textContent).toContain('Delete "Registration to certification"?');
    button(el.querySelector('.cd-no')!.parentElement!, 'Delete').click();
    await settle();
    http.expectOne((r) => r.method === 'DELETE' && r.url === `${TAT_API}/relations/4`).flush({ message: 'Relation deleted.' });
    await settle();
    http.expectOne(TAT_API).flush(data());
    await settle();

    const toast = vi.spyOn(TestBed.inject(ToastService), 'success');
    button(el, 'Add Suggested Relations').click();
    await settle();
    expect(el.textContent).toContain('Site QC: Site assessment quality check → Certified, 5 days');
    expect(el.textContent).not.toContain('Registration to certification: ');
    http.expectNone(`${TAT_API}/relations/suggested`);
    button(el.querySelector('.cd-no')!.parentElement!, 'Add').click();
    await settle();
    http.expectOne((r) => r.method === 'POST' && r.url === `${TAT_API}/relations/suggested`).flush({ message: '1 suggested relation added.', added: 1 });
    await settle();
    http.expectOne(TAT_API).flush(data());
    await settle();
    expect(toast).toHaveBeenCalledWith('Relations', '1 suggested relation added.');
  });

  it('checks a relation like the API', () => {
    const e = { id: null, name: 'X', certification: '', fromStatus: '5', toStatus: '5', days: 3, isActive: true };
    expect(TatPage.problem(e)).toBe('The relation must end at another status.');
    expect(TatPage.problem({ ...e, toStatus: '15', days: 0 })).toBe('Days must be 1 to 999.');
    expect(TatPage.problem({ ...e, toStatus: '15' })).toBeNull();
  });
});

/** 2026-12-03 (approved TAT dashboard; "keep in admin"): the Admin's Incentive TAT, the same page per scheme. */
describe('TatPage (incentives)', () => {
  let fixture: ComponentFixture<TatPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const data = (): TatResponse => ({
    module: 'Incentives',
    levels: [{ code: 'SCH1', name: 'Solar Scheme' }],
    statuses: [
      { code: 'WithAgency', name: 'With the verification agency', track: 'desktop', final: false, systemText: null },
      { code: 'Paid', name: 'Paid', track: null, final: true, systemText: null },
    ],
    points: [
      { code: 'WithAgency', name: 'With the verification agency', kind: 'status', track: 'desktop' },
      { code: 'Paid', name: 'Paid', kind: 'status', track: null },
    ],
    days: {},
    relations: [{ id: 9, name: 'Agency to payment', certification: null, fromStatus: 'WithAgency', toStatus: 'Paid', days: 45, isActive: true, sortOrder: 1 }],
    suggestions: [],
  });

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [TatPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] }).compileComponents();
    Object.assign(TestBed.inject(ActivatedRoute).snapshot.data, { tat: 'incentives' });
    fixture = TestBed.createComponent(TatPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    await settle();
    http.expectOne(INCENTIVE_TAT_API).flush(data());
    await settle();
    http.expectOne(INCENTIVE_OVERDUE_MAIL_API).flush(overdue({ overdueCases: 0, owners: 0, noEmail: 0 }));
    await settle();
  });

  afterEach(() => http.verify());

  it('has the incentive applications’ own daily overdue mail', () => {
    const card = el.querySelector('[data-overdue-mail]') as HTMLElement;
    expect(card.textContent).toContain('incentive agency and verification officer');
    expect(card.textContent).toContain('Nothing is past the TAT right now');
    expect(el.querySelector('[data-agency-bands]')).toBeNull();
  });

  it('reads and saves the schemes\' days on its own API, without the portal switch', async () => {
    expect(el.querySelector('zed-portal-switch')).toBeNull();
    expect(el.textContent).toContain('Incentive TAT (Turnaround Time)');
    expect(el.textContent).toContain('Days allowed per status · Incentives');
    expect(el.querySelector('tr[data-id="9"]')!.textContent).toContain('All schemes');
    expect([...el.querySelectorAll('th')].map((h) => h.textContent!.trim())).toContain('Scheme');
    const input = el.querySelector('tr[data-status="WithAgency"] input') as HTMLInputElement;
    input.value = '7';
    input.dispatchEvent(new Event('input'));
    await settle();
    [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Save days')!.click();
    await settle();
    const put = http.expectOne(`${INCENTIVE_TAT_API}/days/SCH1`);
    expect(put.request.body).toEqual({ days: [{ status: 'WithAgency', days: 7 }] });
    put.flush({ message: 'Days allowed for Solar Scheme saved.' });
    await settle();
    http.expectOne(INCENTIVE_TAT_API).flush(data());
    await settle();
  });
});
