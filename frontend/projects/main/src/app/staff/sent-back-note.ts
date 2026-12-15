import { Component, computed, input } from '@angular/core';
import { DatePipe } from '@angular/common';
import { TextPipe, t } from '../content/page-text';

/** The agency's open send back of a case to its assessor (DesktopAssessmentController / SiteReviewController `sentBack`). */
export interface SentBack {
  at: string | null;
  by: string;
  remarks: string | null;
  fromRejection: boolean;
}

/** A list row's send back (SentBackNote.AddToRowsAsync: SentBackOn, SentBackBy, SentBackRemarks, SentBackFromRejection), or null. */
export function rowSentBack(row: Record<string, unknown> | null | undefined): SentBack | null {
  const by = row?.['SentBackBy'];
  if (typeof by !== 'string' || !by) return null;
  const at = row?.['SentBackOn'];
  const remarks = row?.['SentBackRemarks'];
  return {
    at: typeof at === 'string' ? at : null,
    by,
    remarks: typeof remarks === 'string' && remarks ? remarks : null,
    fromRejection: row?.['SentBackFromRejection'] === true,
  };
}

/**
 * 2026-12-14 (the user: the desktop assessor could not see the agency's comment when a case was sent back): who sent the case back
 * to the assessor, when, and the remarks. `compact`: the line under a list row's status; otherwise the box at the top of the
 * assessment details page (desktop and site).
 */
@Component({
  selector: 'zed-sent-back-note',
  imports: [DatePipe, TextPipe],
  template: `
    @if (note(); as n) {
      @if (compact()) {
        <span class="sbn-row" data-sent-back>
          <b>{{ 'Sent back by {by}' | t: 'staff.sentBack.row.by' : { by: n.by } }}@if (n.at) { · {{ n.at | date: 'd MMM yyyy' }} }</b>
          @if (n.remarks) { <span class="sbn-remarks">{{ n.remarks }}</span> }
        </span>
      } @else {
        <div class="alert alert-warning sbn" role="status" data-sent-back>
          <strong class="d-block">{{ title() }}</strong>
          <span class="d-block">{{ 'By {by}' | t: 'staff.sentBack.box.by' : { by: n.by } }}@if (n.at) { · {{ n.at | date: 'd MMM yyyy, h:mm a' }} }</span>
          <span class="d-block mt-1"><b>{{ 'Remarks:' | t: 'staff.sentBack.box.remarksLabel' }}</b> {{ n.remarks || ('No remarks were entered.' | t: 'staff.sentBack.box.noRemarks') }}</span>
        </div>
      }
    }
  `,
  styles: `
    .sbn-row { display: block; margin-top: 4px; font-size: 12px; color: #8a4b00; white-space: normal; overflow-wrap: anywhere; max-width: 320px; }
    .sbn-remarks { display: block; color: #4a3a2a; white-space: pre-line; }
    /* 2026-12-15 (the user: "Put background color in light red"): the box stands out from the yellow notes of the page. */
    .sbn { white-space: pre-line; overflow-wrap: anywhere; background: #fdecec; border: 1px solid #f3b9b9; color: #7a1f1f; }
  `,
})
export class SentBackNoteComponent {
  readonly note = input<SentBack | null | undefined>(null);
  readonly compact = input(false);

  protected readonly title = computed(() => this.note()?.fromRejection
    ? t('staff.sentBack.box.rejectionTitle', 'Sent back to the assessor from the rejection, into the last non-conformance round')
    : t('staff.sentBack.box.title', 'Sent back to the assessor'));
}
