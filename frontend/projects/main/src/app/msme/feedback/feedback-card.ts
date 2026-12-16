import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { FeedbackAnswer, FeedbackField, PendingFeedback, aboutText, stepName } from './feedback-api';

/**
 * 2026-12-03 (the product owner approved the Feedback module): one feedback card: the step and what it is about; Submit, and
 * "Not now" (skip). 2026-12-09 (the user: "create a section for feedback form where we can customize the fields"): the card is the
 * step's form of the Admin, field by field in its order: 1 to 5 stars, Yes / No, one choice, several choices or a comment, each
 * required or optional. Used on the MSME dashboard and on the e-mail link's page; the parent sends the answer (its API).
 */
@Component({
  selector: 'zed-feedback-card',
  imports: [TextPipe],
  host: { class: 'd-block' },
  template: `
    <form class="fb-card" (submit)="$event.preventDefault(); submit()" novalidate [attr.aria-labelledby]="'fbs' + item().id">
      <div class="fb-step" [id]="'fbs' + item().id">{{ step() }}@if (about()) { <span class="fb-about">{{ about() }}</span> }</div>
      @for (f of fields(); track f.key; let i = $index) {
        <div class="fb-field">
          <div class="fb-q" [id]="qid(i)">
            {{ f.label }}
            @if (!f.required) { <span class="fb-opt">{{ '(optional)' | t: 'msme.feedback.card.optional' }}</span> }
          </div>
          @switch (f.type) {
            @case ('rating') {
              <div class="fb-stars" role="radiogroup" [attr.aria-labelledby]="qid(i)">
                @for (n of [1, 2, 3, 4, 5]; track n) {
                  <button type="button" class="fb-star" role="radio" [class.on]="n <= starsOf(f.key)" [attr.aria-checked]="starsOf(f.key) === n"
                          [attr.aria-label]="'{n} of 5 stars' | t: 'msme.feedback.card.starAria' : { n }" (click)="set(f.key, n)">
                    <svg viewBox="0 0 24 24" width="28" height="28" aria-hidden="true"><path d="M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.3l-5.9 3.3 1.3-6.6-4.9-4.6 6.6-.8z" /></svg>
                  </button>
                }
                @if (starsOf(f.key)) { <span class="fb-star-text">{{ starText(starsOf(f.key)) }}</span> }
              </div>
            }
            @case ('yesno') {
              <div class="fb-chips" role="radiogroup" [attr.aria-labelledby]="qid(i)">
                @for (o of yesNo; track o.value) {
                  <label class="fb-chip" [class.on]="value(f.key) === o.value">
                    <input type="radio" [name]="'fb' + item().id + f.key" [checked]="value(f.key) === o.value" (change)="set(f.key, o.value)" /> {{ o.label() }}
                  </label>
                }
              </div>
            }
            @case ('choice') {
              <div class="fb-chips" role="radiogroup" [attr.aria-labelledby]="qid(i)">
                @for (o of f.options; track o) {
                  <label class="fb-chip" [class.on]="value(f.key) === o">
                    <input type="radio" [name]="'fb' + item().id + f.key" [checked]="value(f.key) === o" (change)="set(f.key, o)" /> {{ o }}
                  </label>
                }
              </div>
            }
            @case ('multichoice') {
              <div class="fb-chips" role="group" [attr.aria-labelledby]="qid(i)">
                @for (o of f.options; track o) {
                  <label class="fb-chip" [class.on]="picked(f.key).includes(o)">
                    <input type="checkbox" [checked]="picked(f.key).includes(o)" (change)="toggle(f.key, o)" /> {{ o }}
                  </label>
                }
              </div>
            }
            @default {
              <textarea class="form-control" [attr.aria-labelledby]="qid(i)" rows="2" maxlength="1000" [value]="value(f.key)"
                        [placeholder]="'Tell us more' | t: 'msme.feedback.card.commentPlaceholder'" (input)="set(f.key, $any($event.target).value)"></textarea>
            }
          }
        </div>
      }
      @if (error()) { <div class="alert alert-danger mt-2 mb-0" role="alert">{{ error() }}</div> }
      <div class="fb-actions">
        @if (canSkip()) {
          <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="skipped.emit()">{{ 'Not now' | t: 'msme.feedback.card.skipButton' }}</button>
        }
        <button type="submit" class="btn btn-primary" [disabled]="busy() || !ready()">{{ 'Submit feedback' | t: 'msme.feedback.card.submitButton' }}</button>
      </div>
    </form>
  `,
  styles: `
    .fb-card { background: #fff; border: 1px solid #dde7e8; border-radius: 12px; padding: 18px 20px; }
    .fb-step { font-size: 12px; font-weight: 800; letter-spacing: .4px; text-transform: uppercase; color: var(--zt-mid2); display: flex; flex-wrap: wrap; gap: 4px 10px; }
    .fb-about { text-transform: none; letter-spacing: 0; font-weight: 600; color: #5f6f70; }
    .fb-field { margin-top: 12px; }
    .fb-q { margin-bottom: 6px; font-size: 14px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .fb-opt { font-weight: 500; font-size: 12px; color: #5f6f70; margin-left: 4px; }
    .fb-stars { display: flex; align-items: center; flex-wrap: wrap; gap: 2px; }
    .fb-star { background: none; border: 0; padding: 2px; cursor: pointer; line-height: 0; }
    .fb-star path { fill: #dfe7e8; stroke: #b7c6c8; stroke-width: 1; }
    .fb-star.on path { fill: #f2b33d; stroke: #d99a22; }
    .fb-star:focus-visible { outline: 2px solid var(--zt-mid2); border-radius: 4px; }
    .fb-star-text { margin-left: 8px; font-size: 13px; font-weight: 600; color: #5f6f70; }
    .fb-chips { display: flex; flex-wrap: wrap; gap: 8px; }
    .fb-chip { display: inline-flex; align-items: center; gap: 6px; padding: 5px 12px; border: 1px solid #c9d7d9; border-radius: 16px; font-size: 13px; cursor: pointer; overflow-wrap: anywhere; }
    .fb-chip.on { background: var(--zt-tint); border-color: var(--zt-mid2); }
    .fb-actions { display: flex; flex-wrap: wrap; justify-content: flex-end; gap: 8px; margin-top: 14px; }
  `,
})
export class FeedbackCard {
  readonly item = input.required<PendingFeedback>();
  readonly busy = input(false);
  readonly error = input('');
  readonly canSkip = input(true);
  readonly sent = output<FeedbackAnswer>();
  readonly skipped = output<void>();

