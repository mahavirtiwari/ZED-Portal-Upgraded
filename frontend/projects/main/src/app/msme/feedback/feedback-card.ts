import { DatePipe } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { FeedbackAnswer, FeedbackField, PendingFeedback, moduleName, moduleOf, stageForm, stageTitle } from './feedback-api';

/**
 * 2026-12-03 (the product owner approved the Feedback module): one feedback card: the step and what it is about; Submit, and
 * "Not now" (skip). 2026-12-09 (the user: "create a section for feedback form where we can customize the fields"): the card is the
 * step's form of the Admin, field by field in its order: 1 to 5 stars, Yes / No, one choice, several choices or a comment, each
 * required or optional. Used on the MSME dashboard, on the Feedback page's side panel and on the e-mail link's page; the parent
 * sends the answer (its API).
 * 2026-12-22 (the user: "I want to enhance the UI of the feedback form"; approved design): the module chip and the stage it was
 * asked at, a bar of the required questions answered, numbered questions with a red * on the required ones, each star with its word,
 * Yes / No as a two-part switch (green Yes, red No), the choices as pills (round marks; square ticks and "Choose all that apply"
 * for several), the comment's 0 / 1000 counter. <code>panel</code>: inside the Feedback page's side panel, whose header names the stage.
 */
