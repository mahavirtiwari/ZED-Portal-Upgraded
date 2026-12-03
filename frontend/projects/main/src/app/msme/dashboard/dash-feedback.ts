import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { FeedbackAnswer, PendingFeedback } from '../feedback/feedback-api';
import { FeedbackCard } from '../feedback/feedback-card';

/**
 * 2026-12-03 (the product owner approved the Feedback module): the dashboard's "Your feedback" band: one card per step the
 * unit has not answered or skipped yet (assessment completed, certificate issued, handholding milestone, surveillance,
 * incentive paid). Optional: "Not now" hides a card. Nothing is shown when there is no card. "My feedback" opens the tickets.
 */
@Component({
  selector: 'zed-dash-feedback',
  imports: [FeedbackCard, RouterLink, TextPipe],
  host: { class: 'd-block' },
  template: `
    @if (items().length || thanks()) {
      <section class="fb-band" aria-labelledby="fbBandTitle">
        <div class="fb-head">
          <div>
            <h2 id="fbBandTitle">{{ 'Your feedback' | t: 'msme.feedback.band.title' }}</h2>
            <p>{{ 'Tell us how it went. It takes a few seconds and helps us improve.' | t: 'msme.feedback.band.sub' }}</p>
          </div>
          <a class="fb-link" routerLink="/msme/feedback">{{ 'My feedback and complaints' | t: 'msme.feedback.band.myLink' }}</a>
        </div>
        <div class="fb-body">
          @if (thanks()) { <div class="alert alert-success" role="status">{{ thanks() }}</div> }
          <div class="fb-grid">
            @for (f of items(); track f.id) {
              <zed-feedback-card [item]="f" [busy]="busy() === f.id" [error]="errors()[f.id] ?? ''" (sent)="answer(f, $event)" (skipped)="skip(f)" />
            }
          </div>
        </div>
      </section>
    }
  `,
  styles: `
    .fb-band { margin-bottom: 28px; border-radius: 14px; box-shadow: 0 3px 10px rgba(16, 61, 64, .09); }
    .fb-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 12px; min-height: 68px; padding: 12px 30px 12px 24px;
      border-radius: 14px 14px 0 0; background: linear-gradient(90deg, #f5c66a, #d99a22); color: #fff; }
    .fb-head h2 { margin: 0; font-size: 19px; font-weight: 700; color: #fff; }
    .fb-head p { margin: 3px 0 0; font-size: 12.5px; font-weight: 500; color: #fff; }
    .fb-link { color: #fff; font-size: 13px; font-weight: 700; text-decoration: underline; }
    .fb-body { padding: 24px; background: #fffaf0; border: 1px solid #efe1c3; border-top: 0; border-radius: 0 0 14px 14px; }
    .fb-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 20px; }
    @media (max-width: 991.98px) { .fb-grid { grid-template-columns: minmax(0, 1fr); } .fb-body { padding: 16px; } .fb-head { padding: 12px 16px; } }
  `,
})
export class DashFeedback implements OnInit {
  private readonly http = inject(HttpClient);

  protected readonly items = signal<PendingFeedback[]>([]);
  protected readonly busy = signal<number | null>(null);
  protected readonly errors = signal<Record<number, string>>({});
  protected readonly thanks = signal('');

  ngOnInit(): void {
    // The band is extra: a failure leaves the dashboard as it was.
    this.http.get<PendingFeedback[]>('/api/msme/feedback/pending').subscribe({ next: (r) => this.items.set(r ?? []), error: () => this.items.set([]) });
  }

  protected async answer(f: PendingFeedback, a: FeedbackAnswer): Promise<void> {
    this.busy.set(f.id);
    this.errors.update((e) => ({ ...e, [f.id]: '' }));
    try {
      await firstValueFrom(this.http.post<MessageResponse>(`/api/msme/feedback/pending/${f.id}`, a));
      this.items.update((list) => list.filter((x) => x.id !== f.id));
      this.thanks.set(t('msme.feedback.band.thanks', 'Thank you for your feedback.'));
    } catch (e) {
      this.errors.update((x) => ({ ...x, [f.id]: apiErrorMessage(e) }));
    } finally {
      this.busy.set(null);
    }
  }

  protected async skip(f: PendingFeedback): Promise<void> {
    this.busy.set(f.id);
    try {
      await firstValueFrom(this.http.post<MessageResponse>(`/api/msme/feedback/pending/${f.id}/skip`, {}));
      this.items.update((list) => list.filter((x) => x.id !== f.id));
    } catch (e) {
      this.errors.update((x) => ({ ...x, [f.id]: apiErrorMessage(e) }));
    } finally {
      this.busy.set(null);
    }
  }
}
