import { Component, ViewEncapsulation, input } from '@angular/core';
import { TextPipe } from '../content/page-text';
import { daysOf } from './milestone-layout';
import type { MilestoneRequirement } from './milestone-report.api';

/** The requirements by the time they need, the longest first. */
@Component({
  selector: 'zed-ms-plan-table',
  imports: [TextPipe],
  template: `
    <table class="ms-tb">
      <thead><tr>
        <th>{{ 'Requirement' | t: 'common.report.ms.table.requirement' }}</th><th class="ms-tech">{{ 'Suggested technology' | t: 'common.report.ms.row.technology' }}</th>
        <th class="ms-dy">{{ 'Time needed' | t: 'common.report.ms.row.time' }}</th>
      </tr></thead>
      <tbody>
        @for (r of rows(); track r.number) {
          <tr>
            <td><b>{{ r.number }}</b> {{ r.text }}</td>
            <td><span class="ms-mo">{{ 'Suggested technology' | t: 'common.report.ms.row.technology' }}: </span>{{ r.technology.join('; ') || '–' }}</td>
            <td class="ms-dy"><span class="ms-db"><i [style.width.%]="(days(r) / days(longest())) * 100"></i></span><span class="ms-dd">{{ days(r) === 1 ? ('1 day' | t: 'common.caseStudy.unit.oneDay') : ('{count} days' | t: 'common.caseStudy.unit.days' : { count: days(r) }) }}</span></td>
          </tr>
        }
      </tbody>
    </table>`,
  styleUrl: './milestone-tables.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestonePlanTable {
  readonly rows = input.required<MilestoneRequirement[]>();
  /** The requirement that needs the longest: its bar is full. */
  readonly longest = input.required<MilestoneRequirement>();
  protected readonly days = daysOf;
}

/** The action items not completed yet. */
@Component({
  selector: 'zed-ms-open-table',
  imports: [TextPipe],
  template: `
    <table class="ms-tb">
      <thead><tr><th>{{ 'Requirement' | t: 'common.report.ms.table.requirement' }}</th><th class="ms-half">{{ 'Action items still open' | t: 'common.report.ms.open.title' }}</th></tr></thead>
      <tbody>
        @for (x of rows(); track x.requirement.number) {
          <tr>
            <td><b>{{ x.requirement.number }}</b> {{ x.requirement.text }}</td>
            <td><ul [class.ms-dt]="x.items.length > 1">@for (i of x.items; track $index) { <li>{{ i }}</li> }</ul></td>
          </tr>
        }
      </tbody>
    </table>`,
  styleUrl: './milestone-tables.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneOpenTable {
  readonly rows = input.required<{ requirement: MilestoneRequirement; items: string[] }[]>();
}
