import { Component, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe } from '../../content/page-text';
import { lastMonths, ratingMonthLabel } from './ratings.api';

/** A range of months: From and To, at most 12 months, never after this month. */
export interface RatingRange { from: string; to: string }

/** The newest month first; a range can reach two years back. */
export const RANGE_MONTHS = lastMonths(24);

/** This month alone: the default range of every rating page. */
export function thisMonthRange(): RatingRange {
  return { from: RANGE_MONTHS[0], to: RANGE_MONTHS[0] };
}

/** The range as the API's query (from/to; one month = month). */
export function rangeParams(r: RatingRange): Record<string, string> {
  return r.from === r.to ? { month: r.to } : { from: r.from, to: r.to };
}

/**
 * Keeps a picked range valid: the first month never after the last and at most 12 months in all. The month just picked wins; the
 * other one moves.
 */
export function fixRange(r: RatingRange, changed: 'from' | 'to'): RatingRange {
  const index = (m: string) => Math.max(0, RANGE_MONTHS.indexOf(m));
  let from = index(r.from);
  let to = index(r.to);
  if (changed === 'from') {
    if (to > from) to = from;
    if (from - to > 11) to = from - 11;
  } else {
    if (from < to) from = to;
    if (from - to > 11) from = to + 11;
  }
  return { from: RANGE_MONTHS[from], to: RANGE_MONTHS[to] };
}

/**
 * 2026-12-15 (the user: "Please also show the date range filter in all modules, all users"): the From and To months of the rating
 * pages (My rating, the leaderboards of every module tab, the cards). One month is the month's rating; more months show their average.
 */
@Component({
  selector: 'zed-rating-range',
  imports: [FormsModule, TextPipe],
  template: `
    <label class="rr-field">{{ 'From' | t: 'staff.ratings.range.from' }}
      <select class="form-select" name="rrFrom" [ngModel]="range().from" (ngModelChange)="pick('from', $event)">
        @for (m of months; track m) { <option [value]="m">{{ label(m) }}</option> }
      </select>
    </label>
    <label class="rr-field">{{ 'To' | t: 'staff.ratings.range.to' }}
      <select class="form-select" name="rrTo" [ngModel]="range().to" (ngModelChange)="pick('to', $event)">
        @for (m of months; track m) { <option [value]="m">{{ label(m) }}</option> }
      </select>
    </label>
  `,
  styles: `
    :host { display: contents; }
    .rr-field { display: flex; flex-direction: column; gap: 4px; flex: 0 1 170px; min-width: 140px; margin: 0; font-size: 12px; font-weight: 600; color: #6f8487; }
    .rr-field .form-select { height: 38px; font-size: 13px; }
  `,
})
export class RatingRangePicker {
  readonly range = input.required<RatingRange>();
  readonly changed = output<RatingRange>();

  protected readonly months = RANGE_MONTHS;
  protected readonly label = ratingMonthLabel;

  protected pick(which: 'from' | 'to', month: string): void {
    const next = fixRange({ ...this.range(), [which]: month }, which);
    if (next.from !== this.range().from || next.to !== this.range().to) this.changed.emit(next);
  }
}
