import { Component, computed, input, model } from '@angular/core';
import { formatDate } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';

/** How long a block lasts (the server's BlockPeriod keys). */
export type BlockPeriodKey = '7d' | '15d' | '1m' | '3m' | '6m' | '1y' | 'date' | 'lifetime';

/** The block pop-up's choice: the period and, for "Until a date", the chosen yyyy-MM-dd. */
export interface BlockChoice {
  period: BlockPeriodKey;
  /** "Until a date" only: the yyyy-MM-dd the login works again. */
  date?: string | null;
}

/** What the block APIs take: <code>{ period, until }</code> (until only for "Until a date"). */
export interface BlockPeriodRequest {
  period: BlockPeriodKey;
  until: string | null;
}

export const BLOCK_PERIODS: readonly BlockPeriodKey[] = ['7d', '15d', '1m', '3m', '6m', '1y', 'date', 'lifetime'];

/** The furthest "Until a date" may be (as the server). */
const MAX_YEARS = 10;

function startOfDay(d: Date): Date {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate());
}

/** As .NET's AddMonths: the same day, or the month's last day when it has fewer (31 Jan + 1 month = 28/29 Feb). */
function addMonths(d: Date, months: number): Date {
  const target = new Date(d.getFullYear(), d.getMonth() + months, 1);
  const last = new Date(target.getFullYear(), target.getMonth() + 1, 0).getDate();
  return new Date(target.getFullYear(), target.getMonth(), Math.min(d.getDate(), last));
}

function isoDay(d: Date): string {
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

function parseDay(value: string | null | undefined): Date | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(value ?? '');
  if (!m) return null;
  const d = new Date(+m[1], +m[2] - 1, +m[3]);
  return isNaN(d.getTime()) ? null : d;
}

/** The day the login works again (the server's BlockedUntil), or null for a lifetime block or an incomplete choice. */
export function blockEnd(choice: BlockChoice | null | undefined, today: Date = new Date()): Date | null {
  if (!choice) return null;
  const day = startOfDay(today);
  switch (choice.period) {
    case '7d': return new Date(day.getFullYear(), day.getMonth(), day.getDate() + 7);
    case '15d': return new Date(day.getFullYear(), day.getMonth(), day.getDate() + 15);
    case '1m': return addMonths(day, 1);
    case '3m': return addMonths(day, 3);
    case '6m': return addMonths(day, 6);
    case '1y': return addMonths(day, 12);
    case 'date': return parseDay(choice.date);
    default: return null;
  }
}

/** The earliest and latest "Until a date" (tomorrow … 10 years), as yyyy-MM-dd for the date field. */
export function blockDateBounds(today: Date = new Date()): { min: string; max: string } {
  const day = startOfDay(today);
  return { min: isoDay(new Date(day.getFullYear(), day.getMonth(), day.getDate() + 1)), max: isoDay(addMonths(day, MAX_YEARS * 12)) };
}

/** Why the choice cannot be sent ("" when it can). */
export function blockChoiceError(choice: BlockChoice | null | undefined, today: Date = new Date()): string {
  if (!choice) return t('staff.blockDuration.error.required', 'Please choose how long the login is blocked.');
  if (choice.period !== 'date') return '';
  const d = parseDay(choice.date);
  if (!d) return t('staff.blockDuration.error.date', 'Please choose the date until which the login is blocked.');
  const { min, max } = blockDateBounds(today);
  if (isoDay(d) < min) return t('staff.blockDuration.error.past', 'Please choose a date after today.');
  if (isoDay(d) > max) return t('staff.blockDuration.error.far', 'Please choose a date within {years} years.', { years: MAX_YEARS });
  return '';
}

/** The API body of a choice. */
export function blockRequest(choice: BlockChoice | null | undefined): BlockPeriodRequest {
  if (!choice) return { period: 'lifetime', until: null };
  return { period: choice.period, until: choice.period === 'date' ? choice.date ?? null : null };
}

/** The end day (yyyy-MM-dd) a block request gives, for showing it before the list reloads; null = permanently. */
export function blockUntilOf(req: BlockPeriodRequest | null | undefined, today: Date = new Date()): string | null {
  const end = req ? blockEnd({ period: req.period, date: req.until }, today) : null;
  return end ? formatDate(end, 'yyyy-MM-dd', 'en-US') : null;
}

/** "17 Dec 2026". */
export function blockDay(value: Date | string): string {
  const d = typeof value === 'string' ? parseDay(value) ?? new Date(value) : value;
  return formatDate(d, 'dd MMM yyyy', 'en-US');
}

/** 2026-12-21: a sector whose new cases a single-sector Master Admin stopped for an agency (the agencies lists' SectorStops). */
export interface SectorStop {
  sector: string;
  since: string | null;
  /** The day new cases of the sector come again; null = until resumed. */
  until: string | null;
  reason: string | null;
}

