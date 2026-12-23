import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import { CaseStudyFigure, CaseStudyMix, CaseStudySavings, CaseStudyShare } from './case-study.api';
import { changeParts, changeWords, figureOf, figureText, lakh } from './case-study-figures';
import { SOURCE_SLOT, groupIcon, labelOf, sourceLabel } from './case-study-labels';
import { Glance, GlanceGroup, GlancePage } from './case-study-layout';
import { CaseStudyFoot, CaseStudyHead, CaseStudyIcon, CaseStudyIconName } from './case-study-parts';

/** The length of a ring of radius r drawn for a share in per cent (stroke-dasharray). */
const dash = (r: number, share: number) => `${((2 * Math.PI * r * Math.max(0, Math.min(100, share))) / 100).toFixed(1)} ${(2 * Math.PI * r).toFixed(1)}`;

/**
 * A group's improved figures, drawn as the Admin chose: before and after bars, two rings (a part of a whole), the energy mix as
 * share bars. Before is the grey, After the teal; every value is written, so the colour is never the only cue.
 */
@Component({
  selector: 'zed-cs-group',
  imports: [CaseStudyIcon],
  template: `
    @let g = group();
    <section class="cs-gr">
      <h3 class="cs-hi"><zed-cs-icon [name]="icon()" /><span>{{ title() }}</span></h3>
      @if (g.gauge; as f) {
        @let b = share(f, 'before');
        @let a = share(f, 'after');
        <div class="cs-ga">
          <svg class="cs-ch" viewBox="-70 -70 140 140" role="img" [attr.aria-label]="before + ' ' + b + '%, ' + after + ' ' + a + '%'">
            <g fill="none" stroke-width="13"><circle r="60" stroke="#e6edee" /><circle r="43" stroke="#e6edee" />
              @if (a > 0) { <circle r="60" stroke="#23656b" [attr.stroke-dasharray]="dash(60, a)" transform="rotate(-90)" /> }
              @if (b > 0) { <circle r="43" stroke="#a3b1b7" [attr.stroke-dasharray]="dash(43, b)" transform="rotate(-90)" /> }</g>
          </svg>
          <div>
            <p><span>{{ label(f) }}</span><strong>{{ words(f) }}</strong></p>
            <dl class="cs-ba">
              <div><dt><i class="cs-b0"></i>{{ before }}</dt><dd>{{ valueOf(f, 'before') }} ({{ b }}%)</dd></div>
              <div><dt><i class="cs-b1"></i>{{ after }}</dt><dd>{{ valueOf(f, 'after') }} ({{ a }}%)</dd></div>
            </dl>
          </div>
        </div>
      }
      @if (g.mix; as m) {
        <div class="cs-mixr">
          @for (row of mixRows(m); track row.label) {
            <div class="cs-mx"><em>{{ row.label }}</em><div class="cs-st">
              @for (s of row.shares; track s.source) {
                @if (s.share > 0) { <i [class]="'cs-e' + slot(s.source)" [style.flex]="s.share" [title]="source(s.source) + ': ' + s.share + '%'">{{ s.share >= 7 ? s.share + '%' : '' }}</i> }
              }
            </div></div>
          }
          <div class="cs-lg">@for (s of m.after; track s.source) { <span><i [class]="'cs-e' + slot(s.source)"></i>{{ source(s.source) }}</span> }</div>
        </div>
      }
      @if (g.bars.length) {
        <ul class="cs-fl">
          @for (f of g.bars; track f.key) {
            <li>
              <p><span>{{ label(f) }}</span><strong>{{ words(f) }}</strong></p>
              <div class="cs-bars">
                <em>{{ before }}</em><span><i class="cs-b0" [style.width.%]="width(f, 'before')"></i></span><q>{{ value(f, 'before') }}</q>
                <em>{{ after }}</em><span><i class="cs-b1" [style.width.%]="width(f, 'after')"></i></span><q>{{ value(f, 'after') }}</q>
              </div>
            </li>
          }
        </ul>
      }
    </section>
  `,
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyGroup {
  readonly group = input.required<GlanceGroup>();

  protected readonly title = computed(() => this.group().title);
  protected readonly icon = computed(() => groupIcon(this.group().key));
  protected readonly dash = dash;
  protected readonly label = labelOf;
  protected readonly words = changeWords;
  protected readonly value = figureText;
  protected readonly valueOf = figureOf;
  protected readonly source = sourceLabel;
  protected get before(): string { return t('common.caseStudy.before', 'Before'); }
  protected get after(): string { return t('common.caseStudy.after', 'After'); }

  protected share(f: CaseStudyFigure, side: 'before' | 'after'): number {
    const [value, of] = side === 'before' ? [f.beforeValue, f.beforeOf] : [f.afterValue, f.afterOf];
    return value != null && of ? Math.max(0, Math.min(100, Math.round((value / of) * 100))) : 0;
  }

  /** A bar's length, the longer of the two filling the track (a sliver for 0, so the bar can be seen). */
  protected width(f: CaseStudyFigure, side: 'before' | 'after'): number {
    const [b, a] = [Math.max(0, f.beforeValue ?? 0), Math.max(0, f.afterValue ?? 0)];
    return Math.max(0.8, ((side === 'before' ? b : a) / (Math.max(a, b) || 1)) * 100);
  }

  protected mixRows(m: CaseStudyMix): { label: string; shares: CaseStudyShare[] }[] {
    return [{ label: this.before, shares: m.before }, { label: this.after, shares: m.after }];
  }

  protected slot(source: string): number {
    return SOURCE_SLOT[source] ?? 6;
  }
}

/** A headline tile: the figure's group icon and how much better it is. */
interface Tile { key: string; icon: CaseStudyIconName; value: string; words: string; label: string }

/** "₹8.65 lakh saved in a year". */
function savingTile(total: number): Tile {
  const { value, unit } = lakh(total);
  const words = unit === 'lakh' ? t('common.caseStudy.savings.tileLakh', 'lakh saved in a year') : unit === 'crore' ? t('common.caseStudy.savings.tileCrore', 'crore saved in a year')
    : t('common.caseStudy.savings.tile', 'saved in a year');
  return { key: 'savings', icon: 'rupee', value, words, label: t('common.caseStudy.savings.total', 'Total savings') };
}

/**
 * "Results at a glance" (2026-12-23): how many of the figures improved, the headline tiles the Admin chose, and the improved
 * figures by group. One page, a second only when they do not fit.
 */
@Component({
  selector: 'zed-cs-results',
  imports: [TextPipe, CaseStudyIcon, CaseStudyGroup, CaseStudyHead, CaseStudyFoot],
  template: `
    @for (p of glance().pages; track $index; let first = $first, last = $last) {
      <section class="rp-sheet cs-sheet" [class.cs-res]="first" [class.cs-few]="tiles().length < 3" [class.cs-compact]="p.compact" [id]="first ? 'cs-results' : 'cs-results-2'">
        @if (first) {
          <div class="cs-rt">
            <svg class="cs-sweep" viewBox="0 0 794 380" preserveAspectRatio="none" aria-hidden="true">
              <linearGradient id="csrt" x1="0" y1="1" x2="1" y2="0"><stop offset="0" stop-color="#1f4f78" /><stop offset=".5" stop-color="#23656b" /><stop offset="1" stop-color="#2b7d70" /></linearGradient>
              <path d="M0 0H794V352C610 388 250 384 0 338Z" fill="url(#csrt)" />
            </svg>
            <div class="cs-rti">
              <div class="cs-rh">
                <div><h2>{{ 'Results at a glance' | t: 'common.caseStudy.results.title' }}</h2>
                  <p>{{ 'What improved during the handholding' | t: 'common.caseStudy.results.sub' }}</p></div>
                <div class="cs-don">
                  <svg viewBox="-70 -70 140 140" aria-hidden="true"><g fill="none" stroke-width="14"><circle r="59" stroke="#ffffff2e" /><circle r="59" stroke="#8fce4a" [attr.stroke-dasharray]="ring()" transform="rotate(-90)" /></g></svg>
                  <b>{{ glance().improved }}</b>
                </div>
                <p class="cs-of">{{ 'of {total} figures improved' | t: 'common.caseStudy.results.count' : { total: glance().total } }}</p>
              </div>
              @if (tiles().length) {
                <ul class="cs-hls">
                  @for (x of tiles(); track x.key) {
                    <li><zed-cs-icon [name]="x.icon" /><b [class.cs-long]="x.value.length > 5">{{ x.value }}</b><strong>{{ x.words }}</strong><span>{{ x.label }}</span></li>
                  }
                </ul>
              }
            </div>
          </div>
        } @else {
          <zed-cs-head [heading]="'Results at a glance' | t: 'common.caseStudy.results.title'" [sub]="'Continued' | t: 'common.caseStudy.continued'" />
        }
        <div class="cs-gs" [class.cs-single]="!p.right.length">
          @for (column of columns(p); track $index) { <div>@for (g of column; track g.key) { <zed-cs-group [group]="g" /> }</div> }
        </div>
        @if (last) { <p class="cs-fn">{{ savings() ? ('Only the figures that improved are shown here. All figures come after the savings.' | t: 'common.caseStudy.results.noteSavings')
          : ('Only the figures that improved are shown here. All figures are on the next page.' | t: 'common.caseStudy.results.note') }}</p> }
        <zed-cs-foot [unit]="unit()" [page]="page() + $index" />
      </section>
    }
  `,
  styleUrl: './case-study-results.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyResults {
  readonly glance = input.required<Glance>();
  readonly headlines = input.required<CaseStudyFigure[]>();
  /** The group of a figure, for its icon. */
  readonly groupOf = input.required<(figure: string) => string>();
  readonly unit = input.required<string>();
  readonly page = input.required<number>();
  /** 2026-12-23: the savings: their total is the first tile when the Admin has it so. */
  readonly savings = input<CaseStudySavings | null>(null);

  protected readonly ring = computed(() => dash(59, (this.glance().improved / (this.glance().total || 1)) * 100));
  protected readonly tiles = computed<Tile[]>(() => {
    const s = this.savings();
    return [...(s?.headline ? [savingTile(s.total)] : []),
      ...this.headlines().map((f) => ({ key: f.key, icon: groupIcon(this.groupOf()(f.key)), label: labelOf(f), ...changeParts(f) }))];
  });

  protected columns(p: GlancePage): GlanceGroup[][] {
    return p.right.length ? [p.left, p.right] : [p.left];
  }
}
