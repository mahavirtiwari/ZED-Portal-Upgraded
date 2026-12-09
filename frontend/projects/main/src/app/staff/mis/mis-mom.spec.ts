import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, provideRouter } from '@angular/router';
import { MisEnterPage, MisLinkResponse } from '../../public/mis-enter';
import { MisCards } from './mis-cards';
import { MisMeetings } from './mis-meetings';
import { MisMyActions } from './mis-my-actions';
import { MisUploadDrawer } from './mis-upload-drawer';
import {
  MIS_DASHBOARD_API, MIS_LINK_API, MIS_MEETINGS_API, MIS_MY_API, MisActionItem, MisCardItem, MisCardsResponse, MisMeetingsResponse, MisUploadCheck,
  cardStatusText,
} from './mis.api';

/** 2026-12-05 (migration 0141): programme cards, MoM / ATR, the monthly Excel upload and the owners' e-mail link page. */
describe('MIS cards, MoM / ATR, upload and owner link', () => {
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle(fixture: ComponentFixture<unknown>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function setup(component: unknown, query: Record<string, string> = {}) {
    TestBed.configureTestingModule({
      imports: [component as never],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: { get: (k: string) => query[k] ?? null } } } }],
    });
    http = TestBed.inject(HttpTestingController);
  }

  afterEach(() => http.verify());

  const click = (b: Element | null | undefined) => (b as HTMLButtonElement).click();
  const button = (text: string) => [...el.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;

  describe('programme cards', () => {
    const item = (over: Partial<MisCardItem>): MisCardItem => ({
      indicatorId: 1, code: 'SILVER-APP', name: 'Silver applications', kind: 'System', unit: 'Count', ownerId: null, ownerName: null,
      ytdAchieved: 120, ytdTarget: 100, annualTarget: 300, percent: 120, rag: 'green', unavailable: false, ...over,
    });
    const cards = (): MisCardsResponse => ({
      fyStart: 2026, fyLabel: 'FY 2026-27', asOf: '2026-12-05T00:00:00', goals: [{ code: '1', name: 'ZED' }, { code: '2', name: 'Lean' }],
      cards: [
        { cardId: 1, code: 'ZED-SILVER', name: 'ZED Silver Assessment', goalId: 1, goalName: 'ZED', headlineIndicatorId: 1,
          items: [item({}), item({ indicatorId: 2, code: 'SILVER-NC', name: 'Silver NCs raised', ytdAchieved: 40, ytdTarget: 100, annualTarget: 250, percent: 40, rag: 'red', ownerName: 'Asha Rao' })] },
        { cardId: 2, code: 'LEAN-BASIC', name: 'Lean basic', goalId: 2, goalName: 'Lean', headlineIndicatorId: 3,
          items: [item({ indicatorId: 3, code: 'LEAN-B', name: 'Lean basic units', ytdAchieved: 80, ytdTarget: 100, percent: 80, rag: 'amber' })] },
      ],
      unavailable: [], fys: [2025, 2026], currentFy: 2026, states: [{ code: '9', name: 'UTTAR PRADESH' }], scopeStates: null,
    });

    it('shows each card with YTD achieved / target / annual target and the status chip; the pick-list and the category chips switch', async () => {
      setup(MisCards);
      const fixture = TestBed.createComponent(MisCards);
      el = fixture.nativeElement;
      await settle(fixture);
      http.expectOne((r) => r.url === `${MIS_DASHBOARD_API}/cards`).flush(cards());
      await settle(fixture);

      const silver = el.querySelector('[data-card="ZED-SILVER"]')!;
      expect(silver.querySelector('[data-fig="achieved"]')!.textContent).toContain('120');
      expect(silver.querySelector('[data-fig="target"]')!.textContent).toContain('100');
      expect(silver.querySelector('[data-fig="annual"]')!.textContent).toContain('300');
      expect(silver.querySelector('.mc-status')!.textContent).toContain(cardStatusText('green'));
      expect(el.querySelector('[data-card="LEAN-BASIC"] .mc-status')!.textContent).toContain(cardStatusText('amber'));

      const pick = silver.querySelector('select') as HTMLSelectElement;
      pick.value = pick.options[1].value;
      pick.dispatchEvent(new Event('change'));
      await settle(fixture);
      expect(silver.querySelector('[data-fig="achieved"]')!.textContent).toContain('40');
      expect(silver.querySelector('.mc-status')!.textContent).toContain(cardStatusText('red'));
      expect(silver.textContent).toContain('Asha Rao');

      click(el.querySelector('[data-goal="2"]'));
      await settle(fixture);
      expect(el.querySelector('[data-card="ZED-SILVER"]')).toBeNull();
      expect(el.querySelector('[data-card="LEAN-BASIC"]')).not.toBeNull();
    });

    it('words the status chips from the RAG', () => {
      expect([cardStatusText('green'), cardStatusText('amber'), cardStatusText('red')]).toEqual(['On track', 'Behind', 'At risk']);
    });
  });

  const action = (over: Partial<MisActionItem>): MisActionItem => ({
    actionId: 11, meetingId: 1, sortOrder: 1, agenda: 'Silver backlog', action: 'Clear the pending desktop assessments', deadline: '2026-11-30T00:00:00', atr: null,
    status: 'Open', overdue: true, closedOn: null, atrBy: null, atrByName: null, atrOn: null, owners: [{ ownerId: 5, name: 'Asha Rao' }], ...over,
  });

  describe('MoM / ATR', () => {
    const meetings = (): MisMeetingsResponse => ({
      meetings: [
        { meetingId: 1, meetingDate: '2026-11-20T00:00:00', title: 'November review', attendees: 'JS, Director', notes: null, updatedBy: null, updatedOn: null,
          actions: [action({}), action({ actionId: 12, agenda: 'Lean camps', status: 'Closed', overdue: false, atr: 'Done in 4 states', owners: [{ ownerId: 6, name: 'Ravi K' }] })] },
        { meetingId: 2, meetingDate: '2026-10-15T00:00:00', title: 'October review', attendees: null, notes: null, updatedBy: null, updatedOn: null,
          actions: [action({ actionId: 13, meetingId: 2, agenda: 'Portal MIS', status: 'InProgress', overdue: false, deadline: '2026-12-31T00:00:00' })] },
      ],
      owners: [{ ownerId: 5, name: 'Asha Rao', designation: null, isActive: true }, { ownerId: 6, name: 'Ravi K', designation: null, isActive: true }],
      canEdit: true, today: '2026-12-05T00:00:00',
    });

    it('shows the counts, the overdue items in red and filters by owner and status', async () => {
      setup(MisMeetings);
      const fixture = TestBed.createComponent(MisMeetings);
      el = fixture.nativeElement;
      await settle(fixture);
      http.expectOne(MIS_MEETINGS_API).flush(meetings());
      await settle(fixture);

      const count = (k: string) => el.querySelector(`[data-count="${k}"] b`)!.textContent!.trim();
      expect([count('total'), count('open'), count('inProgress'), count('closed'), count('overdue')]).toEqual(['3', '1', '1', '1', '1']);
      expect(el.querySelector('[data-action="11"]')!.classList).toContain('overdue');
      expect(el.querySelector('[data-action="12"]')!.classList).not.toContain('overdue');
      expect(el.querySelectorAll('tr.meeting').length).toBe(2);

      const status = el.querySelector('#mm-status') as HTMLSelectElement;
      status.value = 'Overdue';
      status.dispatchEvent(new Event('change'));
      await settle(fixture);
      expect([...el.querySelectorAll('tr[data-action]')].map((r) => r.getAttribute('data-action'))).toEqual(['11']);
      expect(el.querySelectorAll('tr.meeting').length).toBe(1);

      click(button('Clear filters'));
      await settle(fixture);
      const owner = el.querySelector('#mm-owner') as HTMLSelectElement;
      owner.value = owner.options[2].value;
      owner.dispatchEvent(new Event('change'));
      await settle(fixture);
      expect([...el.querySelectorAll('tr[data-action]')].map((r) => r.getAttribute('data-action'))).toEqual(['12']);
    });

    it('links an action item to an indicator and shows its latest figure', async () => {
      setup(MisMeetings);
      const fixture = TestBed.createComponent(MisMeetings);
      el = fixture.nativeElement;
      await settle(fixture);
      const m = meetings();
      m.meetings[0].actions[0] = action({ indicatorId: 7 });
      http.expectOne(MIS_MEETINGS_API).flush({
        ...m,
        indicators: [{ indicatorId: 7, name: 'NC raised (Silver)', goalName: 'ZED', isActive: true }, { indicatorId: 8, name: 'Old one', goalName: 'ZED', isActive: false }],
        figures: [{ indicatorId: 7, name: 'NC raised (Silver)', unit: 'Count', direction: 'Lower', period: 'FY 2026-27', target: 40, achieved: 12, percent: 30, rag: 'green', unavailable: false }],
      });
      await settle(fixture);
      const fig = el.querySelector('[data-action="11"] [data-figure="7"]')!;
      expect(fig.textContent).toContain('NC raised (Silver): 12 of 40 (30%) · FY 2026-27');
      expect(fig.querySelector('.chip.green')).not.toBeNull();

      click(el.querySelector('[data-action="12"] .mm-link'));
      await settle(fixture);
      const pick = el.querySelector('#mm-indicator') as HTMLSelectElement;
      expect(pick.options.length).toBe(2);   // none, and the active indicator
      pick.value = pick.options[1].value;
      pick.dispatchEvent(new Event('change'));
      await settle(fixture);
      click(button('Save'));
      const put = http.expectOne(`${MIS_MEETINGS_API}/actions/12`);
      expect(put.request.body.indicatorId).toBe(7);
      put.flush({ message: 'Action item saved.' });
      await settle(fixture);
      http.expectOne(MIS_MEETINGS_API).flush(meetings());
      await settle(fixture);
    });

    it('an owner updates the ATR of its own item from My Targets', async () => {
      setup(MisMyActions);
      const fixture = TestBed.createComponent(MisMyActions);
      el = fixture.nativeElement;
      await settle(fixture);
      http.expectOne(`${MIS_MY_API}/actions`).flush([{ item: action({}), meetingDate: '2026-11-20T00:00:00', meetingTitle: 'November review' }]);
      await settle(fixture);
      expect(el.querySelector('[data-action="11"]')!.classList).toContain('overdue');

      click(button('Update ATR'));
      await settle(fixture);
      const atr = el.querySelector('#ma-atr') as HTMLTextAreaElement;
      atr.value = 'Twenty cleared';
      atr.dispatchEvent(new Event('input'));
      const st = el.querySelector('#ma-status') as HTMLSelectElement;
      st.value = 'InProgress';
      st.dispatchEvent(new Event('change'));
      await settle(fixture);
      click(button('Save'));
      const put = http.expectOne(`${MIS_MY_API}/actions/11`);
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({ atr: 'Twenty cleared', status: 'InProgress' });
      put.flush({ message: 'Action Taken Report saved.' });
      await settle(fixture);
      http.expectOne(`${MIS_MY_API}/actions`).flush([{ item: action({ atr: 'Twenty cleared', status: 'InProgress' }), meetingDate: '2026-11-20T00:00:00', meetingTitle: 'November review' }]);
      await settle(fixture);
      expect(el.textContent).toContain('Action Taken Report saved.');
      expect(el.querySelector('[data-action="11"]')!.textContent).toContain('Twenty cleared');
    });
  });

  describe('the monthly Excel upload', () => {
    const check = (over: Partial<MisUploadCheck> = {}): MisUploadCheck => ({
      columns: ['Indicator code', 'Month', 'State code', 'Indicator', 'State', 'Achieved', 'Remark'], matchRule: '', new: 1, changed: 0, unchanged: 0, skipped: 0, errors: 1,
      rows: [
        { row: 2, values: ['EVENTS', '2026-11', '', 'Awareness events', 'All India', '4', ''], result: 'new', changed: [], was: null, errors: [], notes: [] },
        { row: 3, values: ['NOPE', '2026-11', '', '', '', '5', ''], result: 'error', changed: [], was: null, errors: ['No such indicator of yours.'], notes: [] },
      ],
      ...over,
    });

    it('lists the errors first and saves only a file without errors', async () => {
      setup(MisUploadDrawer);
      const fixture = TestBed.createComponent(MisUploadDrawer);
      fixture.componentRef.setInput('api', MIS_MY_API);
      el = fixture.nativeElement;
      let saved = 0;
      fixture.componentInstance.saved.subscribe(() => saved++);
      await settle(fixture);
      (fixture.componentInstance as unknown as { pick(f: unknown): void }).pick([new File(['x'], 'values.xlsx')]);
      await settle(fixture);

      click(button('Check'));
      http.expectOne(`${MIS_MY_API}/upload/check`).flush(check());
      await settle(fixture);
      expect([...el.querySelectorAll('tr[data-row]')].map((r) => r.getAttribute('data-row'))).toEqual(['3', '2']);
      expect(el.querySelector('tr[data-row="3"]')!.textContent).toContain('No such indicator of yours.');
      expect(button('Save all rows').disabled).toBe(true);

      click(button('Check'));
      http.expectOne(`${MIS_MY_API}/upload/check`).flush(check({ errors: 0, rows: [check().rows[0]] }));
      await settle(fixture);
      expect(button('Save all rows').disabled).toBe(false);
      click(button('Save all rows'));
      http.expectOne(`${MIS_MY_API}/upload/apply`).flush({ saved: true, message: '1 value saved.', added: 1, updated: 0, check: check({ errors: 0, rows: [check().rows[0]] }) });
      await settle(fixture);
      expect(saved).toBe(1);
      expect(el.textContent).toContain('1 value saved.');
      expect(button('Save all rows').disabled).toBe(true);
    });
  });

  describe("the owner's e-mail link page", () => {
    const link = (over: Partial<MisLinkResponse> = {}): MisLinkResponse => ({
      ownerName: 'Asha Rao', month: 'November 2026', monthStart: '2026-11-01T00:00:00', expiresOn: '2026-12-09T00:00:00', frozen: false,
      indicators: [
        { indicatorId: 3, code: 'EVENTS', name: 'Awareness events', goalName: 'Reach', unit: 'Count', targetScope: 'National', monthTarget: 10,
          entries: [{ stateCode: '', stateName: 'All India', achieved: 4, remark: null, enteredOn: '2026-12-01T00:00:00' }], note: null, action: null },
        { indicatorId: 4, code: 'CAMPS', name: 'State camps', goalName: 'Reach', unit: 'Count', targetScope: 'State', monthTarget: null, entries: [], note: null, action: null },
      ],
      actions: [{ item: action({}), meetingDate: '2026-11-20T00:00:00', meetingTitle: 'November review' }],
      states: [{ code: '9', name: 'UTTAR PRADESH' }, { code: '27', name: 'MAHARASHTRA' }],
      ...over,
    });

    async function open(response: MisLinkResponse | null, problem = '') {
      setup(MisEnterPage, { t: 'tok' });
      const fixture = TestBed.createComponent(MisEnterPage);
      el = fixture.nativeElement;
      await settle(fixture);
      const get = http.expectOne((r) => r.url === MIS_LINK_API);
      expect(get.request.params.get('t')).toBe('tok');
      if (response) get.flush(response);
      else get.flush({ title: problem, status: 400 }, { status: 400, statusText: 'Bad Request' });
      await settle(fixture);
      return fixture;
    }

    it('saves the changed values and notes in one call and the ATR of an item', async () => {
      const fixture = await open(link());
      expect(el.textContent).toContain('Asha Rao');
      expect(el.textContent).not.toMatch(/staging/i);
      const camps = el.querySelector('[data-indicator="CAMPS"]')!;
      expect(camps.querySelectorAll('tbody tr').length).toBe(2);
      const up = camps.querySelector('tbody tr input[type="number"]') as HTMLInputElement;
      up.value = '7';
      up.dispatchEvent(new Event('input'));
      const note = el.querySelector('#me-note-3') as HTMLTextAreaElement;
      note.value = 'Two events moved to December';
      note.dispatchEvent(new Event('input'));
      await settle(fixture);

      click(button('Save my figures'));
      const put = http.expectOne(`${MIS_LINK_API}/save`);
      expect(put.request.body).toEqual({
        t: 'tok', entries: [{ indicatorId: 4, stateCode: '9', achieved: 7, remark: '' }], notes: [{ indicatorId: 3, note: 'Two events moved to December', action: '' }],
      });
      put.flush({ message: 'Saved.', saved: 2, problems: [] });
      await settle(fixture);
      http.expectOne((r) => r.url === MIS_LINK_API).flush(link());
      await settle(fixture);
      expect(el.textContent).toContain('Saved.');

      const atr = el.querySelector('#me-atr-11') as HTMLTextAreaElement;
      atr.value = 'Twenty cleared';
      atr.dispatchEvent(new Event('input'));
      await settle(fixture);
      click(button('Save ATR'));
      const atrPut = http.expectOne(`${MIS_LINK_API}/actions/11`);
      expect(atrPut.request.body).toEqual({ t: 'tok', atr: 'Twenty cleared', status: 'Open' });
      atrPut.flush({ message: 'Action Taken Report saved.' });
      await settle(fixture);
      expect(el.textContent).toContain('Action Taken Report saved.');
    });

    it('locks the values of a frozen month and shows an expired link', async () => {
      await open(link({ frozen: true }));
      expect(el.textContent).toContain('frozen');
      expect((el.querySelector('[data-indicator="EVENTS"] input[type="number"]') as HTMLInputElement).disabled).toBe(true);
      http.verify();
      TestBed.resetTestingModule();

      await open(null, 'This link has expired or is not valid. Please ask the ZED team for a new link.');
      expect(el.textContent).toContain('This link has expired');
      expect(el.querySelector('button')).toBeNull();
    });
  });
});
