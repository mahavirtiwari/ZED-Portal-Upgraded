import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { FeedbackPage } from './feedback-page';

// 2026-12-14 (the user: "Feedback tab is missing"): the menu's Feedback page, as the app's "Your feedback".
describe('FeedbackPage', () => {
  it('shows the band with a line when nothing waits for an answer', async () => {
    TestBed.configureTestingModule({ imports: [FeedbackPage], providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(FeedbackPage);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController).expectOne('/api/msme/feedback/pending').flush([]);
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('h1, h2')!.textContent).toContain('Your feedback');
    expect(el.querySelector('[data-none]')!.textContent!.trim()).toBe('Nothing to answer just now. Thank you.');
  });
});
