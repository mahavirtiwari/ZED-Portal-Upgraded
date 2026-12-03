import { Component, computed, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { FeedbackAnswer, PendingFeedback, aboutText, stepName } from './feedback-api';

/**
 * 2026-12-03 (the product owner approved the Feedback module): one feedback card: the step and what it is about, the Admin's
 * question, 1 to 5 stars, the Admin's reason ticks and an optional comment; Submit, and "Not now" (skip). Used on the MSME
 * dashboard and on the e-mail link's page; the parent sends the answer (its API) and passes the outcome back.
 */
@Component({
  selector: 'zed-feedback-card',
  imports: [FormsModule, TextPipe],
  host: { class: 'd-block' },
  template: `
    <form class="fb-card" (ngSubmit)="submit()" novalidate [attr.aria-labelledby]="'fbq' + item().id">
      <div class="fb-step">{{ step() }}@if (about()) { <span class="fb-about">{{ about() }}</span> }</div>
      <p class="fb-q" [id]="'fbq' + item().id">{{ item().question }}</p>
      <div class="fb-stars" role="radiogroup" [attr.aria-label]="'Your rating' | t: 'msme.feedback.card.starsAria'">
        @for (n of [1, 2, 3, 4, 5]; track n) {
          <button type="button" class="fb-star" role="radio" [class.on]="n <= stars()" [attr.aria-checked]="stars() === n"
                  [attr.aria-label]="'{n} of 5 stars' | t: 'msme.feedback.card.starAria' : { n }" (click)="stars.set(n)">
            <svg viewBox="0 0 24 24" width="28" height="28" aria-hidden="true"><path d="M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.3l-5.9 3.3 1.3-6.6-4.9-4.6 6.6-.8z" /></svg>
          </button>
        }
        @if (stars()) { <span class="fb-star-text">{{ starText() }}</span> }
      </div>
      @if (item().reasons.length) {
        <fieldset class="fb-reasons">
          <legend>{{ 'What stood out? (optional)' | t: 'msme.feedback.card.reasonsLabel' }}</legend>
          @for (r of item().reasons; track r) {
            <label class="fb-reason" [class.on]="picked().includes(r)">
              <input type="checkbox" [checked]="picked().includes(r)" (change)="toggle(r)" /> {{ r }}
            </label>
          }
        </fieldset>
      }
      <label class="fb-label" [for]="'fbc' + item().id">{{ 'Comment (optional)' | t: 'msme.feedback.card.commentLabel' }}</label>
      <textarea class="form-control" [id]="'fbc' + item().id" [name]="'comment' + item().id" rows="2" maxlength="1000" [(ngModel)]="comment"
                [placeholder]="'Tell us more' | t: 'msme.feedback.card.commentPlaceholder'"></textarea>
      @if (error()) { <div class="alert alert-danger mt-2 mb-0" role="alert">{{ error() }}</div> }
      <div class="fb-actions">
        @if (canSkip()) {
          <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="skipped.emit()">{{ 'Not now' | t: 'msme.feedback.card.skipButton' }}</button>
        }
        <button type="submit" class="btn btn-primary" [disabled]="busy() || !stars()">{{ 'Submit feedback' | t: 'msme.feedback.card.submitButton' }}</button>
      </div>
    </form>
  `,
  styles: `
    .fb-card { background: #fff; border: 1px solid #dde7e8; border-radius: 12px; padding: 18px 20px; }
    .fb-step { font-size: 12px; font-weight: 800; letter-spacing: .4px; text-transform: uppercase; color: #3f8f96; display: flex; flex-wrap: wrap; gap: 4px 10px; }
    .fb-about { text-transform: none; letter-spacing: 0; font-weight: 600; color: #5f6f70; }
    .fb-q { margin: 6px 0 10px; font-size: 15px; font-weight: 700; color: #17373b; overflow-wrap: anywhere; }
    .fb-stars { display: flex; align-items: center; flex-wrap: wrap; gap: 2px; margin-bottom: 10px; }
    .fb-star { background: none; border: 0; padding: 2px; cursor: pointer; line-height: 0; }
    .fb-star path { fill: #dfe7e8; stroke: #b7c6c8; stroke-width: 1; }
    .fb-star.on path { fill: #f2b33d; stroke: #d99a22; }
    .fb-star:focus-visible { outline: 2px solid #3f8f96; border-radius: 4px; }
    .fb-star-text { margin-left: 8px; font-size: 13px; font-weight: 600; color: #5f6f70; }
    .fb-reasons { border: 0; margin: 0 0 8px; padding: 0; display: flex; flex-wrap: wrap; gap: 8px; }
    .fb-reasons legend { font-size: 13px; font-weight: 600; color: #17373b; margin-bottom: 6px; float: none; width: 100%; }
    .fb-reason { display: inline-flex; align-items: center; gap: 6px; padding: 5px 12px; border: 1px solid #c9d7d9; border-radius: 16px; font-size: 13px; cursor: pointer; }
    .fb-reason.on { background: #e5f3f3; border-color: #3f8f96; }
    .fb-label { display: block; font-size: 13px; font-weight: 600; margin: 4px 0; }
    .fb-actions { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 8px; margin-top: 12px; }
  `,
})
export class FeedbackCard {
  readonly item = input.required<PendingFeedback>();
  readonly busy = input(false);
  readonly error = input('');
  readonly canSkip = input(true);
  readonly sent = output<FeedbackAnswer>();
  readonly skipped = output<void>();

  protected readonly stars = signal(0);
  protected readonly picked = signal<string[]>([]);
  protected comment = '';

  protected readonly step = computed(() => stepName(this.item().step));
  protected readonly about = computed(() => aboutText(this.item()));
  protected readonly starText = computed(() => {
    switch (this.stars()) {
      case 1: return t('msme.feedback.card.star1', 'Very poor');
      case 2: return t('msme.feedback.card.star2', 'Poor');
      case 3: return t('msme.feedback.card.star3', 'Average');
      case 4: return t('msme.feedback.card.star4', 'Good');
      default: return t('msme.feedback.card.star5', 'Excellent');
    }
  });

  protected toggle(reason: string): void {
    this.picked.update((p) => (p.includes(reason) ? p.filter((r) => r !== reason) : [...p, reason]));
  }

  protected submit(): void {
    if (!this.stars()) return;
    this.sent.emit({ stars: this.stars(), reasons: this.picked(), comment: this.comment.trim() });
  }
}