/** "Services stopped until 17 Dec 2026" / "Services stopped". */
export function sectorStopLabel(s: SectorStop): string {
  return s.until ? t('staff.sectorStop.until', '{sector} stopped until {date}', { sector: s.sector, date: blockDay(s.until) })
    : t('staff.sectorStop.lifetime', '{sector} stopped', { sector: s.sector });
}

/** The choice's button text. */
export function blockPeriodLabel(period: BlockPeriodKey): string {
  switch (period) {
    case '7d': return t('staff.blockDuration.option.7d', '7 days');
    case '15d': return t('staff.blockDuration.option.15d', '15 days');
    case '1m': return t('staff.blockDuration.option.1m', '1 month');
    case '3m': return t('staff.blockDuration.option.3m', '3 months');
    case '6m': return t('staff.blockDuration.option.6m', '6 months');
    case '1y': return t('staff.blockDuration.option.1y', '1 year');
    case 'date': return t('staff.blockDuration.option.date', 'Until a date');
    default: return t('staff.blockDuration.option.lifetime', 'Lifetime (permanent)');
  }
}

/**
 * A blocked login's status chip: "Blocked until 17 Dec 2026" (a timed block, from the list's BlockedUntil) or "Blocked
 * permanently" (none: a lifetime block, and every block made before durations existed).
 */
export function blockedLabel(until: string | null | undefined): string {
  return until
    ? t('staff.blockDuration.chip.until', 'Blocked until {date}', { date: blockDay(until) })
    : t('staff.blockDuration.chip.permanent', 'Blocked permanently');
}

/**
 * 2026-12-22 (the user: "not able to see the date of blocking"): "Blocked on 21 Dec 2026 · until 28 Dec 2026" / "Blocked on 21 Dec
 * 2026 · permanently"; without the day it was blocked (none recorded), {@link blockedLabel}.
 */
export function blockedOnLabel(on: string | null | undefined, until: string | null | undefined): string {
  if (!on) return blockedLabel(until);
  return until
    ? t('staff.blockDuration.chip.onUntil', 'Blocked on {on} · until {date}', { on: blockDay(on), date: blockDay(until) })
    : t('staff.blockDuration.chip.onPermanent', 'Blocked on {on} · permanently', { on: blockDay(on) });
}

/** A 'Blocked' history entry's period: "for 3 months, until 10 Mar 2027", "until 10 Mar 2027", "permanently"; "" before durations. */
export function blockPeriodText(period: string | null | undefined, until: string | null | undefined): string {
  if (!period) return '';
  if (period === 'lifetime' || !until) return t('staff.blockDuration.history.permanent', 'permanently');
  const date = blockDay(until);
  return period === 'date'
    ? t('staff.blockDuration.history.until', 'until {date}', { date })
    : t('staff.blockDuration.history.for', 'for {period}, until {date}', { period: blockPeriodLabel(period as BlockPeriodKey), date });
}

let nextId = 0;

/**
 * 2026-12-10 (the user: "Please provide option for duration selection during the block of users, any type of user ... with
 * lifetime block also"): how long a block lasts, in every block pop-up of the staff pages (through the shared confirmation
 * pop-up's <code>duration</code>, and the sub-user form's Active switch): 7 days, 15 days, 1 month, 3 months, 6 months, 1 year,
 * Until a date (a date after today) or Lifetime (permanent), then what it means: "Blocked until 17 Dec 2026: the login is
 * unblocked automatically on that day" or "Blocked permanently: only an unblock by an authorised user brings the login back".
 */
