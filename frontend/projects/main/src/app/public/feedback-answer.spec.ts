import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { AuthService } from '@zed/shared';
import { FeedbackAnswerPage } from './feedback-answer';

describe('FeedbackAnswerPage', () => {
  let fixture: ComponentFixture<FeedbackAnswerPage>;
  let http: HttpTestingController;
  let el: HTMLElement;
  const link = (req: { url: string }) => req.url.startsWith('/api/feedback-link');

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [FeedbackAnswerPage],
      providers: [
        provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ t: 'signed.token' }) } } },
        { provide: AuthService, useValue: { ensureLoaded: () => Promise.resolve(), currentUser: () => null, isSignedIn: () => false } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(FeedbackAnswerPage);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
  });

  it('opens the card of the signed link and answers it without a sign-in', async () => {
    const get = http.expectOne((r) => link(r) && r.method === 'GET');
    // 2026-12-19 (security audit L-10): the token goes in a header, not in the API address.
    expect(get.request.headers.get('X-Zed-Link-Token')).toBe('signed.token');
    expect(get.request.params.has('t')).toBe(false);
    get.flush({ answered: false, item: { id: 3, step: 'certificate', level: 'GOLD', milestone: null, schemeCode: null, topic: null,
      question: 'How was getting your certificate?', reasons: [], createdOn: '2026-12-01T05:00:00', status: 'Pending' } });
    await settle();
    expect(el.textContent).toContain('How was getting your certificate?');
    // 2026-12-22 (the user: "Please do not put 'Not Now' button."): Submit only.
    expect([...el.querySelectorAll('button')].some((b) => b.textContent!.includes('Not now'))).toBe(false);

    (el.querySelectorAll('[role=radio]')[2] as HTMLElement).click();
    fixture.detectChanges();
    [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Submit feedback'))!.click();
    await settle();
    const post = http.expectOne((r) => link(r) && r.method === 'POST');
    // 2026-12-09: the answers to the card's form (an older card: its question as the star rating).
    expect(post.request.body).toEqual({ t: 'signed.token', answers: { overall: 3 } });
    post.flush({ message: 'Saved' });
    await settle();
    expect(el.textContent).toContain('Thank you for your feedback.');
  });

  it('says so when the link has expired or was already answered', async () => {
    http.expectOne((r) => link(r)).flush({ title: 'This link has expired.' }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(el.querySelector('.alert-warning')).not.toBeNull();
    expect(el.querySelector('zed-feedback-card')).toBeNull();
  });
});
