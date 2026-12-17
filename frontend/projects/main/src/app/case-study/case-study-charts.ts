import { Component, ViewEncapsulation, computed, input } from '@angular/core';
import { CaseStudyFigure, CaseStudyGroupView, CaseStudyShare } from './case-study.api';
import { SOURCE_SLOT, figureLabel, groupTitle, sourceLabel } from './case-study-labels';
import { t } from '../content/page-text';

/** A figure's value as the page shows it: ₹ and Indian grouping for money, % for a percentage, else as entered. */
export function figureText(f: CaseStudyFigure, side: 'before' | 'after'): string {
  const raw = (side === 'before' ? f.before : f.after) ?? '';
  const value = side === 'before' ? f.beforeValue : f.afterValue;
  if (!raw.trim()) return '–';
  if (value == null) return raw;
  const plain = /^[-+]?[\d,]+(\.\d+)?\s*%?$/.test(raw.trim());
  if (!plain) return raw;
  const n = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 2 }).format(value);
  if (f.kind === 'money') return `₹${n}`;
  if (f.kind === 'pct') return `${n}%`;
  return n;
}

/** "▼ 83.3%", "▲ 20 pts" (the change chip; "" when there is no change to show). */
export function changeText(f: CaseStudyFigure): string {
  if (f.change == null || !f.changeKind) return '';
  if (f.change === 0) return t('common.caseStudy.change.none', 'No change');
  const n = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 1 }).format(Math.abs(f.change));
  const arrow = f.change > 0 ? '▲' : '▼';
  return f.changeKind === 'pts'
    ? t('common.caseStudy.change.points', '{arrow} {value} pts', { arrow, value: n })
    : t('common.caseStudy.change.percent', '{arrow} {value}%', { arrow, value: n });
}

/** A paired bar row: the two values' widths, out of 80% for the larger. */
interface Pair { label: string; before: string; after: string; bw: number; aw: number }

/** A gauge: the share in per cent and the arc's end. */
interface Gauge { label: string; pct: number; count: string; path: string }

/**
 * The charts of the case study's Results section (2026-12-17): one card per figure group, drawn as the Admin chose (paired bars,
 * gauge, share bar); a group shown as "table only" has no card. Milestone 1 is the context grey, Milestone 3 the teal; the
 * values are written next to the bars (and in each bar's tooltip), so the colour is never the only cue. Styles:
 * case-study-charts.scss (.cs-chart …, unencapsulated).
 */
@Component({
  selector: 'zed-case-study-chart',
  template: `
    @let g = group();
    <div class="cs-chart">
      <h4>{{ title() }}</h4>
      <div class="cs-hint">{{ hint() }}</div>
      @if (g.chart === 'gauge' && gauges().length) {
        <div class="cs-gauges">
          @for (x of gauges(); track $index) {
            <div>
              <svg width="150" height="86" viewBox="0 0 150 86" role="img" [attr.aria-label]="x.label + ': ' + x.pct + '%'">
                <path d="M15 80 A60 60 0 0 1 135 80" fill="none" stroke="#e3eaec" stroke-width="14" />
                @if (x.pct > 0) { <path [attr.d]="x.path" fill="none" [attr.stroke]="$index === 0 ? '#a3b1b7' : '#23656b'" stroke-width="14" /> }
              </svg>
              <b>{{ x.pct }}%</b>{{ x.label }} · {{ x.count }}
            </div>
          }
        </div>
      }
      @if (g.mix && g.chart === 'share') {
        <div class="cs-legend">
          @for (s of sources(); track s) { <span><i [class]="'cs-s' + slot(s)"></i>{{ sourceName(s) }}</span> }
        </div>
        <div class="cs-mix">
          @for (row of mixRows(); track row.label) {
            <div class="cs-mrow">
              <span>{{ row.label }}</span>
              <div class="cs-st">
                @for (s of row.shares; track s.source) {
                  @if (s.share > 0) {
                    <span [class]="'cs-s' + slot(s.source)" [style.width.%]="s.width" [title]="sourceName(s.source) + ': ' + s.share + '%'">{{ s.share >= 8 ? s.share + '%' : '' }}</span>
                  }
                }
              </div>
            </div>
          }
        </div>
      }
      @for (p of pairs(); track p.label) {
        <div class="cs-pair">
          <span class="cs-nm">{{ p.label }}</span>
          <div class="cs-bw"><div class="cs-b cs-bf" [style.width.%]="p.bw" [title]="m1 + ': ' + p.before"></div>{{ p.before }}</div>
          <div class="cs-bw"><div class="cs-b cs-af" [style.width.%]="p.aw" [title]="m3 + ': ' + p.after"></div>{{ p.after }}</div>
        </div>
      }
    </div>
  `,
  styleUrl: './case-study-charts.scss',
  encapsulation: ViewEncapsulation.None,
})
export class CaseStudyChart {
  readonly group = input.required<CaseStudyGroupView>();