@Component({
  selector: 'zed-feedback-card',
  imports: [TextPipe, DatePipe],
  host: { class: 'd-block' },
  template: `
    <form class="fc" [class.panel]="panel()" (submit)="$event.preventDefault(); submit()" novalidate [attr.aria-labelledby]="'fbs' + item().id">
      @if (!panel()) {
        <div class="fc-head">
          <span class="fb-mod" [attr.data-module]="moduleKey()">{{ module() }}</span>
          <div class="fc-title" [id]="'fbs' + item().id">{{ title() }}</div>
          <div class="fc-sub">
            @if (form()) { <span>{{ form() }}</span> }
            <span>{{ 'Asked on {date}' | t: 'msme.feedback.card.askedOn' : { date: (item().createdOn | date: 'dd MMM yyyy' : '+0530') ?? '' } }}</span>
          </div>
        </div>
      } @else { <span class="visually-hidden" [id]="'fbs' + item().id">{{ title() }}</span> }
      @if (required().total) {
        <div class="fc-prog" data-progress>
          <div class="fc-bar"><i [style.width.%]="(required().done / required().total) * 100"></i></div>
          <span>{{ '{done} of {total} required questions answered' | t: 'msme.feedback.card.progress' : { done: required().done, total: required().total } }}</span>
        </div>
      }
      @for (f of fields(); track f.key; let i = $index) {
        <div class="fc-q">
          <div class="fc-label" [id]="qid(i)">
            <span class="fb-qn">{{ i + 1 }}</span>
            <span>{{ f.label }}@if (f.required) { <span class="fc-req" aria-hidden="true"> *</span> } @else { <span class="fc-opt"> {{ '(optional)' | t: 'msme.feedback.card.optional' }}</span> }</span>
          </div>
          @switch (f.type) {
            @case ('rating') {
              <div class="fc-stars" role="radiogroup" [attr.aria-labelledby]="qid(i)">
                @for (n of [1, 2, 3, 4, 5]; track n) {
                  <button type="button" class="fc-star" role="radio" [class.on]="n <= starsOf(f.key)" [class.picked]="n === starsOf(f.key)" [attr.aria-checked]="starsOf(f.key) === n"
                          [attr.aria-label]="'{n} of 5 stars' | t: 'msme.feedback.card.starAria' : { n }" (click)="set(f.key, n)">
                    <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.3l-5.9 3.3 1.3-6.6-4.9-4.6 6.6-.8z" /></svg>
                    <span>{{ starText(n) }}</span>
                  </button>
                }
              </div>
            }
            @case ('yesno') {
              <div class="fc-seg" role="radiogroup" [attr.aria-labelledby]="qid(i)">
                @for (o of yesNo; track o.value) {
                  <button type="button" role="radio" [class]="value(f.key) === o.value ? 'on ' + o.value : ''" [attr.aria-checked]="value(f.key) === o.value"
                          (click)="set(f.key, o.value)">{{ o.label() }}</button>
                }
              </div>
            }
            @case ('choice') {
              <div class="fc-pills" role="radiogroup" [attr.aria-labelledby]="qid(i)">
                @for (o of f.options; track o) {
                  <label class="fc-pill" [class.on]="value(f.key) === o">
                    <input type="radio" [name]="'fb' + item().id + f.key" [checked]="value(f.key) === o" (change)="set(f.key, o)" /><i class="dot"></i>{{ o }}
                  </label>
                }
              </div>
            }
            @case ('multichoice') {
              <div class="fc-hint">{{ 'Choose all that apply' | t: 'msme.feedback.card.chooseAll' }}</div>
              <div class="fc-pills" role="group" [attr.aria-labelledby]="qid(i)">
                @for (o of f.options; track o) {
                  <label class="fc-pill" [class.on]="picked(f.key).includes(o)">
                    <input type="checkbox" [checked]="picked(f.key).includes(o)" (change)="toggle(f.key, o)" /><i class="box"></i>{{ o }}
                  </label>
                }
              </div>
            }
            @default {
              <textarea class="form-control fc-text" [attr.aria-labelledby]="qid(i)" rows="3" maxlength="1000" [value]="value(f.key)"
                        [placeholder]="'Tell us more' | t: 'msme.feedback.card.commentPlaceholder'" (input)="set(f.key, $any($event.target).value)"></textarea>
              <div class="fc-count">{{ value(f.key).length }} / 1000</div>
            }
          }
        </div>
      }
      @if (error()) { <div class="alert alert-danger mt-2 mb-0" role="alert">{{ error() }}</div> }
      <div class="fc-actions">
        @if (required().total) { <span class="fc-note"><span class="fc-req">*</span> {{ 'Required' | t: 'msme.feedback.card.required' }}</span> }
        @if (canSkip()) {
          <button type="button" class="btn btn-secondary" [disabled]="busy()" (click)="skipped.emit()">{{ 'Not now' | t: 'msme.feedback.card.skipButton' }}</button>
        }
        <button type="submit" class="btn btn-primary" [disabled]="busy() || !ready()">{{ 'Submit feedback' | t: 'msme.feedback.card.submitButton' }}</button>
      </div>
    </form>
  `,
  styles: `
    .fc { background: #fff; border: 1px solid #dde7e8; border-radius: 12px; padding: 18px 20px; }
    .fc.panel { border: 0; padding: 0; }
    .fc-head { margin-bottom: 14px; }
    .fc-title { margin-top: 6px; font-size: 17px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .fc-sub { display: flex; flex-wrap: wrap; gap: 2px 14px; margin-top: 2px; font-size: 12.5px; color: #5f6f70; }
    .fc-prog { display: flex; align-items: center; gap: 10px; margin-bottom: 16px; }
    .fc-bar { flex: 1; height: 8px; border-radius: 4px; background: #e6eded; overflow: hidden; }
    .fc-bar i { display: block; height: 100%; background: var(--zt-mid2); transition: width .2s; }
    .fc-prog span { font-size: 12.5px; font-weight: 700; color: #33474a; }
    .fc-q { margin-bottom: 18px; }
    .fc-label { display: flex; gap: 8px; margin-bottom: 10px; font-size: 14.5px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .fc-req { color: #b3261e; }
    .fc-opt { font-weight: 500; font-size: 12px; color: #5f6f70; }
    .fc-stars, .fc-pills, .fc-hint, .fc-seg, .fc-text, .fc-count { margin-left: 30px; }
    .fc-stars { display: flex; flex-wrap: wrap; gap: 6px; }
    .fc-star { width: 82px; padding: 8px 4px 6px; border: 1px solid #dbe5e6; border-radius: 10px; background: #fff; cursor: pointer; }
    .fc-star svg { display: block; width: 28px; height: 28px; margin: 0 auto; }
    .fc-star path { fill: #dfe7e8; stroke: #b7c6c8; }
    .fc-star span { display: block; margin-top: 3px; font-size: 11.5px; font-weight: 600; color: #5f6f70; }
    .fc-star.on { border-color: #e2a93b; background: #fff8e8; }
    .fc-star.on path { fill: #f2b33d; stroke: #d99a22; }
    .fc-star.on span { color: #7a4b00; }
    .fc-star.picked { box-shadow: 0 0 0 2px #e2a93b; }
    .fc-star:focus-visible, .fc-seg button:focus-visible { outline: 2px solid var(--zt-mid2); outline-offset: 2px; }
    .fc-seg { display: inline-flex; border: 1px solid #c9d7d9; border-radius: 10px; overflow: hidden; }
    .fc-seg button { padding: 9px 26px; border: 0; background: #fff; font-size: 14px; font-weight: 700; color: #33474a; }
    .fc-seg button + button { border-left: 1px solid #c9d7d9; }
    .fc-seg .on.Yes { background: #1d6b35; color: #fff; }
    .fc-seg .on.No { background: #9b2c22; color: #fff; }
    .fc-hint { margin-top: -4px; margin-bottom: 8px; font-size: 12px; color: #5f6f70; }
    .fc-pills { display: flex; flex-wrap: wrap; gap: 8px; }
    .fc-pill { display: inline-flex; align-items: center; gap: 7px; padding: 7px 14px; border: 1px solid #c9d7d9; border-radius: 18px; font-size: 13px; cursor: pointer; overflow-wrap: anywhere; }
    .fc-pill input { position: absolute; opacity: 0; width: 1px; height: 1px; }
    .fc-pill:focus-within { outline: 2px solid var(--zt-mid2); outline-offset: 2px; }
    .fc-pill i { flex: none; width: 14px; height: 14px; border: 2px solid #9fb3b5; }
    .fc-pill .dot { border-radius: 50%; }
    .fc-pill .box { border-radius: 3px; }
    .fc-pill.on { background: var(--zt-tint); border-color: var(--zt-mid2); font-weight: 700; color: var(--zt-ink); }
    .fc-pill.on .dot { border: 4px solid var(--zt-mid2); }
    .fc-pill.on .box { background: var(--zt-mid2); border-color: var(--zt-mid2); }
    .fc-text { width: calc(100% - 30px); max-width: none; }
    .fc-count { margin-top: 4px; text-align: right; font-size: 12px; color: #5f6f70; }
    .fc-actions { display: flex; flex-wrap: wrap; justify-content: flex-end; align-items: center; gap: 8px; margin-top: 6px; }
    .fc-note { margin-right: auto; font-size: 12.5px; color: #5f6f70; }
    @media (max-width: 575.98px) {
      .fc-stars, .fc-pills, .fc-hint, .fc-seg, .fc-text, .fc-count { margin-left: 0; }
      .fc-text { width: 100%; }
      .fc-star { width: calc(20% - 5px); min-width: 54px; }
    }
  `,
})
export class FeedbackCard {
  readonly item = input.required<PendingFeedback>();
  readonly busy = input(false);
  readonly error = input('');
  readonly canSkip = input(true);
  /** 2026-12-22: inside the Feedback page's side panel (its header names the stage): no head, no border. */
  readonly panel = input(false);
  readonly sent = output<FeedbackAnswer>();
  readonly skipped = output<void>();

