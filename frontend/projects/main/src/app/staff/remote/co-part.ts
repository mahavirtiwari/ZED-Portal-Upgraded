import { Component, computed, input, output } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { CoAssessorPart } from './remote.api';

/**
 * 2026-12-29 (the user): a case with two assessors. Each assessor changes the own parameters only (the server refuses the others'):
 * the co-assessor those allotted to the co-assessor, the lead all others. The same in the first review and in an NC round.
 */
export function ownParameter(isLead: boolean, part: CoAssessorPart | null | undefined, sectionCode: string): boolean {
  if (!part) return isLead;
  const code = sectionCode.trim().toLowerCase();
  return part.sections.some((s) => s.trim().toLowerCase() === code) !== isLead;
}

/** The co-assessor's part in one line, for both assessors, with the co-assessor's "Edit my part again". */
@Component({
  selector: 'zed-co-part',
  imports: [TextPipe],
  template: `
    @if (line(); as l) {
      <div class="alert co-part" [class.alert-warning]="l.tone === 'wait'" [class.alert-success]="l.tone === 'done'" [class.alert-info]="l.tone === 'info'" role="status" [attr.data-co-part]="l.tone">
        <span>{{ l.text }}</span>
        @if (part().submitted && part().remarks) { <span class="co-remarks">{{ 'Comments: {text}' | t: 'staff.coPart.comments.label' : { text: part().remarks } }}</span> }
        @if (!lead() && part().submitted) {
          <button type="button" class="btn btn-dark btn-sm co-reopen" [disabled]="busy()" (click)="reopen.emit()">{{ 'Edit my part again' | t: 'staff.coPart.reopen.button' }}</button>
        }
      </div>
    }
  `,
  styles: `
    .co-part { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 16px; }
    .co-part > span { overflow-wrap: anywhere; }
    .co-remarks { flex: 1 1 100%; order: 3; white-space: pre-line; }
    .co-reopen { margin-left: auto; }
  `,
})
export class CoPartLine {
  readonly part = input.required<CoAssessorPart>();
  /** The viewer is the lead assessor (else the co-assessor). */
  readonly lead = input.required<boolean>();
  readonly busy = input(false);
  readonly reopen = output<void>();

  protected readonly line = computed<{ tone: 'wait' | 'done' | 'info'; text: string } | null>(() => {
    const p = this.part();
    const name = p.name ?? '';
    const count = p.sections.length;
    if (!p.required) return this.lead() ? null : { tone: 'info', text: t('staff.coPart.co.none', 'No parameter is allotted to you here; you can view it.') };
    if (this.lead())
      return p.submitted
        ? { tone: 'done', text: t('staff.coPart.lead.submitted', 'Co-assessor {name} final submitted on {date}.', { name, date: p.submittedOn ?? '' }) }
        : { tone: 'wait', text: t('staff.coPart.lead.waiting', 'Waiting for co-assessor {name} to final submit ({count} parameter(s)). You can final submit after that.', { name, count }) };
    return p.submitted
      ? { tone: 'done', text: t('staff.coPart.co.submitted', 'You final submitted your part on {date}. The lead assessor now final submits the assessment.', { date: p.submittedOn ?? '' }) }
      : { tone: 'info', text: t('staff.coPart.co.open', '{count} parameter(s) are allotted to you. Review them, then Final Submit your part. The lead assessor final submits the assessment after you.', { count }) };
  });
}
