import { NgTemplateOutlet } from '@angular/common';
import { Component, ViewEncapsulation, input } from '@angular/core';
import { TextPipe } from '../content/page-text';
import type { Block } from './milestone-layout';
import { MilestoneFoot, MilestoneHead, MilestoneIcon, MilestoneTrail } from './milestone-parts';
import type { MilestoneRequirement } from './milestone-report.api';
import { MilestoneOpenTable, MilestonePlanTable } from './milestone-tables';

/**
 * Every parameter as the milestone page on the web shows it: the parameter, its requirement, then each checkpoint with its
 * conformance, gap, remarks and handholding action plan; the time, technology and rationale once for the requirement.
 */
@Component({
  selector: 'zed-ms-parameters',
  imports: [NgTemplateOutlet, TextPipe, MilestoneIcon, MilestoneTrail, MilestoneHead, MilestoneFoot, MilestonePlanTable, MilestoneOpenTable],
  template: `
    @for (p of pages(); track $index; let first = $first; let last = $last) {
      <section class="rp-sheet ms-sheet" [id]="first ? 'ms-parameters' : 'ms-parameters-' + ($index + 1)">
        <zed-ms-head [heading]="heading()" [sub]="first ? sub() : ('Continued' | t: 'common.caseStudy.continued')" />
        @for (b of p.blocks; track $index) {
          @switch (b.kind) {
            @case ('parameter') {
              <div class="ms-par">
                <b>{{ b.parameter.number }}</b><h3>{{ b.parameter.name }}</h3>
                @if (b.parameter.exempted) { <span>{{ 'Exempted for this unit' | t: 'common.report.ms.parameters.exempted' }}</span> }
                @else { <span>{{ 'Conformance' | t: 'common.report.ms.row.conformance' }}</span><zed-ms-trail [values]="b.parameter.results.slice(-1)" /> }
              </div>
            }
            @case ('requirement') {
              <div class="ms-rqb">
                <b>{{ b.requirement.number }}</b>
                <span>{{ b.requirement.text }}@if (b.again) { <small>{{ '(continued)' | t: 'common.report.ms.continuedShort' }}</small> }</span>
                <zed-ms-trail [values]="b.requirement.results" />
              </div>
            }
            @case ('checkpoint') {
              @let c = b.checkpoint;
              <div class="ms-cpc" [class.ms-lst]="b.last">
                <div class="ms-ch"><b>{{ c.number }}</b><div>{{ c.text }}@if (c.points.length) { <ul>@for (x of c.points; track $index) { <li>{{ x }}</li> }</ul> }</div></div>
                <dl>
                  <div class="ms-rw"><dt>{{ 'Conformance' | t: 'common.report.ms.row.conformance' }}</dt><dd><zed-ms-trail [values]="c.results" /></dd></div>
                  <div class="ms-rw"><dt>{{ 'Gap identified' | t: 'common.report.ms.row.gap' }}</dt><dd>
                    @if (c.gaps.length) { <ng-container [ngTemplateOutlet]="points" [ngTemplateOutletContext]="{ $implicit: c.gaps }" /> }
                    @else { <span class="ms-mu">{{ c.results[0] === 'Yes' ? ('No gap' | t: 'common.report.ms.row.noGap') : ('Not recorded' | t: 'common.report.ms.notRecorded') }}</span> }
                  </dd></div>
                  <div class="ms-rw"><dt>{{ 'Remarks' | t: 'common.report.ms.row.remarks' }}</dt><dd>
                    @if (c.remarks.length) { <ng-container [ngTemplateOutlet]="points" [ngTemplateOutletContext]="{ $implicit: c.remarks }" /> } @else { <span class="ms-mu">—</span> }
                  </dd></div>
                  <div class="ms-rw"><dt>{{ 'Handholding action plan' | t: 'common.report.ms.row.plan' }}</dt><dd>
                    @if (c.actions.length) { <ng-container [ngTemplateOutlet]="actions" [ngTemplateOutletContext]="{ $implicit: c.actions }" /> }
                    @else { <span class="ms-mu">{{ c.results[0] === 'Yes' ? ('No action needed' | t: 'common.report.ms.row.noAction') : ('Not recorded' | t: 'common.report.ms.notRecorded') }}</span> }
                  </dd></div>
                </dl>
              </div>
            }
            @case ('end') { <ng-container [ngTemplateOutlet]="end" [ngTemplateOutletContext]="{ $implicit: b.requirement }" /> }
          }
        }
        @if (last && plan().length) {
          <div class="ms-sec">
            <h3 class="ms-h"><zed-ms-icon name="calendar" /><span>{{ 'Time plan' | t: 'common.report.ms.plan.title' }}</span></h3>
            <zed-ms-plan-table [rows]="plan()" [longest]="plan()[0]" />
          </div>
        }
        @if (last && open().length) {
          <div class="ms-sec">
            <h3 class="ms-h"><zed-ms-icon name="list" /><span>{{ 'Action items still open' | t: 'common.report.ms.open.title' }}</span></h3>
            <zed-ms-open-table [rows]="open()" />
          </div>
        }
        <zed-ms-foot [unit]="unit()" [milestone]="milestone()" [page]="page() + $index" />
      </section>
    }

    <ng-template #points let-list>
      @if (list.length > 1) { <ul class="ms-dt">@for (x of list; track $index) { <li>{{ x }}</li> }</ul> } @else { {{ list[0] }} }
    </ng-template>
    <ng-template #actions let-list>
      <ul class="ms-st" [class.ms-dt]="milestone() === 1 && list.length > 1">
        @for (a of list; track $index) {
          <li><span>{{ a.text }}</span>
            @if (a.done === true) { <span class="ms-wc ms-wy">{{ 'Completed' | t: 'common.report.ms.action.done' }}</span> }
            @else if (a.done === false) { <span class="ms-wc ms-wp">{{ 'Pending' | t: 'common.report.ms.action.pending' }}</span> }
          </li>
        }
      </ul>
    </ng-template>
    <ng-template #end let-r>
      <div class="ms-cpc ms-en">
        <dl>
          @if (!r.checkpoints.length) { <div class="ms-rw"><dt>{{ 'Checkpoints' | t: 'common.report.ms.row.checkpoints' }}</dt><dd class="ms-mu">{{ 'Not recorded' | t: 'common.report.ms.notRecorded' }}</dd></div> }
          @if (r.gaps.length) { <div class="ms-rw"><dt>{{ 'Other gaps' | t: 'common.report.ms.row.otherGaps' }}</dt><dd><ng-container [ngTemplateOutlet]="points" [ngTemplateOutletContext]="{ $implicit: r.gaps }" /></dd></div> }
          @if (r.actions.length) { <div class="ms-rw"><dt>{{ 'Other action items' | t: 'common.report.ms.row.otherActions' }}</dt><dd><ng-container [ngTemplateOutlet]="actions" [ngTemplateOutletContext]="{ $implicit: r.actions }" /></dd></div> }
          @if (r.days) { <div class="ms-rw"><dt>{{ 'Time needed' | t: 'common.report.ms.row.time' }}</dt><dd><b>{{ days(r) ? ('{count} days' | t: 'common.caseStudy.unit.days' : { count: r.days }) : r.days }}</b></dd></div> }
          @if (r.technology.length) { <div class="ms-rw"><dt>{{ 'Suggested technology' | t: 'common.report.ms.row.technology' }}</dt><dd><ng-container [ngTemplateOutlet]="points" [ngTemplateOutletContext]="{ $implicit: r.technology }" /></dd></div> }
          @if (r.rationale) { <div class="ms-rw"><dt>{{ 'Rationale' | t: 'common.report.ms.row.rationale' }}</dt><dd>{{ r.rationale }}</dd></div> }
          @if (r.remarks.length) { <div class="ms-rw"><dt>{{ 'Remarks at milestone {no}' | t: 'common.report.ms.row.remarksAt' : { no: milestone() } }}</dt><dd><ng-container [ngTemplateOutlet]="points" [ngTemplateOutletContext]="{ $implicit: r.remarks }" /></dd></div> }
        </dl>
      </div>
    </ng-template>
  `,
  styleUrl: './milestone-parameters.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneParameters {
  readonly pages = input.required<{ blocks: Block[] }[]>();
  readonly heading = input.required<string>();
  readonly sub = input.required<string>();
  /** The time plan or the open action items, when they fit under the last page. */
  readonly plan = input<MilestoneRequirement[]>([]);
  readonly open = input<{ requirement: MilestoneRequirement; items: string[] }[]>([]);
  readonly unit = input.required<string>();
  readonly milestone = input.required<number>();
  readonly page = input.required<number>();

  /** The days recorded as a number (an older case may have words). */
  protected days(r: MilestoneRequirement): boolean {
    return /^\d+$/.test(r.days);
  }
}
