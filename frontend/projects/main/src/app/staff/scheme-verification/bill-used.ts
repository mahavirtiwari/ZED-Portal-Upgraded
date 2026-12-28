import { Component, input } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { day, money } from './scheme-shared';

/** Another claim of the unit with the same bill number (backend BillUse). */
export interface BillUse {
  applicationId: number;
  certificateNo: string | null;
  /** yyyy-MM-dd, or as the old form stored it. */
  billDate: string | null;
  amount: number | null;
}

/**
 * 2026-12-29 (the user, rule 12): the same bill for another certificate is accepted, so whoever checks the claim is told at the bill
 * number where else it was used. Information only; it is on the staff pages, never on the applicant's.
 */
@Component({
  selector: 'zed-bill-used',
  imports: [TextPipe],
  template: `
    @for (u of uses(); track $index) {
      <div class="bu" role="note">
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 3.5 2.5 20h19L12 3.5z" /><path d="M12 10v4.5" /><path d="M12 17.2v.1" /></svg>
        <span>
          <b>{{ text(u) }}</b>
          @if (u.billDate) { <span class="bu-line">{{ 'Bill date: {date}' | t: 'staff.billUsed.date' : { date: date(u.billDate) } }}</span> }
          @if (u.amount !== null) { <span class="bu-line">{{ 'Amount: Rs. {amount}' | t: 'staff.billUsed.amount' : { amount: money(u.amount) } }}</span> }
        </span>
      </div>
    }
  `,
  styles: `
    :host { display: block; width: fit-content; max-width: 100%; }
    .bu { display: flex; align-items: flex-start; gap: 8px; margin-top: 6px; padding: 8px 10px; border: 1px solid #e6c67a; border-radius: 8px;
      background: #fff6df; color: #5c4306; font-size: 12.5px; line-height: 1.4; text-align: left; overflow-wrap: anywhere; }
    .bu svg { flex: 0 0 16px; width: 16px; height: 16px; margin-top: 1px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
    .bu b { display: block; font-weight: 600; }
    .bu-line { display: inline-block; margin-right: 12px; }
  `,
})
export class BillUsed {
  readonly uses = input.required<BillUse[]>();
  protected readonly money = money;

  protected text(u: BillUse): string {
    return u.certificateNo
      ? t('staff.billUsed.text', 'This bill number was also used in application no. {id} (certificate no. {certificate}).', { id: u.applicationId, certificate: u.certificateNo })
      : t('staff.billUsed.textNoCertificate', 'This bill number was also used in application no. {id}.', { id: u.applicationId });
  }

  /** An old claim's date is shown as it was stored (its day and month cannot be told apart). */
  protected date(v: string): string {
    return /^\d{4}-\d{2}-\d{2}/.test(v) ? day(v) : v;
  }
}
