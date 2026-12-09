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
    http.expectOne('/api/staff/feedback/responses').flush({
      rows: [row(1, 'assessment', 5), row(2, 'assessment', 3), row(3, 'certificate', 4), row(4, 'certificate', null),
        row(5, 'milestone', 4, { answers: JSON.stringify([
          { key: 'overall', label: 'How helpful?', type: 'rating', value: '4' },
          { key: 'again', label: 'Again?', type: 'yesno', value: 'Yes' },
          { key: 'best', label: 'Best part', type: 'multichoice', values: ['Visits', 'Guidance'] },
        ]) })], capped: false,
    });
    http.expectOne('/api/staff/feedback/responses/options').flush({
      states: ['Gujarat'], levels: ['BRONZE'], entities: [{ subjectKind: 'Assessor', subjectSystem: 'main', userId: 'AS1', userName: 'Ravi Kumar' }],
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
    http.expectOne('/api/staff/feedback/responses').flush({ rows: [row(1, 'assessment', 5)], capped: false });
    http.expectOne('/api/staff/feedback/responses/options').flush({ states: [], levels: [], entities: [] });
    await settle();
    expect(el.querySelectorAll('[role=tab]').length).toBe(0);
    expect(el.querySelectorAll('tbody tr').length).toBe(1);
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
    expect(el.textContent).toContain('Question of assessment');
    expect(el.textContent).not.toContain('Old question');   // off: not on the card

    (el.querySelectorAll('input[role=switch]')[0] as HTMLInputElement).click();
    await settle();
    const toggle = http.expectOne('/api/staff/feedback/settings/steps/assessment');
    expect(toggle.request.body).toEqual({ enabled: false, fields: settings.steps[0].fields });
    toggle.flush({ message: 'Saved' });
    await settle();
    http.expectOne('/api/staff/feedback/settings').flush(settings);
    await settle();

    button('Edit form', el.querySelectorAll('.fa-form')[1]).click();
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
});