@Component({
  selector: 'zed-block-duration',
  imports: [FormsModule, TextPipe],
  template: `
    <fieldset class="bd" [attr.aria-describedby]="id + '-sum'">
      <legend class="bd-label">{{ label() || ('How long is the login blocked?' | t: 'staff.blockDuration.label') }}<span class="req">*</span></legend>
      <div class="bd-options" role="radiogroup">
        @for (p of periods; track p) {
          <label class="bd-opt" [class.is-on]="choice()?.period === p" [class.is-life]="p === 'lifetime'">
            <input type="radio" [name]="id" [value]="p" [checked]="choice()?.period === p" (change)="pick(p)" />
            <span>{{ periodLabel(p) }}</span>
          </label>
        }
      </div>
      @if (choice()?.period === 'date') {
        <label class="bd-date-label" [for]="id + '-date'">{{ 'Blocked until (the login works again on this day)' | t: 'staff.blockDuration.dateLabel' }}</label>
        <input type="date" class="form-control bd-date" [id]="id + '-date'" [min]="bounds.min" [max]="bounds.max"
               [ngModel]="choice()?.date ?? ''" (ngModelChange)="pickDate($event)" />
      }
      <div class="bd-sum" [id]="id + '-sum'" role="status" [class.is-life]="choice()?.period === 'lifetime'" [class.is-empty]="!summary()">
        @if (summary(); as s) {
          <strong>{{ s.head }}</strong><span>{{ s.note }}</span>
        } @else {
          <span>{{ 'Choose a period to see until when the login stays blocked.' | t: 'staff.blockDuration.summary.none' }}</span>
        }
      </div>
    </fieldset>
  `,
  styles: `
    .bd { border: 0; margin: 4px 0 14px; padding: 0; min-width: 0; }
    .bd-label { float: none; width: auto; display: block; margin: 0 0 8px; padding: 0; font-size: 12.5px; font-weight: 600; color: var(--zt-ink); line-height: 1.4; }
    .bd-label .req { color: #c8473c; font-weight: 700; margin-left: 1px; }
    .bd-options { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 8px; }
    .bd-opt { position: relative; display: flex; align-items: center; justify-content: center; min-height: 38px; margin: 0; padding: 6px 8px;
      border: 1.2px solid #b9cdcf; border-radius: 9px; background: #fff; color: var(--zt-ink); font-size: 12.5px; font-weight: 600; line-height: 1.25;
      text-align: center; text-transform: none; cursor: pointer; overflow-wrap: anywhere; }
    .bd-opt input { position: absolute; opacity: 0; width: 1px; height: 1px; pointer-events: none; }
    .bd-opt:hover { border-color: var(--zt-dark); }
    .bd-opt:focus-within { outline: 2px solid var(--zt-dark); outline-offset: 2px; }
    /* The text colour on the span: the modals' global label colour (.zed-legacy .modal-popup label) outranks .bd-opt. */
    .bd-opt span { color: var(--zt-ink); }
    .bd-opt.is-on { border-color: var(--zt-dark); background: var(--zt-dark); }
    .bd-opt.is-on span { color: #fff; }
    .bd-opt.is-life.is-on { border-color: #b23a30; background: #b23a30; }
    .bd-date-label { display: block; margin: 12px 0 6px; font-size: 12.5px; font-weight: 600; color: var(--zt-ink); text-transform: none; }
    .bd-date { height: 40px; max-width: 240px; border-radius: 9px; border: 1.2px solid #b9cdcf; font-size: 13px; }
    .bd-sum { display: flex; flex-direction: column; gap: 2px; margin-top: 12px; padding: 10px 14px; border-radius: 10px; border: 1px solid #cfe3e5;
      background: var(--zt-tint-2); font-size: 12.5px; line-height: 1.45; color: #3d5559; overflow-wrap: break-word; }
    .bd-sum strong { font-size: 13.5px; color: var(--zt-ink); }
    .bd-sum.is-life { border-color: #f1c9c4; background: #fdf3f2; }
    .bd-sum.is-life strong { color: #a5352b; }
    .bd-sum.is-empty { color: #6f8487; }
    @media (max-width: 575.98px) {
      .bd-options { grid-template-columns: repeat(2, minmax(0, 1fr)); }
      .bd-date { max-width: none; }
    }
  `,
})
export class BlockDuration {
  /** The chosen period (null until chosen). */
  readonly choice = model<BlockChoice | null>(null);
  readonly label = input<string | null>(null);

  protected readonly id = `zed-block-duration-${++nextId}`;
  protected readonly periods = BLOCK_PERIODS;
  protected readonly bounds = blockDateBounds();
  protected readonly periodLabel = blockPeriodLabel;

  /** "Blocked until 17 Dec 2026" + what happens then; or the lifetime warning. */
  protected readonly summary = computed<{ head: string; note: string } | null>(() => {
    const c = this.choice();
    if (!c) return null;
    if (c.period === 'lifetime')
      return {
        head: t('staff.blockDuration.summary.permanent', 'Blocked permanently'),
        note: t('staff.blockDuration.summary.permanentNote', 'Only an unblock by an authorised user brings the login back.'),
      };
    const end = blockEnd(c);
    if (!end || blockChoiceError(c)) return null;
    return {
      head: t('staff.blockDuration.summary.until', 'Blocked until {date}', { date: blockDay(end) }),
      note: t('staff.blockDuration.summary.untilNote', 'The login is unblocked automatically on that day (the user is e-mailed). You can unblock it earlier at any time.'),
    };
  });

  protected pick(period: BlockPeriodKey): void {
    this.choice.set({ period, date: period === 'date' ? this.choice()?.date ?? null : null });
  }

  protected pickDate(value: string): void {
    this.choice.set({ period: 'date', date: value || null });
  }
}
