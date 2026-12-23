import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import type { CaseStudyFigure, CaseStudySavings } from './case-study.api';
import { changeWords, figureText, rupees } from './case-study-figures';
import { labelOf } from './case-study-labels';
import { CaseStudyFoot } from './case-study-parts';

/** "Savings from energy" under the heading "Where the savings come from": "Energy". */
const shortName = (label: string): string => {
  const rest = label.replace(/^savings?\s+(?:from|in|on|of|through|due to)\s+(?:the\s+)?/i, '').trim();
  return rest ? rest[0].toUpperCase() + rest.slice(1) : label;
};

/**
 * "Savings analysis" (2026-12-23, approved design): what the unit saves in a year, as the consultant recorded it at Milestone 3 in
 * the fields the Admin shows as a saving (App Forms); where it comes from, and the figures behind it before and after.
 */
@Component({
  selector: 'zed-cs-savings',
  imports: [TextPipe, CaseStudyFoot],
  template: `
    @let s = savings();
    <section class="rp-sheet cs-sheet cs-sv" id="cs-savings">
      <div class="cs-sv-top">
        <svg class="cs-sweep" viewBox="0 0 794 300" preserveAspectRatio="none" aria-hidden="true">
          <linearGradient id="cssv" x1="0" y1="1" x2="1" y2="0"><stop offset="0" stop-color="#1f5f7c" /><stop offset=".45" stop-color="#23656b" /><stop offset="1" stop-color="#4f9d6a" /></linearGradient>
          <path d="M0 0H794V274C610 308 250 304 0 262Z" fill="url(#cssv)" />
        </svg>
        <div class="cs-sv-in">
          <h2>{{ 'Savings analysis' | t: 'common.caseStudy.savings.title' }}</h2>
          <p>{{ 'What the unit saves in a year after the handholding' | t: 'common.caseStudy.savings.sub' }}</p>
          <div class="cs-sv-tot">
            <div><b>{{ money(s.total) }}</b><span>{{ 'saved in a year' | t: 'common.caseStudy.savings.tile' }}</span></div>
            <div><b>{{ money(s.monthly) }}</b><span>{{ 'a month' | t: 'common.caseStudy.savings.month' }}</span></div>
            @if (s.turnoverShare != null) { <div><b>{{ s.turnoverShare }}%</b><span>{{ 'of turnover' | t: 'common.caseStudy.savings.turnover' }}</span></div> }
          </div>
        </div>
      </div>

      <h3>{{ 'Where the savings come from' | t: 'common.caseStudy.savings.where' }}</h3>
      <div class="cs-sv-box">
        <ul>
          @for (x of s.items; track x.key) { <li><span>{{ short(x.label) }}</span><div><i [style.width.%]="width(x.amount)"></i></div><b>{{ money(x.amount) }}</b></li> }
        </ul>
        @if (s.items.length > 1) {
          <p><b>{{ '{name} is the biggest saving:' | t: 'common.caseStudy.savings.biggest' : { name: short(s.items[0].label) } }}</b> {{ '{share}% of the total.' | t: 'common.caseStudy.savings.share' : { share: share() } }}</p>
        }
      </div>

      @if (s.figures.length) {
        <h3>{{ 'What is behind the savings' | t: 'common.caseStudy.savings.behind' }}</h3>
        <div class="cs-sv-figs">
          @for (f of s.figures; track f.key) {
            <div>
              <p><span>{{ label(f) }}</span><strong>{{ words(f) }}</strong></p>
              <div class="cs-sv-ba">
                <em>{{ 'Before' | t: 'common.caseStudy.before' }}</em><span><i [style.width.%]="bar(f, 'before')"></i></span><b>{{ value(f, 'before') }}</b>
                <em>{{ 'After' | t: 'common.caseStudy.after' }}</em><span><i class="cs-sv-after" [style.width.%]="bar(f, 'after')"></i></span><b>{{ value(f, 'after') }}</b>
              </div>
              <small>{{ 'Saving: {amount} a year' | t: 'common.caseStudy.savings.ofFigure' : { amount: money(behind(f)) } }}</small>
            </div>
          }
        </div>
      }
      <p class="cs-sv-src">{{ 'The savings were recorded by the consultant at the end of the handholding. The total, the monthly amount and the percentages are worked out by the portal.' | t: 'common.caseStudy.savings.source' }}</p>
      <zed-cs-foot [unit]="unit()" [page]="page()" />
    </section>
  `,
  styleUrl: './case-study-savings.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudySavingsPage {
  readonly savings = input.required<CaseStudySavings>();
  readonly unit = input.required<string>();
  readonly page = input.required<number>();

  protected readonly money = rupees;
  protected readonly short = shortName;
  protected readonly label = labelOf;
  protected readonly value = figureText;
  protected readonly share = computed(() => Math.round((this.savings().items[0].amount / this.savings().total) * 100));

  protected width(amount: number): number {
    return Math.max(0.8, (Math.max(0, amount) / this.savings().items[0].amount) * 100);
  }

  protected words(f: CaseStudyFigure): string {
    return f.beforeValue === f.afterValue ? t('common.caseStudy.change.none', 'No change') : changeWords(f);
  }

  protected behind(f: CaseStudyFigure): number {
    return this.savings().items.filter((x) => x.figure === f.key).reduce((n, x) => n + x.amount, 0);
  }

  protected bar(f: CaseStudyFigure, side: 'before' | 'after'): number {
    const [b, a] = [Math.max(0, f.beforeValue ?? 0), Math.max(0, f.afterValue ?? 0)];
    return Math.max(0.8, ((side === 'before' ? b : a) / (Math.max(a, b) || 1)) * 100);
  }
}
