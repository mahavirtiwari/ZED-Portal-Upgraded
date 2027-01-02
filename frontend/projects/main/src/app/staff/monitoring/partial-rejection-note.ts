import { Component, computed, input } from '@angular/core';
import { shortDay } from '../assessment/da-details.overview';
import { t } from '../../content/page-text';

/** A partial rejection's dates (server: PartialRejection.Window). */
export interface PartialRejectionWindow {
  on: string;
  reviewBy: string;
  rejectsOn: string;
  /** 2026-12-17: the NC's own date (NcFinalClosureDt), for "Not answered by". */
  ncDue?: string | null;
}

/**
 * 2026-12-15 (the user: "in partial rejection section also, there is some timeline set. If agency or admin have not reviewed the
 * case, it will be rejected after that stipulated time from partial rejection, and report will be generated and shared with the
 * MSME"): over the review buttons of a partially rejected case, the day it was partially rejected, the last day to confirm the
 * rejection or send it back, and the day the system rejects it on its own and mails the report. A tint and a thin full border.
 */
@Component({
  selector: 'zed-partial-rejection-note',
  template: `
    @if (text(); as x) {
      <div class="zc-pr-note" role="note" data-partial-rejection><strong>{{ x.lead }}</strong> {{ x.body }}</div>
    }
  `,
  styles: `
    .zc-pr-note { margin: 10px 0 14px; padding: 10px 14px; border: 1px solid #f0b9b2; border-radius: 10px; background: #fdecea; color: #7c2219;
      font-size: 13.5px; text-align: left; overflow-wrap: anywhere; }
  `,
})
export class PartialRejectionNote {
  readonly window = input<PartialRejectionWindow | null | undefined>(null);

  protected readonly text = computed(() => {
    const w = this.window();
    if (!w) return null;
    const rejectsOn = new Date(w.rejectsOn);
    const over = !Number.isNaN(rejectsOn.getTime()) && rejectsOn.getTime() <= Date.now();
    return {
      lead: t('staff.partialRejection.lead', 'Partially rejected on {date}.', { date: shortDay(w.on) }),
      body: over
        ? t('staff.partialRejection.over', 'It was not reviewed by {date}, so the system rejects the case and mails the assessment report to the unit.',
            { date: shortDay(w.reviewBy) })
        : t('staff.partialRejection.body', 'The agency or the Master Admin confirms the rejection or sends the case back by {date}. If neither is done, the system rejects the case on {rejects} and mails the assessment report to the unit.',
            { date: shortDay(w.reviewBy), rejects: shortDay(w.rejectsOn) }),
    };
  });
}
