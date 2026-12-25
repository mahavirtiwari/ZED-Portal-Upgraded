import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { AdminFeedbackPage, ResponseRow, StepForm } from './admin-feedback';

const row = (id: number, step: string, stars: number | null, more: Partial<ResponseRow> = {}): ResponseRow => ({
  id, zedId: `ZED${id}`, unitName: `Unit ${id}`, stateName: 'Gujarat', stepKey: step, sourceSystem: 'main', level: 'BRONZE', milestone: null,
  schemeCode: null, topic: null, status: stars === null ? 'Pending' : 'Answered', createdOn: '2026-11-10T05:00:00', mailedOn: null, closedOn: null,
  stars, reasons: stars ? 'On time\nClear guidance' : null, comment: stars ? 'Good work' : null, channel: stars ? 'Web' : null,
  answeredOn: stars ? '2026-11-11T05:00:00' : null, answers: null, subjects: 'AssessmentAgency|main|AG1|Quality Agency\nAssessor|main|AS1|Ravi Kumar', ...more,
});

const step = (stepKey: string, enabled = true): StepForm => ({
  stepKey, enabled, updatedBy: null, updatedOn: null,
  fields: [
    { key: 'overall', label: `Question of ${stepKey}`, type: 'rating', options: [], required: true, enabled: true },
    { key: 'reasons', label: 'What stood out?', type: 'multichoice', options: ['A', 'B'], required: false, enabled: true },
    { key: 'old', label: 'Old question', type: 'comment', options: [], required: false, enabled: false },
  ],
});

const LIMITS = { fields: 15, label: 300, options: 12, option: 100, minOptions: 2 };

