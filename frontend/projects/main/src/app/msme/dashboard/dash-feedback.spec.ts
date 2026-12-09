import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { PendingFeedback } from '../feedback/feedback-api';
import { DashFeedback } from './dash-feedback';

const card = (id: number, step: string, more: Partial<PendingFeedback> = {}): PendingFeedback => ({
  id, step, level: 'SILVER', milestone: null, schemeCode: null, topic: null, question: `Question ${id}`, reasons: [],
  createdOn: '2026-12-01T05:00:00', status: 'Pending', ...more,
});

describe('DashFeedback', () => {
  let fixture: ComponentFixture<DashFeedback>;
  let http: HttpTestingController;
  let el: HTMLElement;

  async function settle() {
    fixture.detectChanges();
    await new Promise((r) => setTimeout(r));
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DashFeedback],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    }).compileComponents();
    fixture = TestBed.createComponent(DashFeedback);
    http = TestBed.inject(HttpTestingController);
    el = fixture.nativeElement;
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('shows nothing when no feedback is asked (or the call fails)', async () => {
    http.expectOne('/api/msme/feedback/pending').flush('no', { status: 500, statusText: 'Error' });
    await settle();
    expect(el.querySelector('.fb-band')).toBeNull();
  });

  it('shows one card per step and answers one', async () => {
    http.expectOne('/api/msme/feedback/pending').flush([card(1, 'assessment'), card(2, 'milestone', { milestone: 2 })]);
    await settle();
    expect(el.querySelectorAll('zed-feedback-card').length).toBe(2);
    expect(el.textContent).toContain('Milestone 2');
    expect(el.querySelector('a[href="/msme/feedback"]')).toBeNull();   // 2026-12-09: no tickets page

    const first = el.querySelectorAll('zed-feedback-card')[0] as HTMLElement;
    (first.querySelectorAll('[role=radio]')[4] as HTMLElement).click();
    fixture.detectChanges();
    [...first.querySelectorAll('button')].find((b) => b.textContent!.includes('Submit feedback'))!.click();
    await settle();
    const post = http.expectOne('/api/msme/feedback/pending/1');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual({ answers: { overall: 5 } });
    post.flush({ message: 'Saved' });
    await settle();

    expect(el.querySelectorAll('zed-feedback-card').length).toBe(1);
    expect(el.textContent).toContain('Thank you for your feedback.');
  });

  it('hides a card with "Not now"', async () => {
    http.expectOne('/api/msme/feedback/pending').flush([card(3, 'certificate')]);
    await settle();
    [...el.querySelectorAll('button')].find((b) => b.textContent!.includes('Not now'))!.click();
    await settle();
    http.expectOne('/api/msme/feedback/pending/3/skip').flush({ message: 'Skipped' });
    await settle();
    expect(el.querySelector('zed-feedback-card')).toBeNull();
    expect(el.querySelector('.fb-band')).toBeNull();
  });
});
