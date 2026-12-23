import { Component, ViewEncapsulation, input } from '@angular/core';
import type { CaseStudyFigure, CaseStudyMix } from '../case-study/case-study.api';
import { changeWords, figureOf, rupees } from '../case-study/case-study-figures';
import { SOURCE_SLOT, groupIcon, groupName, labelOf, sourceLabel } from '../case-study/case-study-labels';
import { CaseStudyIcon } from '../case-study/case-study-parts';
import { TextPipe, t } from '../content/page-text';
import type { FigurePage } from './milestone-layout';
import { MilestoneFoot, MilestoneHead } from './milestone-parts';

/** The unit's own figures: as recorded at milestone 1, or before and after at milestone 3. */
@Component({
  selector: 'zed-ms-figures',
  imports: [TextPipe, CaseStudyIcon, MilestoneHead, MilestoneFoot],
  template: `
    @let start = milestone() === 1;
    @for (p of pages(); track $index; let first = $first) {
      <section class="rp-sheet ms-sheet" [id]="first ? 'ms-figures' : 'ms-figures-' + ($index + 1)">
        <zed-ms-head [heading]="start ? ('Figures at the start' | t: 'common.report.ms.figures.titleStart') : ('Figures before and after' | t: 'common.report.ms.figures.title')"
          [sub]="!first ? ('Continued' | t: 'common.caseStudy.continued') : start ? ('As recorded at the unit in milestone 1' | t: 'common.report.ms.figures.subStart')
            : ('Before is milestone 1, after is milestone 3' | t: 'common.report.ms.figures.sub')" />
        <div class="ms-fgs">
          @for (column of [p.left, p.right]; track $index) {
            <div>
              @for (g of column; track g.key) {
                <section class="ms-fg">
                  <h4><zed-cs-icon [name]="icon(g.key)" /><span>{{ g.savings ? ('Savings from the handholding' | t: 'common.caseStudy.savings.tableTitle') : group(g.group) }}@if (g.again) { <small>{{ '(continued)' | t: 'common.report.ms.continuedShort' }}</small> }</span></h4>
                  @if (g.mix && g.group.mix; as m) {
                    <div class="ms-mx">
                      <p>{{ 'Energy sources' | t: 'common.report.ms.figures.sources' }}</p>
                      @if (!start) { <div><span>{{ 'Before' | t: 'common.caseStudy.before' }}</span><div class="ms-sb">@for (s of m.before; track s.source) { <i [class]="'ms-e' + slot(s.source)" [style.flex]="s.share"></i> }</div></div> }
                      <div>@if (!start) { <span>{{ 'After' | t: 'common.caseStudy.after' }}</span> }<div class="ms-sb" [class.ms-wide]="start">@for (s of start ? m.before : m.after; track s.source) { <i [class]="'ms-e' + slot(s.source)" [style.flex]="s.share"></i> }</div></div>
                      <ul>@for (s of sources(m); track s.source) { <li><i [class]="'ms-e' + slot(s.source)"></i>{{ source(s.source) }} <b>{{ start ? s.before + '%' : ('{before} to {after}' | t: 'common.report.ms.figures.fromTo' : { before: s.before + '%', after: s.after + '%' }) }}</b></li> }</ul>
                    </div>
                  }
                  @if (start) {
                    <ul>@for (f of g.figures; track f.key) { <li><span>{{ label(f) }}</span><b>{{ value(f, 'before') }}</b></li> }</ul>
                  } @else {
                    @for (f of g.figures; track f.key) {
                      <div class="ms-ba">
                        <p><span>{{ label(f) }}</span><span [class]="'ms-t' + (f.tone || 'none')">{{ change(f) }}</span></p>
                        @for (side of sides; track side) {
                          <div [class.ms-after]="side === 'after'">
                            <span>{{ side === 'before' ? ('Before' | t: 'common.caseStudy.before') : ('After' | t: 'common.caseStudy.after') }}</span>
                            @if (f.beforeValue != null && f.afterValue != null) { <i [style.width.%]="size(f, side)"></i> } @else { <em></em> }
                            <b>{{ value(f, side) }}</b>
                          </div>
                        }
                      </div>
                    }
                  }
                  @if (g.savings; as s) {
                    <ul>
                      @for (x of s.items; track x.key) { <li><span>{{ x.label }}</span><b>{{ money(x.amount) }}</b></li> }
                      <li class="ms-sum"><span>{{ 'Total savings in a year' | t: 'common.caseStudy.savings.totalYear' }}</span><b>{{ money(s.total) }}</b></li>
                    </ul>
                  }
                  @if (g.measures) {
                    <div class="ms-ms">
                      <p>{{ 'Measures taken' | t: 'common.caseStudy.results.measures' }}</p>
                      @if (start || g.group.measuresBefore === g.group.measuresAfter) { <div>{{ g.group.measuresBefore || g.group.measuresAfter }}</div> }
                      @else {
                        @if (g.group.measuresBefore) { <div><span>{{ 'Before' | t: 'common.caseStudy.before' }}</span>{{ g.group.measuresBefore }}</div> }
                        @if (g.group.measuresAfter) { <div><span>{{ 'After' | t: 'common.caseStudy.after' }}</span>{{ g.group.measuresAfter }}</div> }
                      }
                    </div>
                  }
                </section>
              }
            </div>
          }
        </div>
        <zed-ms-foot [unit]="unit()" [milestone]="milestone()" [page]="page() + $index" />
      </section>
    }
  `,
  styleUrl: './milestone-figures.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneFigures {
  readonly pages = input.required<FigurePage[]>();
  readonly unit = input.required<string>();
  readonly milestone = input.required<number>();
  readonly page = input.required<number>();

  protected readonly sides = ['before', 'after'] as const;
  protected readonly icon = groupIcon;
  protected readonly group = groupName;
  protected readonly label = labelOf;
  protected readonly money = rupees;
  protected readonly source = sourceLabel;
  protected readonly value = figureOf;
  protected readonly slot = (source: string) => SOURCE_SLOT[source] ?? 6;

  protected sources(m: CaseStudyMix): { source: string; before: number; after: number }[] {
    const share = (list: { source: string; share: number }[], source: string) => list.find((x) => x.source === source)?.share ?? 0;
    return [...new Set([...m.before, ...m.after].map((x) => x.source))].map((source) => ({ source, before: share(m.before, source), after: share(m.after, source) }));
  }

  /** "12% lower, better"; '' when either value is no number. */
  protected change(f: CaseStudyFigure): string {
    if (f.beforeValue == null || f.afterValue == null) return '';
    if (f.beforeValue === f.afterValue) return t('common.caseStudy.change.none', 'No change');
    const change = f.afterValue < f.beforeValue && f.change == null ? '' : changeWords(f);
    return f.tone === 'good' ? t('common.report.ms.figures.better', '{change}, better', { change }) : f.tone === 'bad' ? t('common.report.ms.figures.worse', '{change}, worse', { change }) : change;
  }

  /** A bar's length: the larger of the two fills it (a part of a whole: its share). */
  protected size(f: CaseStudyFigure, side: 'before' | 'after'): number {
    const part = (value: number | null, of: number | null) => Math.abs(value ?? 0) / (f.beforeOf && f.afterOf && of ? of : 1);
    const [a, b] = [part(f.beforeValue, f.beforeOf), part(f.afterValue, f.afterOf)];
    const most = Math.max(a, b);
    return most ? Math.round(((side === 'before' ? a : b) / most) * 100) : 0;
  }
}