  protected readonly answers = signal<Record<string, number | string | string[]>>({});

  protected readonly step = computed(() => stepName(this.item().step, this.item().name));
  protected readonly about = computed(() => aboutText(this.item()));

  /** The form (an older server's card: its question as stars, its reasons as several choices, a comment). */
  protected readonly fields = computed<FeedbackField[]>(() => {
    const f = this.item();
    if (f.fields?.length) return f.fields;
    return [
      { key: 'overall', label: f.question, type: 'rating', options: [], required: true },
      ...(f.reasons.length ? [{ key: 'reasons', label: t('msme.feedback.card.reasonsLabel', 'What stood out?'), type: 'multichoice' as const, options: f.reasons, required: false }] : []),
      { key: 'comment', label: t('msme.feedback.card.commentLabel', 'Comment'), type: 'comment', options: [], required: false },
    ];
  });

  /** Every required field answered, and at least one answer. */
  protected readonly ready = computed(() => {
    const a = this.answers();
    const answered = (f: FeedbackField) => {
      const v = a[f.key];
      return Array.isArray(v) ? v.length > 0 : typeof v === 'number' ? v > 0 : typeof v === 'string' && v.trim().length > 0;
    };
    const list = this.fields();
    return list.every((f) => !f.required || answered(f)) && list.some(answered);
  });

  protected readonly yesNo = [
    { value: 'Yes', label: () => t('msme.feedback.card.yes', 'Yes') },
    { value: 'No', label: () => t('msme.feedback.card.no', 'No') },
  ];

  protected qid(i: number): string {
    return `fbq${this.item().id}-${i}`;
  }

  protected starsOf(key: string): number {
    const v = this.answers()[key];
    return typeof v === 'number' ? v : 0;
  }

  protected value(key: string): string {
    const v = this.answers()[key];
    return typeof v === 'string' ? v : '';
  }

  protected picked(key: string): string[] {
    const v = this.answers()[key];
    return Array.isArray(v) ? v : [];
  }

  protected set(key: string, v: number | string): void {
    this.answers.update((a) => ({ ...a, [key]: v }));
  }

  protected toggle(key: string, option: string): void {
    const p = this.picked(key);
    this.answers.update((a) => ({ ...a, [key]: p.includes(option) ? p.filter((x) => x !== option) : [...p, option] }));
  }

  protected starText(n: number): string {
    switch (n) {
      case 1: return t('msme.feedback.card.star1', 'Very poor');
      case 2: return t('msme.feedback.card.star2', 'Poor');
      case 3: return t('msme.feedback.card.star3', 'Average');
      case 4: return t('msme.feedback.card.star4', 'Good');
      default: return t('msme.feedback.card.star5', 'Excellent');
    }
  }

  protected submit(): void {
    if (!this.ready()) return;
    const out: Record<string, number | string | string[]> = {};
    for (const [k, v] of Object.entries(this.answers())) {
      const clean = typeof v === 'string' ? v.trim() : v;
      if (Array.isArray(clean) ? clean.length : clean) out[k] = clean;
    }
    this.sent.emit({ answers: out });
  }
}