  protected readonly answers = signal<Record<string, number | string | string[]>>({});

  protected readonly title = computed(() => stageTitle(this.item()));
  protected readonly form = computed(() => stageForm(this.item()));
  protected readonly moduleKey = computed(() => moduleOf(this.item()));
  protected readonly module = computed(() => moduleName(this.moduleKey()));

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

  private answered(f: FeedbackField): boolean {
    const v = this.answers()[f.key];
    return Array.isArray(v) ? v.length > 0 : typeof v === 'number' ? v > 0 : typeof v === 'string' && v.trim().length > 0;
  }

  /** The required questions and how many are answered (the bar). */
  protected readonly required = computed(() => {
    const req = this.fields().filter((f) => f.required);
    return { total: req.length, done: req.filter((f) => this.answered(f)).length };
  });

  /** Every required field answered, and at least one answer. */
  protected readonly ready = computed(() => {
    const list = this.fields();
    return list.every((f) => !f.required || this.answered(f)) && list.some((f) => this.answered(f));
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
    return starWord(n);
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

/** The word of 1 to 5 stars (the form and the given feedback). */
export function starWord(n: number): string {
  switch (n) {
    case 1: return t('msme.feedback.card.star1', 'Very poor');
    case 2: return t('msme.feedback.card.star2', 'Poor');
    case 3: return t('msme.feedback.card.star3', 'Average');
    case 4: return t('msme.feedback.card.star4', 'Good');
    default: return t('msme.feedback.card.star5', 'Excellent');
  }
}
