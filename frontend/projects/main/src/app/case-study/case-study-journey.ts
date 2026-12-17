import { Component, ViewEncapsulation, input } from '@angular/core';
import { TextPipe, t } from '../content/page-text';
import { CaseStudyRequirement } from './case-study.api';

/**
 * A requirement's journey in the handholding case study (2026-12-17): the baseline answer and gaps (Milestone 1), the action
 * plan, the two progress reviews (Milestones 2 and 3) and, when Admin shows it, the technology taken up and why.
 * Styles: case-study-journey.scss (unencapsulated, under .zed-report.cs-study).
 */
@Component({
  selector: 'zed-case-study-requirement',
  imports: [TextPipe],
  template: `
    <div class="cs-req">
      <div class="cs-rh"><b>{{ q().code }} {{ q().name }}</b>@if (q().section) { <small>{{ q().section }}</small> }</div>
      <div class="cs-steps">
        <div class="cs-step">
          <div class="cs-sh">{{ 'Baseline' | t: 'common.caseStudy.journey.baseline' }}</div>
          <div class="cs-dt">{{ 'Milestone 1' | t: 'common.caseStudy.milestone1' }}@if (q().baselineDate) { · {{ q().baselineDate }} }</div>
          @if (q().baseline) { <span [class]="'cs-pill cs-p-' + q().baselineTone">{{ answerLabel(q().baseline) }}</span> }
          @if (q().gaps.length) { <ul>@for (x of q().gaps; track $index) { <li>{{ x }}</li> }</ul> }
        </div>
        <div class="cs-step">
          <div class="cs-sh">{{ 'Action plan' | t: 'common.caseStudy.journey.plan' }}</div>
          @if (q().days) { <div class="cs-dt">{{ '{days} days' | t: 'common.caseStudy.journey.days' : { days: q().days } }}</div> }
          @if (q().plan.length) { <ul>@for (x of q().plan; track $index) { <li>{{ x }}</li> }</ul> }
          @else { <div class="cs-mini">{{ 'No action planned' | t: 'common.caseStudy.journey.noPlan' }}</div> }
        </div>
        @for (r of [q().review1, q().review2]; track $index) {
          <div class="cs-step">
            <div class="cs-sh">{{ 'Progress review {no}' | t: 'common.caseStudy.journey.review' : { no: $index + 1 } }}</div>
            <div class="cs-dt">{{ 'Milestone {no}' | t: 'common.caseStudy.milestoneNo' : { no: $index + 2 } }}@if (r?.date) { · {{ r!.date }} }</div>
            @if (r) {
              @if (r.result) { <span [class]="'cs-pill cs-p-' + r.tone">{{ answerLabel(r.result) }}</span> }
              @if (r.remarks) { <div>{{ r.remarks }}</div> }
            } @else {
              <div class="cs-mini">{{ 'Not reviewed' | t: 'common.caseStudy.journey.notReviewed' }}</div>
            }
          </div>
        }
      </div>
      @if (technology() && (q().technology.length || q().rationale)) {
        <div class="cs-tech">
          @if (q().technology.length) { <div><b>{{ 'Technology taken up:' | t: 'common.caseStudy.journey.technology' }}</b> {{ q().technology.join(' · ') }}</div> }
          @if (q().rationale) { <div><b>{{ 'Why this technology:' | t: 'common.caseStudy.journey.rationale' }}</b> {{ q().rationale }}</div> }
        </div>
      }
    </div>
  `,
  styleUrl: './case-study-journey.scss',
  encapsulation: ViewEncapsulation.None,
})
export class CaseStudyRequirementView {
  readonly q = input.required<CaseStudyRequirement>();
  /** Admin shows the technology taken up (Case Study Settings → Sections). */
  readonly technology = input(true);

  protected answerLabel(answer: string): string {
    switch (answer.trim().toLowerCase()) {
      case 'yes': return t('common.caseStudy.answer.yes', 'Yes');
      case 'no': return t('common.caseStudy.answer.no', 'No');
      case 'partial': return t('common.caseStudy.answer.partial', 'Partial');
      default: return answer;
    }
  }
}