describe('AdminFeedbackPage', () => {
  let fixture: ComponentFixture<AdminFeedbackPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  const button = (text: string, root: ParentNode = el) =>
    [...root.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
  const tab = (text: string) => [...el.querySelectorAll('[role=tab]')].find((b) => b.textContent!.trim() === text) as HTMLElement;

  let roleId = 1;   // the Admin

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminFeedbackPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AuthService, useValue: { currentUser: () => ({ roleId }) } }],
    }).compileComponents();
    fixture = TestBed.createComponent(AdminFeedbackPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
    // 2026-12-11: the module tab's lists first (no tab chosen: the login's first), then its answers.
    http.expectOne('/api/staff/feedback/responses/options').flush({
      states: ['Gujarat'], levels: ['BRONZE'],
      entities: [{ subjectKind: 'Assessor', subjectSystem: 'main', userId: 'AS1', userName: 'Ravi Kumar' }, { subjectKind: 'Assessor', subjectSystem: 'main', userId: 'AS2', userName: 'Sita Rao' }],
      modules: ['Certification', 'Handholding', 'Surveillance', 'Incentives'], module: 'Certification', anonymous: false,
    });
    await settle();
    const first = http.expectOne((r) => r.url === '/api/staff/feedback/responses');
    expect(first.request.params.get('module')).toBe('Certification');
    first.flush({
      rows: [row(1, 'assessment', 5), row(2, 'assessment', 3), row(3, 'certificate', 4), row(4, 'certificate', null),
        row(5, 'milestone', 4, { answers: JSON.stringify([
          { key: 'overall', label: 'How helpful?', type: 'rating', value: '4' },
          { key: 'again', label: 'Again?', type: 'yesno', value: 'Yes' },
          { key: 'best', label: 'Best part', type: 'multichoice', values: ['Visits', 'Guidance'] },
        ]) })], capped: false,
    });
    await settle();
  });

  afterEach(() => http.verify());

  it('lists the responses with who they are about, and the averages by step', () => {
    const body = el.querySelector('tbody')!.textContent!;
    expect(el.querySelectorAll('tbody tr').length).toBe(5);
    expect(body).toContain('ZED1');
    expect(body).toContain('Ravi Kumar');
    expect(body).toContain('Quality Agency');
    expect(body).toContain('On time');
    expect(body).toContain('Waiting');
    expect(el.querySelector('.fa-kpi-value')!.textContent!.trim()).toBe('4');
    const bars = [...el.querySelectorAll('.fa-trend')[0].querySelectorAll('.fa-bar-row')].map((r) => [...r.children].map((c) => c.textContent!.trim()).join(' | '));
    expect(bars).toEqual(['Assessment completed |  | 4 (2)', 'Certificate issued |  | 4 (1)', 'Handholding milestone |  | 4 (1)']);
    // 2026-12-09: a form's answers, question by question.
    const answers = [...el.querySelectorAll('tbody tr')[4].querySelectorAll('.fa-answer')].map((a) => a.textContent!.replace(/\s+/g, ' ').trim());
    expect(answers).toEqual(['How helpful? 4 / 5', 'Again? Yes', 'Best part Visits, Guidance']);
  });

  it('shows a login given the Feedback tick the responses only', async () => {
    roleId = 7;   // a Master Admin
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [AdminFeedbackPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AuthService, useValue: { currentUser: () => ({ roleId }) } }],
    }).compileComponents();
    fixture = TestBed.createComponent(AdminFeedbackPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
    http.expectOne('/api/staff/dashboard-reach').flush({ kind: 'agencies', canShowAll: false, ownAgencies: 1, notLinked: 0 });   // 2026-12-25
    http.expectOne('/api/staff/feedback/responses/options').flush({ states: [], levels: [], entities: [], modules: ['Certification'], module: 'Certification' });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/feedback/responses').flush({ rows: [row(1, 'assessment', 5)], capped: false, module: 'Certification' });
    await settle();
    // No Responses / Feedback forms tabs; its one module tab only (2026-12-11).
    expect([...el.querySelectorAll('[role=tab]')].map((b) => b.textContent!.trim())).toEqual(['Certification']);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    roleId = 1;
  });

  it('shows the module tabs and opens another module with its own lists and answers (2026-12-11)', async () => {
    const tabs = [...el.querySelectorAll('zed-feedback-module-tabs button')].map((b) => b.textContent!.trim());
    expect(tabs).toEqual(['Certification', 'Handholding', 'Surveillance', 'Incentives']);
    ([...el.querySelectorAll('zed-feedback-module-tabs button')][1] as HTMLButtonElement).click();
    await settle();
    const options = http.expectOne((r) => r.url === '/api/staff/feedback/responses/options');
    expect(options.request.params.get('module')).toBe('Handholding');
    options.flush({ states: [], levels: [], entities: [], modules: ['Certification', 'Handholding', 'Surveillance', 'Incentives'], module: 'Handholding' });
    await settle();
    const answers = http.expectOne((r) => r.url === '/api/staff/feedback/responses');
    expect(answers.request.params.get('module')).toBe('Handholding');
    answers.flush({ rows: [row(9, 'milestone', 4)], capped: false, module: 'Handholding' });
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
  });

  it('hides the unit from an agency and its people (anonymous)', async () => {
    roleId = 2;   // an agency the Admin switched on
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [AdminFeedbackPage],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: AuthService, useValue: { currentUser: () => ({ roleId }) } }],
    }).compileComponents();
    fixture = TestBed.createComponent(AdminFeedbackPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
    http.expectOne('/api/staff/feedback/responses/options').flush({ states: [], levels: [], entities: [], modules: ['Certification'], module: 'Certification', anonymous: true });
    await settle();
    http.expectOne((r) => r.url === '/api/staff/feedback/responses').flush({
      rows: [row(1, 'assessment', 5, { zedId: '', unitName: null, stateName: null })], capped: false, module: 'Certification', anonymous: true,
    });
    await settle();
    expect(el.querySelectorAll('zed-feedback-module-tabs button').length).toBe(1);
    expect(el.querySelector('select[name=fState]')).toBeNull();
    expect([...el.querySelectorAll('thead th')].map((th) => th.textContent!.trim())).not.toContain('Unit');
    expect(el.textContent).toContain('feedback stays anonymous');
    roleId = 1;
  });

  it('filters the responses on the server', async () => {
    const select = el.querySelector('select[name=fEntity]') as HTMLSelectElement;
    expect(select.options[1].textContent).toContain('Assessor: Ravi Kumar');
    select.value = select.options[1].value;
    select.dispatchEvent(new Event('change'));
    const stars = el.querySelector('select[name=fStars]') as HTMLSelectElement;
    stars.value = stars.options[1].value;
    stars.dispatchEvent(new Event('change'));
    await settle();
    button('Show').click();
    await settle();
    const req = http.expectOne((r) => r.url === '/api/staff/feedback/responses');
    expect(req.request.params.get('entity')).toBe('main|AS1');
    expect(req.request.params.get('stars')).toBe('5');
    req.flush({ rows: [row(1, 'assessment', 5)], capped: true });
    await settle();
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
    expect(el.textContent).toContain('narrow the filters');
  });

  it("switches a step off and builds its form in the side panel", async () => {
    tab('Feedback forms').click();
    await settle();
    const settings = { steps: [step('assessment'), step('certificate', false)], linkDays: 30, maxLinkDays: 90, limits: LIMITS };
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();
    expect(el.querySelector('.fa-row')!.textContent).toContain('2 questions');   // 2026-12-09: types and counts, not the question texts
    expect(el.textContent).not.toContain('Old question');   // off: not on the card

    (el.querySelectorAll('input[role=switch]')[0] as HTMLInputElement).click();
    await settle();
    const toggle = http.expectOne('/api/staff/feedback/settings/steps/assessment');
    expect(toggle.request.body).toEqual({ enabled: false, fields: settings.steps[0].fields, sendMail: true });
    toggle.flush({ message: 'Saved' });
    await settle();
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();

    button('Edit', el.querySelectorAll('.fa-row')[1]).click();
    await settle();
    const drawer = () => el.querySelector('zed-side-drawer') as HTMLElement;
    expect(drawer().querySelectorAll('.fb-field').length).toBe(3);
    button('Remove', drawer().querySelectorAll('.fb-field')[2]).click();   // the old comment
    await settle();
    button('Add a question').click();
    await settle();
    const added = drawer().querySelectorAll('.fb-field')[2];
    const q = added.querySelector('input.form-control') as HTMLInputElement;
    q.value = 'Would you recommend ZED?';
    q.dispatchEvent(new Event('input'));
    const type = added.querySelector('select') as HTMLSelectElement;
    type.value = 'choice';
    type.dispatchEvent(new Event('change'));
    await settle();
    const choices = drawer().querySelectorAll('.fb-field')[2].querySelector('textarea') as HTMLTextAreaElement;
    choices.value = 'Surely\n\n Maybe ';
    choices.dispatchEvent(new Event('input'));
    await settle();
    button('↑', drawer().querySelectorAll('.fb-field')[2]).click();   // above "What stood out?"
    await settle();
    button('Save', drawer()).click();
    await settle();
    const save = http.expectOne('/api/staff/feedback/settings/steps/certificate');
    expect(save.request.body).toEqual({
      enabled: false,
      sendMail: true,
      fields: [
        { key: 'overall', label: 'Question of certificate', type: 'rating', required: true, enabled: true, options: [] },
        { key: '', label: 'Would you recommend ZED?', type: 'choice', required: false, enabled: true, options: ['Surely', 'Maybe'] },
        { key: 'reasons', label: 'What stood out?', type: 'multichoice', required: false, enabled: true, options: ['A', 'B'] },
      ],
    });
    save.flush({ message: 'Saved' });
    await settle();
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();
    expect(el.querySelector('zed-side-drawer')).toBeNull();
  });

  it('adds a form asked at a status of its module and deletes an added one', async () => {
    tab('Feedback forms').click();
    await settle();
    const modules = [
      { key: 'Certification', statuses: [{ code: '15', name: 'Site assessment quality check' }, { code: '16', name: 'Certified' }],
        levels: [{ code: 'BRONZE', name: 'Bronze', statuses: [{ code: '5', name: 'Desktop assessment quality check' }] }] },
      { key: 'Handholding', statuses: [{ code: '13', name: 'Submitted by the consultant' }], levels: null },
      { key: 'Surveillance', statuses: [], levels: null },
      { key: 'Incentives', statuses: [{ code: 'Approved', name: 'Approved, payment pending' }], levels: null },
    ];
    const addedForm: StepForm = {
      ...step('form_1'), name: 'Consultant visit', module: 'Handholding', level: null, triggerStatus: '13', triggerName: 'Submitted by the consultant', custom: true, sendMail: false,
    };
    const certificate: StepForm = { ...step('certificate'), module: 'Certification', triggerStatus: '16', triggerName: 'Certified' };
    const stats = [
      { stepKey: 'certificate', answered: 7, rated: 6, answeredThisMonth: 4, pending: 1, average: 4.3 },
      { stepKey: 'form_1', answered: 3, rated: 2, answeredThisMonth: 1, pending: 2, average: 3 },
    ];
    const settings = { steps: [certificate, addedForm], linkDays: 30, maxLinkDays: 90, limits: LIMITS, modules, stats };
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();
    // Each form says what asks it; an added form is marked and named.
    // 2026-12-09 (redesign): one list grouped by module, each row with its status, question types, answers and average.
    expect([...el.querySelectorAll('.fh-group')].map((g) => g.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['Certification 1 form', 'Handholding 1 form']);
    const cards = el.querySelectorAll('.fa-row');
    expect(cards[0].querySelector('.fa-when')!.textContent!.trim()).toBe('Certified');
    expect(cards[0].querySelector('.fa-tag')!.textContent!.trim()).toBe('Built-in');
    expect([...cards[0].querySelectorAll('.fh-chip')].map((c) => c.textContent!.trim())).toEqual(['Stars', 'Several choices']);   // the old comment is off
    expect(cards[0].textContent).toContain('2 questions');
    expect(cards[0].textContent).toContain('4 this month');
    expect(cards[0].textContent).toContain('4.3');
    expect(button('Delete', cards[0])).toBeUndefined();
    expect(cards[1].querySelector('.fa-name')!.textContent).toContain('Consultant visit');
    expect(cards[1].querySelector('.fa-tag.added')).not.toBeNull();
    expect(cards[1].textContent).toContain('No request e-mail');
    expect(cards[1].querySelector('.fa-when')!.textContent!.trim()).toBe('Submitted by the consultant');
    // The summary strip: forms on, answers this month, the average of every answer with stars (4.3 x 6 + 3 x 2) / 8, waiting.
    expect([...el.querySelectorAll('.fh-kpis dd')].map((d) => d.textContent!.replace(/\s+/g, ' ').trim())).toEqual(['2 of 2', '5 10 in all', '4 ★ of 5', '3']);

    // Preview: the card as the unit sees it, nothing saved.
    button('Preview', cards[1]).click();
    await settle();
    expect(el.querySelector('zed-side-drawer zed-feedback-card')!.textContent).toContain('Consultant visit');
    button('Close', el.querySelector('zed-side-drawer') as HTMLElement).click();
    await settle();
    expect(el.querySelector('zed-side-drawer')).toBeNull();

    button('Add feedback form').click();
    await settle();
    const drawer = () => el.querySelector('zed-side-drawer') as HTMLElement;
    expect(drawer().querySelectorAll('.fb-field').length).toBe(2);   // a star rating and a comment to start from
    const name = drawer().querySelector('#faName') as HTMLInputElement;
    name.value = 'Bronze desktop check';
    name.dispatchEvent(new Event('input'));
    const status = () => drawer().querySelector('#faStatus') as HTMLSelectElement;
    expect([...status().options].map((o) => o.textContent!.trim())).toEqual(['Choose the status', 'Site assessment quality check', 'Certified']);
    const level = drawer().querySelector('#faLevel') as HTMLSelectElement;
    level.value = 'BRONZE';
    level.dispatchEvent(new Event('change'));
    await settle();
    expect([...status().options].map((o) => o.value)).toEqual(['', '5']);   // the level's own statuses
    status().value = '5';
    status().dispatchEvent(new Event('change'));
    await settle();
    button('Add form', drawer()).click();
    await settle();
    const add = http.expectOne('/api/staff/feedback/settings/forms');
    expect(add.request.method).toBe('POST');
    expect(add.request.body).toEqual(expect.objectContaining({
      name: 'Bronze desktop check', module: 'Certification', level: 'BRONZE', status: '5', enabled: true, sendMail: true,
    }));
    expect((add.request.body as { fields: { type: string }[] }).fields.map((f) => f.type)).toEqual(['rating', 'comment']);
    add.flush({ message: 'Feedback form added.', stepKey: 'form_2' });
    await settle();
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();
    http.expectOne('/api/staff/feedback/responses/options').flush({ states: [], levels: [], entities: [], forms: [
      { stepKey: 'form_1', name: 'Consultant visit', module: 'Handholding', custom: true, deleted: false },
    ] });
    await settle();
    expect(el.querySelector('zed-side-drawer')).toBeNull();
    expect(el.textContent).toContain('Feedback form added.');

    // A module without the level: Incentives' statuses; the server's refusal stays in the panel.
    button('Add feedback form').click();
    await settle();
    const module = drawer().querySelector('#faModule') as HTMLSelectElement;
    module.value = 'Incentives';
    module.dispatchEvent(new Event('change'));
    await settle();
    expect(drawer().querySelector('#faLevel')).toBeNull();
    expect([...status().options].map((o) => o.value)).toEqual(['', 'Approved']);
    button('Add form', drawer()).click();
    await settle();
    http.expectOne('/api/staff/feedback/settings/forms').flush({ title: 'Please enter the form\'s name (up to 100 characters).' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(drawer().querySelector('.alert-danger')!.textContent).toContain('Please enter the form');
    button('Cancel', drawer()).click();
    await settle();

    // The added form: its name and trigger in the panel; a standard form has no Delete.
    button('Edit', el.querySelectorAll('.fa-row')[0]).click();
    await settle();
    expect(button('Delete form', drawer())).toBeUndefined();
    expect(drawer().querySelector('.fa-trigger')!.textContent).toContain('Certified');
    button('Cancel', drawer()).click();
    await settle();
    button('Edit', el.querySelectorAll('.fa-row')[1]).click();
    await settle();
    expect((drawer().querySelector('#faName') as HTMLInputElement).value).toBe('Consultant visit');
    expect(status().value).toBe('13');
    button('Delete form', drawer()).click();
    await settle();
    expect(drawer().textContent).toContain('The answers already given stay in the responses.');
    button('Yes, delete', drawer()).click();
    await settle();
    const del = http.expectOne('/api/staff/feedback/settings/forms/form_1');
    expect(del.request.method).toBe('DELETE');
    del.flush({ message: 'Feedback form deleted. Its answers stay in the responses.' });
    await settle();
    http.expectOne('/api/staff/feedback/settings').flush({ ...settings, steps: [certificate] });
    await settle();
    http.expectOne('/api/staff/feedback/responses/options').flush({ states: [], levels: [], entities: [], forms: [
      { stepKey: 'form_1', name: 'Consultant visit', module: 'Handholding', custom: true, deleted: true },
    ] });
    await settle();
    expect(el.querySelectorAll('.fa-row').length).toBe(1);
    // Its answers keep its name in the step filter.
    tab('Responses').click();
    await settle();
    expect([...(el.querySelector('select[name=fStep]') as HTMLSelectElement).options].map((o) => o.textContent!.replace(/\s+/g, ' ').trim())).toContain('Consultant visit (deleted)');
  });
});
