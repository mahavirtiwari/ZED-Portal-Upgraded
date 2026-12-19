import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { AuthService, MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../content/page-text';
import { PublicLayout } from '../msme/public-layout/public-layout';
import { FeedbackAnswer, PendingFeedback } from '../msme/feedback/feedback-api';
import { FeedbackCard } from '../msme/feedback/feedback-card';
import { linkTokenHeaders, takeLinkToken } from './link-token';

interface LinkResponse {
  item: PendingFeedback;
  answered: boolean;
}

/**
 * 2026-12-03 (the product owner approved the Feedback module): the page of a feedback request mail's link
 * (/feedback/answer?t=…), answered without a sign-in. The signed token names one feedback item only (no ZED ID, PAN or e-mail
 * in the address) and expires (Admin → Feedback → Settings). Shows the same card as the MSME dashboard.
 */
@Component({
  selector: 'zed-feedback-answer',
  imports: [PublicLayout, FeedbackCard, TextPipe],
  template: `
    <zed-public-layout [title]="'Your feedback' | t: 'public.feedback.title'">
      <div class="container fa-page">
        @if (loading()) {
          <p class="text-muted">{{ 'Loading…' | t: 'public.feedback.loading' }}</p>
        } @else if (done()) {
          <div class="zed-card"><div class="alert alert-success mb-0" role="status">{{ done() }}</div></div>
        } @else if (problem()) {
          <div class="zed-card"><div class="alert alert-warning mb-0" role="alert">{{ problem() }}</div></div>
        } @else if (item(); as f) {
          <p class="fa-intro">{{ 'Thank you for taking a moment to tell us how it went.' | t: 'public.feedback.intro' }}</p>
          <zed-feedback-card [item]="f" [busy]="busy()" [error]="error()" (sent)="send($event)" (skipped)="skip()" />
        }
      </div>
    </zed-public-layout>
  `,
  styles: `
    .fa-page { max-width: 760px; margin: 0 auto 32px; }
    .fa-intro { font-size: 14px; color: #3b4f52; }
  `,
})
export class FeedbackAnswerPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute).snapshot;
  /** 2026-12-19 (security audit L-10): #t= of new links, ?t= of earlier ones; taken out of the address (takeLinkToken). */
  private readonly token = takeLinkToken(this.route.queryParamMap.get('t'), this.route.fragment);

  protected readonly loading = signal(true);
  protected readonly item = signal<PendingFeedback | null>(null);
  protected readonly problem = signal('');
  protected readonly error = signal('');
  protected readonly done = signal('');
  protected readonly busy = signal(false);

  async ngOnInit(): Promise<void> {
    try {
      const r = await firstValueFrom(this.http.get<LinkResponse>('/api/feedback-link', { headers: linkTokenHeaders(this.token) }));
      if (r.answered) this.done.set(t('public.feedback.already', 'Thank you, this feedback was already given.'));
      else this.item.set(r.item);
    } catch (e) {
      this.problem.set(apiErrorMessage(e));
    } finally {
      this.loading.set(false);
    }
  }

  protected async send(a: FeedbackAnswer): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.auth.ensureLoaded();   // the XSRF cookie of the POST
      await firstValueFrom(this.http.post<MessageResponse>('/api/feedback-link', { t: this.token, ...a }));
      this.done.set(t('public.feedback.thanks', 'Thank you for your feedback.'));
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }

  protected async skip(): Promise<void> {
    this.busy.set(true);
    try {
      await this.auth.ensureLoaded();
      await firstValueFrom(this.http.post<MessageResponse>('/api/feedback-link/skip', { t: this.token }));
      this.done.set(t('public.feedback.skipped', 'No problem. You can still give your feedback later from your dashboard.'));
    } catch (e) {
      this.error.set(apiErrorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
