import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { GivenFeedback, MyFeedback, PendingFeedback } from './feedback-api';
import { FeedbackPage } from './feedback-page';

const waiting = (id: number, more: Partial<PendingFeedback> = {}): PendingFeedback => ({
  id, step: 'assessment', level: 'Silver', milestone: null, schemeCode: null, topic: null, question: 'How was it?', reasons: [],
  createdOn: '2026-12-20T05:00:00Z', status: 'Pending', module: 'Certification',
  fields: [{ key: 'overall', label: 'How was it?', type: 'rating', options: [], required: true }], ...more,
});

const given = (id: number, more: Partial<GivenFeedback> = {}): GivenFeedback => ({
  id, step: 'assessment', level: 'Bronze', milestone: null, schemeCode: null, topic: null, name: null, module: 'Certification',
  stageName: 'Submitted by the assessor', askedOn: '2026-11-28T05:00:00Z', givenOn: '2026-11-29T10:35:00Z', channel: 'App', stars: 5,
  answers: [
    { key: 'overall', label: 'How satisfied are you?', type: 'rating', value: '5' },
    { key: 'explained', label: 'Did the assessor explain the findings?', type: 'yesno', value: 'Yes' },
    { key: 'reasons', label: 'What stood out?', type: 'multichoice', values: ['On time', 'Well prepared'] },
    { key: 'comment', label: 'Comment', type: 'comment', value: 'Very helpful.' },
    { key: 'better', label: 'Anything we could do better?', type: 'comment', value: null },
  ],
  ...more,
});

// 2026-12-14 (the user: "Feedback tab is missing"): the menu's Feedback page, as the app's "Your feedback".
// 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given"): the forms to
// answer (put off ones too) and the feedback given, with the stage, read only.
describe('FeedbackPage', () => {
  let fixture: ComponentFixture<FeedbackPage>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function open(mine: MyFeedback) {
    TestBed.configureTestingModule({ imports: [FeedbackPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    fixture = TestBed.createComponent(FeedbackPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
    http.expectOne('/api/msme/feedback/mine').flush(mine);
    await settle();
  }

  const button = (text: string, root: ParentNode = el) => [...root.querySelectorAll('button')].find((b) => b.textContent!.includes(text))!;

  it('says so when nothing waits and nothing was given', async () => {
    await open({ waiting: [], given: [] });
    expect(el.querySelector('h1, h2')!.textContent).toContain('Your feedback');
    expect(el.querySelector('[data-none]')!.textContent!.trim()).toBe('Nothing to answer just now. Thank you.');
    expect(el.querySelector('[data-none-given]')!.textContent!.trim()).toBe('You have not given any feedback yet.');
  });

  it('lists the forms to answer and the feedback given, with their stage, and filters by module', async () => {
    await open({
      waiting: [waiting(7, { stageName: 'Desktop verification completed' }), waiting(8, { step: 'milestone', module: 'Handholding', level: 'Gold', milestone: 1, status: 'Skipped' })],
      given: [given(11), given(12, { step: 'incentive', module: 'Incentives', topic: 'Financial Assistance', stageName: 'Paid', channel: 'Email', stars: 3 })],
    });
    expect(el.querySelector('[data-count-waiting]')!.textContent).toBe('2');
    expect(el.querySelector('[data-count-given]')!.textContent).toBe('2');
    expect(el.querySelector('[data-waiting="7"] .fp-stage')!.textContent).toBe('Silver · Desktop verification completed');
    expect(el.querySelector('[data-waiting="8"] .fp-stage')!.textContent).toBe('Gold handholding · Milestone 1 · Handholding milestone completed');
    // An item put off before (2026-12-22: no more "Not now") is listed like any other, unmarked.
    expect(el.querySelector('[data-waiting="8"] [data-skipped]')).toBeNull();
    expect(el.querySelector('[data-waiting="8"]')!.textContent).not.toContain('Not now');
    const row = el.querySelector('[data-given="11"]')!.textContent!;
    expect(row).toContain('Bronze · Submitted by the assessor');
    expect(row).toContain('29 Nov 2026, 4:05 PM');   // Indian time
    expect(row).toContain('ZED MSME app');
    expect(el.querySelector('[data-given="12"]')!.textContent).toContain('Financial Assistance · Paid');
    expect(el.querySelector('[data-given="12"]')!.textContent).toContain('E-mail link');

    button('Incentives').click();
    await settle();
    expect(el.querySelectorAll('[data-waiting]').length).toBe(0);
    expect([...el.querySelectorAll('[data-given]')].map((r) => r.getAttribute('data-given'))).toEqual(['12']);
  });

  it('shows a given feedback read only in the side panel', async () => {
    await open({ waiting: [], given: [given(11)] });
    button('View', el.querySelector('[data-given="11"]')!).click();
    await settle();
    const panel = el.querySelector('[data-drawer="fb-given"]')!;
    expect(panel.textContent).toContain('Bronze · Submitted by the assessor');
    expect(panel.textContent).toContain('Excellent');
    expect(panel.querySelector('[data-answer="explained"] .fg-ans.yes')!.textContent).toContain('Yes');
    expect(panel.querySelectorAll('[data-answer="reasons"] .fg-ans').length).toBe(2);
    expect(panel.querySelector('[data-answer="comment"]')!.textContent).toContain('Very helpful.');
    expect(panel.querySelector('[data-answer="better"]')!.textContent).toContain('Not answered');
    expect(panel.querySelector('textarea, input')).toBeNull();
    expect(el.textContent).toContain("Feedback can't be changed once it is given.");
    button('Close', el.querySelector('.fp-foot')!).click();
    await settle();
    expect(el.querySelector('[data-drawer="fb-given"]')).toBeNull();
  });

  it('answers a form in the side panel and moves it to the feedback given', async () => {
    await open({ waiting: [waiting(7)], given: [] });
    button('Give feedback').click();
    await settle();
    const panel = el.querySelector('[data-drawer="fb-answer"]')!;
    (panel.querySelectorAll('[role=radio]')[3] as HTMLElement).click();
    await settle();
    button('Submit feedback', panel).click();
    const post = http.expectOne('/api/msme/feedback/pending/7');
    expect(post.request.body).toEqual({ answers: { overall: 4 } });
    post.flush({ message: 'Thank you for your feedback.' });
    await settle();
    http.expectOne('/api/msme/feedback/mine').flush({ waiting: [], given: [given(7, { stars: 4 })] });
    await settle();
    expect(el.querySelector('[data-drawer="fb-answer"]')).toBeNull();
    expect(el.querySelector('.alert-success')!.textContent).toContain('Feedback you gave');
    expect(el.querySelector('[data-given="7"]')).not.toBeNull();
    http.verify();
  });

  // 2026-12-22 (the user: "Please do not put 'Not Now' button. Keep listed in his login. Whenever he will get time, he will reply.").
  it('has no "Not now": closing the form leaves it waiting, with nothing sent', async () => {
    await open({ waiting: [waiting(7)], given: [] });
    button('Give feedback').click();
    await settle();
    const panel = el.querySelector('[data-drawer="fb-answer"]')!;
    expect([...panel.querySelectorAll('button')].some((b) => b.textContent!.includes('Not now'))).toBe(false);
    (panel.querySelector('.sd-x') as HTMLButtonElement).click();   // the panel's ×
    await settle();
    expect(el.querySelector('[data-drawer="fb-answer"]')).toBeNull();
    expect(el.querySelector('[data-waiting="7"]')).not.toBeNull();
    http.verify();
  });
});
