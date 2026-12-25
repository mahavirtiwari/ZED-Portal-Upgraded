import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { EXPORT_XLSX_API } from '../table-export';
import { AdminRatingsPage } from './admin-ratings';
import { MyRatingPage } from './my-rating';
import { RateTeam } from './rate-team';
import { RatingCard } from './rating-card';
import { LeaderboardResponse, RATINGS_ADMIN_API, RATINGS_API, RatingCardData, TeamResponse, lastMonths, score } from './ratings.api';

/** 2026-12-03 (the product owner approved the Ratings module). */
describe('Ratings', () => {
  let http: HttpTestingController;
  let roleId = 1;   // the Admin

  beforeEach(() => {
    roleId = 1;
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AuthService, useValue: { currentUser: () => ({ roleId }) } }],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    for (const r of http.match('/api/staff/dashboard-reach')) r.flush({ kind: 'agencies', canShowAll: false, ownAgencies: 1, notLinked: 0 });   // 2026-12-25
    http.verify();
  });

  async function settle<T>(fixture: ComponentFixture<T>) {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  function create<T>(type: Type<T>): { fixture: ComponentFixture<T>; el: HTMLElement } {
    const fixture = TestBed.createComponent(type);
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  const card = (over: Partial<RatingCardData> = {}): RatingCardData => ({
    entity: { type: 'AssessmentAgency', system: 'Main', id: 'AG1', name: 'Agency One' },
    month: '2026-12',
    current: {
      month: '2026-12', overall: 3.73, frozen: false, feedback: 4.5, feedbackCount: 6, performance: 3.2, supervisor: null, computedOn: '2026-12-03T10:00:00',
      measures: [
        { key: 'tat', score: 4, weight: 40, enabled: true, count: 8, of: 10 },
        { key: 'rejection', score: 1.25, weight: 15, enabled: true, count: 3, of: 4 },
        { key: 'quality', score: null, weight: 20, enabled: false, count: 0, of: 0 },
      ],
    },
    trend: [{ month: '2026-11', overall: 4.1, frozen: true }, { month: '2026-12', overall: 3.73, frozen: false }],
    weights: { feedback: 40, performance: 40, supervisor: 20 },
    ...over,
  });

  it('formats scores and lists this month and the 11 before it', () => {
    expect(score(3.7)).toBe('3.70');
    expect(score(null)).toBe('–');
    expect(lastMonths(3, new Date(2026, 0, 15))).toEqual(['2026-01', '2025-12', '2025-11']);
  });

  describe('rating card', () => {
    it('shows the overall, the provisional month, each source (no data said so) and only the switched-on measures', async () => {
      const { fixture, el } = create(RatingCard);
      fixture.componentRef.setInput('card', card());
      await settle(fixture);
      expect(el.querySelector('[data-overall]')?.textContent).toContain('3.73');
      expect(el.textContent).toContain('Provisional');
      expect(el.querySelector('[data-source="feedback"]')?.textContent).toContain('6 answers');
      expect(el.querySelector('[data-source="supervisor"]')?.textContent).toContain('Not enough data');
      expect(el.querySelector('[data-measure="tat"]')?.textContent).toContain('8 of 10');
      expect(el.querySelector('[data-measure="rejection"] .rc-fill.low')).not.toBeNull();
      expect(el.querySelector('[data-measure="quality"]')).toBeNull();
      expect(el.querySelectorAll('.rc-col').length).toBe(2);
    });

    it('says when there is not enough data, leaves out a source weighted 0 and marks a frozen month final', async () => {
      const { fixture, el } = create(RatingCard);
      const c = card({ weights: { feedback: 0, performance: 60, supervisor: 40 } });
      fixture.componentRef.setInput('card', { ...c, current: { ...c.current!, overall: null, frozen: true } });
      await settle(fixture);
      expect(el.querySelector('[data-overall]')?.textContent).toContain('Not enough data yet');
      expect(el.querySelector('[data-source="feedback"]')).toBeNull();
      expect(el.textContent).toContain('Final');
    });

    it('says what the score is based on and how many cases are still needed (2026-12-15)', async () => {
      const { fixture, el } = create(RatingCard);
      const c = card({ minimumCases: 3 });
      fixture.componentRef.setInput('card', { ...c, current: { ...c.current!, caseCount: 7 } });
      await settle(fixture);
      expect(el.querySelector('[data-basis]')?.textContent).toContain('Based on 7 cases · 6 unit answers');
      fixture.componentRef.setInput('card', { ...c, current: { ...c.current!, caseCount: 7, feedbackCount: 1 } });
      await settle(fixture);
      expect(el.querySelector('[data-basis]')?.textContent).toMatch(/1 unit answer$/);
      expect(el.querySelector('[data-needed]')).toBeNull();
      expect(el.textContent).toContain('A month needs at least 3 cases before its score counts.');

      fixture.componentRef.setInput('card', { ...c, current: { ...c.current!, overall: null, caseCount: 1 } });
      await settle(fixture);
      expect(el.querySelector('[data-needed]')?.textContent).toContain('1 of 3 cases needed');

      // A range: the months' average; no row at all is "no cases", not "no measure switched on".
      fixture.componentRef.setInput('card', { ...c, fromMonth: '2026-10', current: null });
      await settle(fixture);
      expect(el.textContent).toContain('Oct 2026 – Dec 2026');
      expect(el.textContent).toContain('Average of the months');
      expect(el.querySelector('[data-no-cases]')).not.toBeNull();
      expect(el.textContent).not.toContain('No measure is switched on');
    });
  });

  describe('My rating', () => {
    it('shows the card of the login for the chosen range of months', async () => {
      const { fixture, el } = create(MyRatingPage);
      fixture.detectChanges();
      const req = http.expectOne((r) => r.url === `${RATINGS_API}/me`);
      expect(req.request.params.get('month')).toBe(lastMonths()[0]);
      req.flush({ rated: true, card: card() });
      await settle(fixture);
      expect(el.querySelector('zed-rating-card')).not.toBeNull();
      expect(el.textContent).toContain('Agency One');

      // 2026-12-15 (the user): From and To months.
      const from = el.querySelector<HTMLSelectElement>('select[name="rrFrom"]')!;
      from.value = from.options[2].value;
      from.dispatchEvent(new Event('change'));
      http.expectOne((r) => r.url === `${RATINGS_API}/me` && r.params.get('from') === lastMonths()[2] && r.params.get('to') === lastMonths()[0])
        .flush({ rated: true, card: card() });
      await settle(fixture);
      // A To month before the From month moves the From month with it.
      const to = el.querySelector<HTMLSelectElement>('select[name="rrTo"]')!;
      to.value = to.options[4].value;
      to.dispatchEvent(new Event('change'));
      http.expectOne((r) => r.url === `${RATINGS_API}/me` && r.params.get('month') === lastMonths()[4]).flush({ rated: true, card: card() });
      await settle(fixture);
    });

    it('tells a login that is not rated', async () => {
      const { fixture, el } = create(MyRatingPage);
      fixture.detectChanges();
      http.expectOne((r) => r.url === `${RATINGS_API}/me`).flush({ rated: false, card: null });
      await settle(fixture);
      expect(el.querySelector('[data-not-rated]')).not.toBeNull();
    });
  });

  describe('rate my team', () => {
    const team = (): TeamResponse => ({
      month: '2026-12',
      members: [
        { type: 'Assessor', system: 'Main', id: 'ASR1', name: 'Asha Rao', stateName: 'UTTAR PRADESH', overall: 3.5, frozen: false, stars: null, comment: null, ratedOn: null, ratedByName: null,
          caseCount: 7, feedbackCount: 4, measures: [
            { key: 'tat', score: 4.29, weight: 30, enabled: true, count: 6, of: 7 },
            { key: 'ncreview', score: 5, weight: 15, enabled: true, count: 3, of: 3 },
            { key: 'sentback', score: 3.33, weight: 20, enabled: true, count: 2, of: 6 },
            { key: 'punch', score: 4, weight: 10, enabled: true, count: 1, of: 5 },
            { key: 'quality', score: null, weight: 0, enabled: false, count: 0, of: 0 },
          ] },
        { type: 'Assessor', system: 'Main', id: 'ASR2', name: 'Ravi Kumar', stateName: null, overall: null, frozen: false, stars: 4, comment: 'Good', ratedOn: '2026-12-02T05:00:00', ratedByName: 'Agency One',
          caseCount: 1, feedbackCount: 0, measures: [] },
      ],
      minimumCases: { Assessor: 3 },
    });

    it('saves the stars and the comment of a member, then reloads the team', async () => {
      const { fixture, el } = create(RateTeam);
      fixture.detectChanges();
      http.expectOne(`${RATINGS_API}/team`).flush(team());
      await settle(fixture);
      const row = el.querySelector('[data-member="ASR1"]')!;
      const save = () => row.querySelector<HTMLButtonElement>('.rt-btn')!;
      expect(save().disabled).toBe(true);
      row.querySelectorAll<HTMLButtonElement>('.rt-star')[2].click();
      const text = row.querySelector<HTMLTextAreaElement>('textarea')!;
      text.value = ' Fast and careful ';
      text.dispatchEvent(new Event('input'));
      await settle(fixture);
      expect(save().disabled).toBe(false);
      save().click();
      const post = http.expectOne((r) => r.method === 'POST' && r.url === `${RATINGS_API}/team`);
      expect(post.request.body).toEqual({ type: 'Assessor', system: 'Main', id: 'ASR1', stars: 3, comment: 'Fast and careful' });
      post.flush(null, { status: 204, statusText: 'No Content' });
      await settle(fixture);
      http.expectOne(`${RATINGS_API}/team`).flush(team());
      await settle(fixture);
      expect(el.querySelector('.alert-success')?.textContent).toContain('Asha Rao');
    });

    it('shows the figures, what each score is based on, the signals and the All / Not rated / Rated chips (2026-12-15)', async () => {
      const { fixture, el } = create(RateTeam);
      fixture.detectChanges();
      http.expectOne(`${RATINGS_API}/team`).flush(team());
      await settle(fixture);
      const fig = (k: string) => el.querySelector(`[data-fig="${k}"]`)!.textContent!.replace(/\s+/g, ' ');
      expect(fig('team')).toContain('2');
      expect(fig('team')).toContain('Assessors in your team');
      expect(fig('rated')).toContain('1 of 2');
      expect(fig('average')).toContain('3.50');
      expect(fig('average')).toContain('1 with enough data');
      const asha = el.querySelector('[data-member="ASR1"]')!.textContent!.replace(/\s+/g, ' ');
      expect(asha).toContain('Based on 7 cases · 4 unit answers');
      expect(asha).toContain('TAT 6 of 7 on time');
      expect(asha).toContain('NC reviews 3 of 3 on time');
      expect(asha).toContain('Sent back 2');
      expect(asha).toContain('Punch flags 1');
      expect(asha).toContain('AR');
      const ravi = el.querySelector('[data-member="ASR2"]')!;
      expect(ravi.querySelector('[data-thin]')?.textContent).toContain('1 of 3 cases needed');
      expect(ravi.classList).toContain('done');
      expect(ravi.textContent).toContain('Very good');
      expect(ravi.textContent).toContain('State not given');

      const chips = el.querySelectorAll<HTMLButtonElement>('.rt-chips .rt-chip');
      chips[1].click();
      await settle(fixture);
      expect([...el.querySelectorAll('tbody tr[data-member]')].map((r) => r.getAttribute('data-member'))).toEqual(['ASR1']);
      chips[2].click();
      await settle(fixture);
      expect([...el.querySelectorAll('tbody tr[data-member]')].map((r) => r.getAttribute('data-member'))).toEqual(['ASR2']);
    });

    it('shows the stars already given and opens a member card in the side panel', async () => {
      const { fixture, el } = create(RateTeam);
      fixture.detectChanges();
      http.expectOne(`${RATINGS_API}/team`).flush(team());
      await settle(fixture);
      const row = el.querySelector('[data-member="ASR2"]')!;
      expect(row.querySelectorAll('.rt-star.on').length).toBe(4);
      expect(row.querySelector('.rt-btn')).toBeNull();   // saved and unchanged: "Saved", no Save button
      row.querySelector<HTMLButtonElement>('.rt-link')!.click();
      await settle(fixture);
      const req = http.expectOne((r) => r.url === `${RATINGS_API}/card`);
      expect(req.request.params.get('id')).toBe('ASR2');
      req.flush(card());
      await settle(fixture);
      expect(document.querySelector('[data-drawer="rating-card"]')).not.toBeNull();
      // Not the Admin: no comments.
      http.expectNone(`${RATINGS_ADMIN_API}/comments`);
    });
  });

  describe('Administration → Ratings', () => {
    const ALL = ['Certification', 'Handholding', 'Surveillance', 'Incentives'];
    const board = (modules = ALL, module = 'Certification'): LeaderboardResponse => ({
      type: 'AssessmentAgency', month: '2026-12', frozen: false, states: ['UTTAR PRADESH'], module, modules,
      types: ['AssessmentAgency', 'Assessor', 'OperationAdmin'],
      rows: [
        { rank: 1, type: 'AssessmentAgency', system: 'Main', id: 'AG1', name: 'Agency One', stateName: 'UTTAR PRADESH', overall: 4.2, feedback: 4.5, feedbackCount: 6,
          performance: 4, supervisor: 4, frozen: false, measures: [] },
        { rank: 0, type: 'AssessmentAgency', system: 'Main', id: 'AG2', name: 'Agency Two', stateName: null, overall: null, feedback: null, feedbackCount: 0,
          performance: null, supervisor: null, frozen: false, measures: [] },
      ],
    });

    async function page(modules = ALL) {
      const { fixture, el } = create(AdminRatingsPage);
      fixture.detectChanges();
      // 2026-12-11: no tab or type chosen yet: the server gives the login's first module and its first type.
      const req = http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/leaderboard`);
      expect(req.request.params.get('type')).toBeNull();
      expect(req.request.params.get('module')).toBeNull();
      req.flush(board(modules));
      await settle(fixture);
      return { fixture, el };
    }

    it('ranks a range of months and opens a card for the same range (2026-12-15)', async () => {
      const { fixture, el } = await page();
      const from = el.querySelector<HTMLSelectElement>('select[name="rrFrom"]')!;
      from.value = from.options[2].value;
      from.dispatchEvent(new Event('change'));
      const req = http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/leaderboard`);
      expect([req.request.params.get('from'), req.request.params.get('to'), req.request.params.get('month')]).toEqual([lastMonths()[2], lastMonths()[0], null]);
      req.flush({ ...board(), from: '2026-10' });
      await settle(fixture);
      expect(el.textContent).toContain('Average of Oct 2026 – Dec 2026');
      el.querySelector<HTMLButtonElement>('[data-row="AG1"] .ra-link')!.click();
      await settle(fixture);
      const c = http.expectOne((r) => r.url === `${RATINGS_API}/card`);
      expect(c.request.params.get('from')).toBe(lastMonths()[2]);
      c.flush(card());
      await settle(fixture);
      http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/comments`).flush({ feedback: [], supervisor: [] });
      await settle(fixture);
    });

    it('ranks the month, filters by state, exports to Excel and opens a card with its comments', async () => {
      const { fixture, el } = await page();
      expect(el.querySelector('[data-row="AG1"]')?.textContent).toContain('4.20');
      expect(el.querySelector('[data-row="AG2"]')?.textContent).toContain('Not enough data');

      const state = el.querySelector<HTMLSelectElement>('select[name="raState"]')!;
      state.value = 'UTTAR PRADESH';
      state.dispatchEvent(new Event('change'));
      http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/leaderboard` && r.params.get('state') === 'UTTAR PRADESH').flush(board());
      await settle(fixture);

      el.querySelector<HTMLButtonElement>('.ra-export')!.click();
      const xlsx = http.expectOne(EXPORT_XLSX_API);
      expect(xlsx.request.body.sheets[0].rows[0].slice(0, 3)).toEqual([1, 'Agency One', 'AG1']);
      xlsx.flush(new Blob());

      el.querySelector<HTMLButtonElement>('[data-row="AG1"] .ra-link')!.click();
      await settle(fixture);
      http.expectOne((r) => r.url === `${RATINGS_API}/card`).flush(card());
      await settle(fixture);
      http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/comments`).flush({
        feedback: [{ stars: 2, comment: 'Late visit', answeredOn: '2026-12-01T05:00:00' }], supervisor: [],
      });
      await settle(fixture);
      expect(document.querySelector('[data-drawer="rating-card"]')?.textContent).toContain('Late visit');
    });

    it('shows a login given the Ratings tick the leaderboard only (2026-12-09: view only)', async () => {
      roleId = 7;   // a Master Admin
      const { el } = await page(['Certification']);
      expect(el.querySelector('[data-row="AG1"]')).not.toBeNull();
      // No Leaderboard / Weights / Allotment tabs; its one module tab only (2026-12-11).
      expect([...el.querySelectorAll('[role=tab]')].map((b) => b.textContent!.trim())).toEqual(['Certification']);
      expect([...el.querySelectorAll('button')].some((b) => b.textContent!.includes('Recalculate'))).toBe(false);
    });

    it('shows "Name hidden" and no card to a login set to hide agency and assessor names (2026-12-16)', async () => {
      roleId = 10;   // a Dashboard Admin
      const { fixture, el } = create(AdminRatingsPage);
      fixture.detectChanges();
      const hidden = board(['Certification']);
      hidden.hideNames = true;
      hidden.rows = hidden.rows.map((r, i) => ({ ...r, id: `#${i + 1}`, name: '' }));
      http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/leaderboard`).flush(hidden);
      await settle(fixture);
      expect(el.querySelectorAll('[data-name-hidden]').length).toBe(2);
      expect(el.querySelector('[data-row="#1"]')!.textContent).toContain('Name hidden');
      expect(el.querySelector('[data-row="#1"]')!.textContent).not.toContain('#1');
      expect([...el.querySelectorAll('button')].some((b) => b.textContent!.includes('View card'))).toBe(false);
    });

    it('opens another module tab with its own types (2026-12-11)', async () => {
      const { fixture, el } = await page();
      expect([...el.querySelectorAll('zed-feedback-module-tabs button')].map((b) => b.textContent!.trim())).toEqual(ALL);
      ([...el.querySelectorAll('zed-feedback-module-tabs button')][2] as HTMLButtonElement).click();
      await settle(fixture);
      const req = http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/leaderboard`);
      expect(req.request.params.get('module')).toBe('Surveillance');
      expect(req.request.params.get('type')).toBeNull();
      req.flush({ ...board(ALL, 'Surveillance'), rows: [] });
      await settle(fixture);
      const types = [...el.querySelectorAll<HTMLOptionElement>('select[name="raType"] option')].map((o) => o.textContent!.trim());
      expect(types.slice(0, 2)).toEqual(['Surveillance agencies', 'Surveillance assessors']);
      expect(types.length).toBe(3);
    });

    it('recalculates this month', async () => {
      const { fixture, el } = await page();
      el.querySelector<HTMLButtonElement>('zed-page-head .ra-btn')!.click();
      http.expectOne((r) => r.method === 'POST' && r.url === `${RATINGS_ADMIN_API}/recalculate`).flush({ month: '2026-12', entities: 12 });
      await settle(fixture);
      http.expectOne((r) => r.url === `${RATINGS_ADMIN_API}/leaderboard`).flush(board());
      await settle(fixture);
      expect(el.querySelector('.alert-success')?.textContent).toContain('12');
    });

    it('saves the weights of a type', async () => {
      const { fixture, el } = await page();
      (el.querySelectorAll<HTMLButtonElement>('.ra-tabs button')[1]).click();
      await settle(fixture);
      http.expectOne(`${RATINGS_ADMIN_API}/weights`).flush([
        { type: 'AssessmentAgency', feedback: 40, performance: 40, supervisor: 20, measures: [{ key: 'tat', enabled: true, weight: 40 }, { key: 'quality', enabled: true, weight: 20 }], minimumCases: 3 },
        { type: 'Assessor', feedback: 40, performance: 40, supervisor: 20, measures: [{ key: 'ncreview', enabled: true, weight: 15 }], minimumCases: 3 },
      ]);
      await settle(fixture);
      http.expectOne(`${RATINGS_ADMIN_API}/rules`).flush({ ncReviewDays: 7 });
      await settle(fixture);
      // 2026-12-15 (approved): the minimum cases of the type and the days to review an NC reply.
      const min = el.querySelector<HTMLInputElement>('#wMinimum')!;
      min.value = '5';
      min.dispatchEvent(new Event('input'));
      const days = el.querySelector<HTMLInputElement>('#wNcDays')!;
      days.value = '10';
      days.dispatchEvent(new Event('input'));
      const sup = el.querySelector<HTMLInputElement>('#wSupervisor')!;
      sup.value = '0';
      sup.dispatchEvent(new Event('input'));
      el.querySelector<HTMLInputElement>('[data-measure="quality"] input[type="checkbox"]')!.click();
      await settle(fixture);
      expect(el.querySelector('#wFeedback')?.parentElement?.textContent).toContain('50%');
      el.querySelector<HTMLButtonElement>('.ra-actions .ra-btn')!.click();
      const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${RATINGS_ADMIN_API}/weights`);
      expect(put.request.body).toEqual({
        type: 'AssessmentAgency', feedback: 40, performance: 40, supervisor: 0,
        measures: [{ key: 'tat', enabled: true, weight: 40 }, { key: 'quality', enabled: false, weight: 20 }], minimumCases: 5,
      });
      put.flush(null, { status: 204, statusText: 'No Content' });
      await settle(fixture);
      const rules = http.expectOne((r) => r.method === 'PUT' && r.url === `${RATINGS_ADMIN_API}/rules`);
      expect(rules.request.body).toEqual({ ncReviewDays: 10 });
      rules.flush(null, { status: 204, statusText: 'No Content' });
      await settle(fixture);
      http.expectOne(`${RATINGS_ADMIN_API}/weights`).flush([]);
      await settle(fixture);
      http.expectOne(`${RATINGS_ADMIN_API}/rules`).flush({ ncReviewDays: 10 });
      await settle(fixture);
    });

    it('sets an allotment to skip below a rating, and refuses a figure out of range', async () => {
      const { fixture, el } = await page();
      (el.querySelectorAll<HTMLButtonElement>('.ra-tabs button')[2]).click();
      await settle(fixture);
      http.expectOne(`${RATINGS_ADMIN_API}/allotment`).flush([
        { kind: 'assessment', mode: 'off', threshold: 0 }, { kind: 'surveillance', mode: 'off', threshold: 0 },
        { kind: 'handholding', mode: 'weighted', threshold: 0 }, { kind: 'incentive', mode: 'off', threshold: 0 },
      ]);
      await settle(fixture);
      const box = el.querySelector('[data-kind="assessment"]')!;
      const radio = box.querySelector<HTMLInputElement>('input[value="skip"]')!;
      radio.click();
      await settle(fixture);
      const threshold = box.querySelector<HTMLInputElement>('.ra-threshold')!;
      expect(threshold.disabled).toBe(false);
      threshold.value = '9';
      threshold.dispatchEvent(new Event('input'));
      await settle(fixture);
      box.querySelector<HTMLButtonElement>('.ra-btn')!.click();
      await settle(fixture);
      expect(el.querySelector('.alert-danger')?.textContent).toContain('between 0.5 and 5');
      threshold.value = '2';
      threshold.dispatchEvent(new Event('input'));
      await settle(fixture);
      box.querySelector<HTMLButtonElement>('.ra-btn')!.click();
      const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${RATINGS_ADMIN_API}/allotment`);
      expect(put.request.body).toEqual({ kind: 'assessment', mode: 'skip', threshold: 2 });
      put.flush(null, { status: 204, statusText: 'No Content' });
      await settle(fixture);
      http.expectOne(`${RATINGS_ADMIN_API}/allotment`).flush([]);
      await settle(fixture);
    });
  });
});
