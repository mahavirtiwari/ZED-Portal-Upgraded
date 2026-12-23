import { Component, ViewEncapsulation, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import { dayText, daysText } from './milestone-layout';
import { MilestoneFoot, MilestoneHead, MilestoneIcon } from './milestone-parts';
import type { MilestoneEvent, MilestonePerson } from './milestone-report.api';

/** Who came, and the meetings and trainings of the visit with who took part. */
@Component({
  selector: 'zed-ms-visit',
  imports: [TextPipe, MilestoneIcon, MilestoneHead, MilestoneFoot],
  template: `
    @for (p of pages(); track $index; let first = $first) {
      <section class="rp-sheet ms-sheet" [id]="first ? 'ms-visit' : 'ms-visit-' + ($index + 1)">
        <zed-ms-head [heading]="heading()"
          [sub]="first ? ('Who came, what was held and who took part' | t: 'common.report.ms.visit.sub') : ('Continued' | t: 'common.caseStudy.continued')" />
        @if (first && team().length) {
          <h3 class="ms-h"><zed-ms-icon name="people" /><span>{{ 'Handholding team' | t: 'common.report.ms.visit.team' }}</span></h3>
          <ul class="ms-team">
            @for (m of team(); track $index) { <li><b>{{ m.name }}</b><span>{{ role(m) }}</span>@if (m.days.length) { <em>{{ days(m.days) }}</em> }</li> }
          </ul>
        }
        @if (p.rows.length) {
          <div [class.ms-sec]="first && team().length">
            @if (first) { <h3 class="ms-h"><zed-ms-icon name="calendar" /><span>{{ 'During the visit' | t: 'common.report.ms.visit.during' }}</span></h3> }
            <ol class="ms-tl">
              @for (e of p.rows; track $index) {
                <li class="ms-e">
                  <time>{{ short(e.date) }}@if (e.time) { <small>{{ e.time }}</small> }</time>
                  <span class="ms-dot"><zed-ms-icon [name]="e.kind === 'open' || e.kind === 'close' ? 'message' : 'training'" /></span>
                  <div class="ms-c">
                    <h4>{{ title(e) }}</h4>
                    @if (e.topic) { <p class="ms-topic">{{ e.topic }}</p> }
                    @if (e.text) { <p class="ms-text">{{ e.text }}</p> }
                    @if (e.by) { <p class="ms-by">{{ 'By {name}' | t: 'common.report.ms.visit.by' : { name: e.by } }}</p> }
                    @if (e.people.length) {
                      <ul class="ms-pp" [attr.aria-label]="'Participants' | t: 'common.report.ms.visit.participantsAria'">
                        @for (x of e.people; track $index) { <li><b>{{ x.label }}</b><span>{{ x.value }}</span></li> }
                      </ul>
                    }
                  </div>
                </li>
              }
            </ol>
          </div>
        }
        <zed-ms-foot [unit]="unit()" [milestone]="milestone()" [page]="page() + $index" />
      </section>
    }
  `,
  styleUrl: './milestone-visit.scss',
  encapsulation: ViewEncapsulation.None,
  host: { style: 'display:contents' },
})
export class MilestoneVisit {
  readonly pages = input.required<{ rows: MilestoneEvent[] }[]>();
  readonly team = input.required<MilestonePerson[]>();
  readonly heading = input.required<string>();
  readonly unit = input.required<string>();
  readonly milestone = input.required<number>();
  readonly page = input.required<number>();

  protected readonly days = daysText;
  /** The day without its year (the visit's year is on the unit page). */
  protected readonly short = (iso: string) => dayText(iso).replace(/^(\d{1,2} [A-Z][a-z]{2}) \d{4}$/, '$1');

  protected role(m: MilestonePerson): string {
    switch (m.role) {
      case 'lead': return t('common.report.ms.role.lead', 'Lead consultant');
      case 'co': return t('common.report.ms.role.co', 'Co-consultant');
      default: return t('common.report.ms.role.expert', 'Technical expert');
    }
  }

  protected title(e: MilestoneEvent): string {
    switch (e.kind) {
      case 'open': return t('common.report.ms.event.open', 'Opening meeting');
      case 'close': return t('common.report.ms.event.close', 'Closing meeting');
      case 'zed': return t('common.report.ms.event.zed', 'Training on ZED');
      default: return t('common.report.ms.event.plan', 'Training on the handholding implementation plan');
    }
  }
}
