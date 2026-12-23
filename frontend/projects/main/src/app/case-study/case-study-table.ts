import { Component, ViewEncapsulation, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import { changeText, figureOf } from './case-study-figures';
import { figureLabel, groupIcon, groupTitle, sourceLabel } from './case-study-labels';
import { FigureRow } from './case-study-layout';
import { CaseStudyFoot, CaseStudyHead, CaseStudyIcon } from './case-study-parts';

/** "All figures" (2026-12-23): every ticked figure, improved or not, on as many pages as it needs. */
@Component({
  selector: 'zed-cs-table',
  imports: [TextPipe, CaseStudyIcon, CaseStudyHead, CaseStudyFoot],
  template: `
    @for (rows of pages(); track $index; let first = $first) {
      <section class="rp-sheet cs-sheet cs-figs" [id]="first ? 'cs-figures' : 'cs-figures-' + ($index + 1)">
        <zed-cs-head [heading]="'All figures' | t: 'common.caseStudy.results.table'"
          [sub]="first ? ('Before the handholding and after it, as recorded at the unit' | t: 'common.caseStudy.table.sub') : ('Continued' | t: 'common.caseStudy.continued')" />
        <table class="cs-fig">
          <thead><tr>
            <th>{{ 'Figure' | t: 'common.caseStudy.table.figure' }}</th>
            <th class="cs-num">{{ 'Before' | t: 'common.caseStudy.before' }}</th>
            <th class="cs-num">{{ 'After' | t: 'common.caseStudy.after' }}</th>
            <th class="cs-num">{{ 'Change' | t: 'common.caseStudy.table.change' }}</th>
            <th>{{ 'Result' | t: 'common.caseStudy.table.result' }}</th>
          </tr></thead>
          <tbody>
            @for (r of rows; track $index) {
              @switch (r.kind) {
                @case ('group') { <tr class="cs-grp"><th colspan="5" scope="rowgroup"><div><zed-cs-icon [name]="icon(r.key)" />{{ group(r.key) }}</div></th></tr> }
                @case ('mix') {
                  <tr>
                    <td>{{ 'Energy mix: {source}' | t: 'common.caseStudy.table.mix' : { source: source(r.source) } }}</td>
                    <td class="cs-num">{{ r.before }}%</td><td class="cs-num cs-new">{{ r.after }}%</td>
                    <td class="cs-num">{{ change({ change: r.change, changeKind: 'pts' }) }}</td><td></td>
                  </tr>
                }
                @case ('figure') {
                  <tr>
                    <td>{{ label(r.figure.key) }}</td>
                    <td class="cs-num">{{ value(r.figure, 'before') }}</td><td class="cs-num cs-new">{{ value(r.figure, 'after') }}</td>
                    <td class="cs-num">{{ change(r.figure) }}</td>
                    <td>@if (r.figure.tone) { <span [class]="'cs-chip cs-' + r.figure.tone">{{ result(r.figure.tone) }}</span> }</td>
                  </tr>
                }
                @case ('measures') {
                  <tr class="cs-ms"><td colspan="5"><b>{{ 'Measures taken' | t: 'common.caseStudy.results.measures' }}</b>
                    @if (r.before) { <span><em>{{ 'Before' | t: 'common.caseStudy.before' }}</em> {{ r.before }}</span> }
                    @if (r.after) { <span><em>{{ 'After' | t: 'common.caseStudy.after' }}</em> {{ r.after }}</span> }</td></tr>
                }
              }
            }
          </tbody>
        </table>
        <zed-cs-foot [unit]="unit()" [page]="page() + $index" />
      </section>
    }
  `,
  styleUrl: './case-study-table.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class CaseStudyTable {
  readonly pages = input.required<FigureRow[][]>();
  readonly unit = input.required<string>();
  readonly page = input.required<number>();

  protected readonly icon = groupIcon;
  protected readonly group = groupTitle;
  protected readonly label = figureLabel;
  protected readonly source = sourceLabel;
  protected readonly value = figureOf;
  protected readonly change = changeText;

  protected result(tone: string): string {
    return tone === 'good' ? t('common.caseStudy.result.improved', 'Improved')
      : tone === 'bad' ? t('common.caseStudy.result.notImproved', 'Not improved') : t('common.caseStudy.change.none', 'No change');
  }
}
