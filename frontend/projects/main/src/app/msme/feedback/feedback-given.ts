import { DatePipe } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { GivenFeedback, StoredFeedbackAnswer, channelName } from './feedback-api';
import { starWord } from './feedback-card';

/**
 * 2026-12-22 (the user: "Applicant submitted that feedback but he is not able to see the feedback what he has given"; approved
 * design, "My feedback"): one feedback the unit gave, read only, in the Feedback page's side panel: when it was asked and given,
 * where, and every question with its answer as it was asked that day (stars with their word, Yes / No, the choices, the comment;
 * an optional question left blank: "Not answered").
 */
@Component({
  selector: 'zed-feedback-given',
  imports: [DatePipe, TextPipe],
  host: { class: 'd-block' },
  template: `
    <div class="fg-facts">
      <div><span>{{ 'Asked on' | t: 'msme.feedback.given.askedOn' }}</span><b>{{ item().askedOn | date: 'dd MMM yyyy' : '+0530' }}</b></div>
      <div><span>{{ 'Given on' | t: 'msme.feedback.given.givenOn' }}</span><b>{{ item().givenOn | date: 'dd MMM yyyy, h:mm a' : '+0530' }}</b></div>
      <div><span>{{ 'Given in' | t: 'msme.feedback.given.channel' }}</span><b>{{ channel() }}</b></div>
    </div>
    @for (a of answers(); track a.key; let i = $index) {
      <div class="fg-qa" [attr.data-answer]="a.key">
        <div class="fg-q"><span class="fb-qn">{{ i + 1 }}</span><span>{{ a.label }}</span></div>
        <div class="fg-a">
          @switch (a.type) {
            @case ('rating') {
              @if (stars(a); as n) {
                <span class="fb-stars" [attr.aria-label]="'{n} of 5 stars' | t: 'msme.feedback.card.starAria' : { n }">
                  @for (s of [1, 2, 3, 4, 5]; track s) { <span [class.off]="s > n">★</span> }
                </span>
                <span class="fg-word">{{ word(n) }}</span>
              } @else { <span class="fg-none">{{ 'Not answered' | t: 'msme.feedback.given.notAnswered' }}</span> }
            }
            @case ('comment') {
              @if (a.value) { <div class="fg-quote">{{ a.value }}</div> } @else { <span class="fg-none">{{ 'Not answered' | t: 'msme.feedback.given.notAnswered' }}</span> }
            }
            @default {
              @for (v of values(a); track v) {
                <span class="fg-ans" [class.yes]="a.type === 'yesno' && v === 'Yes'" [class.no]="a.type === 'yesno' && v === 'No'">{{ shown(a, v) }}</span>
              } @empty { <span class="fg-none">{{ 'Not answered' | t: 'msme.feedback.given.notAnswered' }}</span> }
            }
          }
        </div>
      </div>
    } @empty {
      <p class="fg-none">{{ 'No answers were kept with this feedback.' | t: 'msme.feedback.given.noAnswers' }}</p>
    }
  `,
  styles: `
    .fg-facts { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; margin-bottom: 16px; }
    .fg-facts div { background: #f5f8f8; border: 1px solid #e3eaeb; border-radius: 10px; padding: 8px 12px; }
    .fg-facts span { display: block; font-size: 11.5px; font-weight: 600; color: #5f6f70; }
    .fg-facts b { font-size: 13.5px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .fg-qa { border: 1px solid #e3eaeb; border-radius: 12px; padding: 12px 14px; margin-bottom: 10px; }
    .fg-q { display: flex; gap: 8px; font-size: 13.5px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .fg-a { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; margin: 8px 0 0 30px; font-size: 13.5px; }
    .fg-word { font-size: 13px; font-weight: 700; color: #5f6f70; }
    .fg-ans { padding: 4px 11px; border-radius: 14px; background: var(--zt-tint); color: var(--zt-dark); font-size: 12.5px; font-weight: 700; overflow-wrap: anywhere; }
    .fg-ans.yes { background: #d7efe0; color: #1d6b35; }
    .fg-ans.no { background: #fbdcd9; color: #9b2c22; }
    .fg-quote { width: 100%; padding: 10px 12px; border: 1px solid #e3eaeb; border-radius: 10px; background: #f7f9f9; line-height: 1.5; white-space: pre-line; overflow-wrap: anywhere; }
    .fg-none { color: #6b7a7d; font-style: italic; font-size: 13px; }
    @media (max-width: 575.98px) { .fg-facts { grid-template-columns: minmax(0, 1fr); } .fg-a { margin-left: 0; } }
  `,
})
export class FeedbackGiven {
  readonly item = input.required<GivenFeedback>();

  protected readonly channel = computed(() => channelName(this.item().channel));

  /** The answers, an answer of the first form named by the page (its stars under the form's question). */
  protected readonly answers = computed<StoredFeedbackAnswer[]>(() =>
    this.item().answers.map((a) => (a.label ? a : { ...a, label: this.oldLabel(a.key) })),
  );

  private oldLabel(key: string): string {
    switch (key) {
      case 'reasons': return t('msme.feedback.card.reasonsLabel', 'What stood out?');
      case 'comment': return t('msme.feedback.card.commentLabel', 'Comment');
      default: return t('msme.feedback.given.overall', 'Your rating');
    }
  }

  protected stars(a: StoredFeedbackAnswer): number {
    const n = Number(a.value);
    return n >= 1 && n <= 5 ? n : 0;
  }

  protected word(n: number): string {
    return starWord(n);
  }

  protected values(a: StoredFeedbackAnswer): string[] {
    return a.values?.length ? a.values : a.value ? [a.value] : [];
  }

  /** Yes / No in the page's wording; a choice as it was offered. */
  protected shown(a: StoredFeedbackAnswer, v: string): string {
    if (a.type !== 'yesno') return v;
    return v === 'Yes' ? t('msme.feedback.card.yes', 'Yes') : v === 'No' ? t('msme.feedback.card.no', 'No') : v;
  }
}