  protected readonly m1 = t('common.caseStudy.milestone1', 'Milestone 1');
  protected readonly m3 = t('common.caseStudy.milestone3', 'Milestone 3');

  protected readonly title = computed(() => groupTitle(this.group().key));

  protected readonly hint = computed(() => {
    const g = this.group();
    if (g.chart === 'gauge' && this.gauges().length) return t('common.caseStudy.hint.gauge', 'Gauge · share of all deliveries');
    if (g.chart === 'share' && g.mix) return t('common.caseStudy.hint.share', 'Share bar · each source\'s % of total consumption');
    const better = new Set(g.figures.map((f) => f.better).filter(Boolean));
    if (better.size === 1) {
      return better.has('lower')
        ? t('common.caseStudy.hint.lower', 'Paired bars · lower is better')
        : t('common.caseStudy.hint.higher', 'Paired bars · higher is better');
    }
    return t('common.caseStudy.hint.bars', 'Paired bars · Milestone 1 and Milestone 3');
  });

  /** The gauges of a part-of-whole figure (OTIF of all deliveries); none when the whole is not known. */
  protected readonly gauges = computed<Gauge[]>(() => {
    const g = this.group();
    if (g.chart !== 'gauge') return [];
    const f = g.figures.find((x) => x.beforeOf && x.afterOf && x.beforeValue != null && x.afterValue != null);
    if (!f) return [];
    const one = (label: string, value: number, of: number): Gauge => {
      const pct = Math.max(0, Math.min(100, Math.round((value / of) * 100)));
      const a = Math.PI * (1 - pct / 100);
      const x = (75 + 60 * Math.cos(a)).toFixed(1);
      const y = (80 - 60 * Math.sin(a)).toFixed(1);
      return { label, pct, count: `${value} / ${of}`, path: `M15 80 A60 60 0 0 1 ${x} ${y}` };
    };
    return [one(this.m1, f.beforeValue!, f.beforeOf!), one(this.m3, f.afterValue!, f.afterOf!)];
  });

  /** The figures drawn as paired bars (all of them, less those the gauge or the share bar already shows). */
  protected readonly pairs = computed<Pair[]>(() => {
    const g = this.group();
    const inGauge = this.gauges().length ? new Set(g.figures.filter((x) => x.beforeOf && x.afterOf).map((x) => x.key)) : new Set<string>();
    const inMix = g.chart === 'share' && g.mix ? (k: string) => /TotConsumpPer$/.test(k) : () => false;
    return g.figures
      .filter((f) => !inGauge.has(f.key) && !inMix(f.key) && (f.beforeValue != null || f.afterValue != null))
      .map((f) => {
        const b = Math.max(0, f.beforeValue ?? 0);
        const a = Math.max(0, f.afterValue ?? 0);
        const max = Math.max(a, b);
        return {
          label: figureLabel(f.key), before: figureText(f, 'before'), after: figureText(f, 'after'),
          bw: max > 0 ? Math.max(1, (b / max) * 80) : 0, aw: max > 0 ? Math.max(1, (a / max) * 80) : 0,
        };
      });
  });

  protected readonly sources = computed(() => (this.group().mix?.after ?? []).map((s) => s.source));

  /** Each milestone's shares; widths scaled down when the entered shares add up to more than 100%. */
  protected readonly mixRows = computed<{ label: string; shares: (CaseStudyShare & { width: number })[] }[]>(() => {
    const mix = this.group().mix;
    const row = (label: string, shares: CaseStudyShare[]) => {
      const total = shares.reduce((a, s) => a + s.share, 0);
      const scale = total > 100 ? 100 / total : 1;
      return { label, shares: shares.map((s) => ({ ...s, width: s.share * scale })) };
    };
    return mix ? [row(this.m1, mix.before), row(this.m3, mix.after)] : [];
  });

  protected slot(source: string): number {
    return SOURCE_SLOT[source] ?? 6;
  }

  protected sourceName(source: string): string {
    return sourceLabel(source);
  }
}
