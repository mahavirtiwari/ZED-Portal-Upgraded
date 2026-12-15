import { Component, computed, input } from '@angular/core';
import { ReviewStep, shownDate } from './expenditure.api';
import { TextPipe, t } from '../../content/page-text';

/** The Indian date of a UTC time stamp ("2026-12-04T20:00:00Z" → "05 Dec 2026"). */
export function istDate(iso: string | null | undefined): string {
  if (!iso) return '—';
  const at = Date.parse(iso.endsWith('Z') || /[+-]\d\d:\d\d$/.test(iso) ? iso : iso + 'Z');
  return Number.isNaN(at) ? shownDate(iso) : shownDate(new Date(at + 330 * 60000).toISOString());
}

/** One step's words: "Uploaded 05 Dec 2026", "Uploaded again 08 Dec 2026", "Returned 07 Dec 2026: Wrong GSTIN", "Approved 09 Dec 2026". */
export function stepText(s: ReviewStep, again: boolean): string {
  const date = istDate(s.on);
  switch (s.step) {
    case 'Returned':
      return s.remarks
        ? t('staff.expenditure.history.returnedText', 'Returned {date}: {remarks}', { date, remarks: s.remarks })
        : t('staff.expenditure.history.returnedPlain', 'Returned {date}', { date });
    case 'Approved':
      return s.remarks
        ? t('staff.expenditure.history.approvedText', 'Approved {date}: {remarks}', { date, remarks: s.remarks })
        : t('staff.expenditure.history.approvedPlain', 'Approved {date}', { date });
    default:
      return again
        ? t('staff.expenditure.history.uploadedAgain', 'Uploaded again {date}', { date })
        : t('staff.expenditure.history.uploaded', 'Uploaded {date}', { date });
  }
}

/**
 * 2026-12-15 (the user approved the invoice flow fixes: the approval overwrote the return's remarks and there was no history): an
 * invoice's steps as a short timeline, oldest first: "Uploaded 05 Dec · Returned 07 Dec: Wrong GSTIN · Uploaded again 08 Dec ·
 * Approved 09 Dec". Shown in the Master Admin's review and in the agency's (organisation's) View.
 */
@Component({
  selector: 'zed-invoice-timeline',
  imports: [TextPipe],
  styles: `
    :host { display: block; margin: 0 0 12px; }
    h4 { margin: 0 0 6px; font-size: 12.5px; font-weight: 700; color: #3d5559; }
    ol { list-style: none; margin: 0; padding: 0; display: flex; flex-wrap: wrap; gap: 6px; }
    li { display: inline-flex; align-items: baseline; gap: 6px; padding: 4px 10px; border-radius: 999px; font-size: 12.5px; line-height: 1.4;
      background: #eef2f2; color: #3d5559; overflow-wrap: anywhere; max-width: 100%; }
    li.ret { background: #fbe8e5; color: #9b2c22; }
    li.app { background: #e2f3eb; color: #1b6b4c; }
    li small { font-size: 11.5px; color: inherit; opacity: .85; }
  `,
  template: `
    @if (items().length) {
      <h4>{{ 'History' | t: 'staff.expenditure.history.title' }}</h4>
      <ol [attr.aria-label]="'Invoice history' | t: 'staff.expenditure.history.aria'">
        @for (i of items(); track $index) {
          <li [class.ret]="i.step === 'Returned'" [class.app]="i.step === 'Approved'" [attr.data-step]="i.step">
            <span>{{ i.text }}</span>@if (i.by) { <small>{{ i.by }}</small> }
          </li>
        }
      </ol>
    }
  `,
})
export class InvoiceTimeline {
  readonly history = input<ReviewStep[] | null | undefined>(null);

  protected readonly items = computed(() => {
    let uploads = 0;
    return (this.history() ?? []).map((s) => {
      const again = s.step === 'Uploaded' && uploads++ > 0;
      return { step: s.step, text: stepText(s, again), by: s.step === 'Uploaded' ? null : (s.by ?? null) };
    });
  });
}
