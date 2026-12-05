import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { t, TextPipe } from '../../content/page-text';
import { Crumb } from '../../msme/shared/page-head';
import { TrackerStep } from '../../msme/shared/step-tracker';
import { SamePanCount } from '../msme-profile/same-pan';
import { PersonLink } from '../linkage/person-link';

/**
 * 2026-12-02 (the user approved the "Assessment overview" redesign: "implement this through out the different modules. Place
 * the status bar in center"): the overview of every case details page (desktop verification, site review, handholding
 * milestones, surveillance) is one header card and two summary cards side by side, the same on every portal.
 * The styles are global (styles/_case-overview.scss, classes zc-*): the pages' 8 kB component style budget is already used.
 */

/** The colour of a chip: as the result chip of the review pages. */
export type CaseTone = 'good' | 'bad' | 'warn' | 'info' | 'plain';

export interface CaseChip {
  label: string;
  tone?: CaseTone;
  /** data-chip, for tests and the Texts audit. */
  key?: string;
}

/** One cell of a summary card: an uppercase label above the value. */
export interface CaseCell {
  label: string;
  value?: string | null;
  /** A muted line under the value (an ID under a name). */
  sub?: string | null;
  /** The value in bold (the level). */
  strong?: boolean;
  /** The value as a chip in this tone (the result). */
  chip?: CaseTone;
  /** The whole row of the card (the address, "Completed"). */
  wide?: boolean;
  /** The units of the same PAN as this ZED ID: a chip that opens the side panel. */
  samePan?: string;
  /** A login ID (agency, assessor, consultant): the value opens the people / organisation linkage panel (Master Admin). */
  personId?: string | null;
  /** Coordinates and their map under the value. */
  map?: { coords: string; url: string } | null;
  /** A button under the value (the meeting link). */
  link?: { label: string; url: string } | null;
  /** data-cell, for tests. */
  key?: string;
}

export interface CaseCard {
  title: string;
  icon: 'unit' | 'assessment';
  cells: CaseCell[];
  key?: string;
}

/** A cell of the grid, or an empty filler that keeps the last row of a run whole (its separators even). */
export interface PlacedCell extends CaseCell {
  filler?: boolean;
  /** A filler that, two to a row (tablet), would stand in a row with no real cell: hidden there. */
  tabletEmpty?: boolean;
}

/**
 * 2026-12-02 (the user: "change the Unit box in one row and assessment in other"): each card takes the full width and its
 * cells sit four to a row (two on a tablet, one on a phone). A run of cells before a wide cell, and the last run, is padded
 * with empty fillers to a whole row of four, so every row is complete and its separators line up (four is a whole number of
 * two-cell rows too; on a phone the fillers are hidden).
 */
export function placeCells(cells: CaseCell[], columns = 4): PlacedCell[] {
  const out: PlacedCell[] = [];
  let run = 0;
  const pad = () => {
    const rest = run % columns;
    if (rest) for (let i = rest; i < columns; i++) out.push({ label: '', filler: true, tabletEmpty: rest <= 2 && i >= 2 });
    run = 0;
  };
  for (const c of cells) {
    if (c.wide) {
      pad();
      out.push({ ...c });
    } else {
      out.push({ ...c });
      run++;
    }
  }
  pad();
  return out;
}

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/**
 * The status line's short date: "18 Nov" in the current year, else "18 Nov 2025". Any other note ("2 of 3", "None raised")
 * is kept; "Completed 18 Nov 2026" becomes "Completed 18 Nov".
 */
export function briefDate(note: string | null | undefined, today = new Date()): string {
  if (!note) return '';
  const year = String(today.getFullYear());
  return note.replace(/\b(\d{1,2}) ([A-Z][a-z]{2})[a-z]* (\d{4})\b/g, (_m, day: string, mon: string, y: string) =>
    MONTHS.includes(mon) && y === year ? `${Number(day)} ${mon}` : `${Number(day)} ${mon} ${y}`);
}

/** The step's state on the status line. */
export function stepState(i: number, current: number): 'done' | 'now' | 'next' {
  return i < current ? 'done' : i === current ? 'now' : 'next';
}

/**
 * The header card: the breadcrumb, the title, small chips under it (ZED ID, mode, status), the page's buttons (projected) on
 * the right, and under a thin line the status bar as one slim line centred in the card: a 16px dot, the step's name and its
 * short date, joined by 18px connectors (done: teal dot with a tick; current: teal ring with its number, name in bold;
 * later: grey ring, muted name). It wraps on narrow screens.
 */
@Component({
  selector: 'zed-case-header',
  imports: [RouterLink, TextPipe],
  host: { class: 'd-block zc-head' },
  template: `
    <div class="zc-head-top">
      <div class="zc-head-text">
        <nav class="zc-crumb" [attr.aria-label]="'Breadcrumb' | t: 'common.pageHead.crumbsAria'">
          @for (c of crumbs(); track $index; let last = $last) {
            @if (c.link && !last) { <a [routerLink]="c.link" [fragment]="c.fragment">{{ c.label }}</a> } @else { <span [attr.aria-current]="last ? 'page' : null">{{ c.label }}</span> }
            @if (!last) { <span class="zc-sep" aria-hidden="true">›</span> }
          }
        </nav>
        <h2 class="zc-title">{{ title() }}</h2>
        @if (chips().length) {
          <div class="zc-chips">
            @for (c of chips(); track $index) { <span class="zc-chip" [class]="'zc-chip ' + (c.tone || 'plain')" [attr.data-chip]="c.key || null">{{ c.label }}</span> }
          </div>
        }
      </div>
      <div class="zc-actions"><ng-content /></div>
    </div>
    @if (steps().length) {
      <div class="zc-status">
        <ol class="zc-steps" [attr.aria-label]="name()">
          @for (s of steps(); track $index; let i = $index) {
            @let st = state(i);
            <li class="zc-step" [class]="'zc-step zc-' + st" [attr.aria-current]="st === 'now' ? 'step' : null">
              <span class="zc-dot" aria-hidden="true">
                @if (st === 'done') { <svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5" /></svg> } @else { {{ i + 1 }} }
              </span>
              <span class="zc-name">{{ s.label }}</span>
              @if (brief(s.note); as note) { <span class="zc-date">{{ note }}</span> }
            </li>
          }
        </ol>
      </div>
    }
  `,
})
export class CaseHeader {
  readonly crumbs = input.required<Crumb[]>();
  readonly title = input.required<string>();
  readonly chips = input<CaseChip[]>([]);
  readonly steps = input<TrackerStep[]>([]);
  /** The 0-based current step (steps before it are done; past the last: all done). */
  readonly current = input(0);
  readonly label = input<string>();
  protected readonly name = computed(() => this.label() || t('common.stepTracker.aria', 'Progress'));
  protected state(i: number): 'done' | 'now' | 'next' {
    return stepState(i, this.current());
  }
  protected brief(note: string | null | undefined): string {
    return briefDate(note);
  }
}

/**
 * The two summary cards, each on its own full-width row (2026-12-02: side by side their heights differed): a head row
 * (teal icon tile and title) and the cells four to a row with a line between the columns and between the rows.
 */
@Component({
  selector: 'zed-case-summary',
  imports: [SamePanCount, TextPipe, PersonLink],
  host: { class: 'zc-summary' },
  template: `
    @for (card of shown(); track card.key ?? $index) {
      <section class="zc-card" [attr.aria-label]="card.title" [attr.data-card]="card.key || null">
        <div class="zc-card-head">
          <span class="zc-ico" aria-hidden="true">
            @if (card.icon === 'unit') {
              <svg viewBox="0 0 24 24"><path d="M3 21h18M5 21V8l7-4 7 4v13M9 21v-6h6v6M9 11h.01M15 11h.01" /></svg>
            } @else {
              <svg viewBox="0 0 24 24"><path d="M9 4h6v3H9zM7 5.5H5V21h14V5.5h-2M8.5 13.5l2.5 2.5 4.5-5" /></svg>
            }
          </span>
          <h3 class="zc-card-title">{{ card.title }}</h3>
        </div>
        <dl class="zc-grid">
          @for (c of card.cells; track $index) {
            @if (c.filler) {
              <div class="zc-cell zc-filler" [class.zc-filler-t]="c.tabletEmpty" aria-hidden="true"></div>
            } @else {
            <div class="zc-cell" [class.zc-wide]="c.wide" [attr.data-cell]="c.key || null">
              <dt>{{ c.label }}</dt>
              <dd>
                @if (c.samePan) {
                  <zed-same-pan-count [zedId]="c.samePan" variant="chip" />
                } @else if (c.personId && c.value) {
                  <span class="zc-val"><zed-person-link [id]="c.personId" [name]="c.value" /></span>
                } @else if (c.chip) {
                  <span class="zc-chip" [class]="'zc-chip ' + c.chip">{{ c.value || '—' }}</span>
                } @else {
                  <span class="zc-val" [class.zc-strong]="c.strong">{{ c.value || '—' }}</span>
                }
                @if (c.sub) {&ngsp;<small class="zc-sub">{{ c.sub }}</small> }
                @if (c.map; as mp) {
                  <span class="zc-map">
                    @if (mp.coords) { <span class="zc-coords">{{ mp.coords }}</span> }
                    @if (mp.url) {
                      <a class="zc-map-link" [href]="mp.url" target="_blank" rel="noopener">
                        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0z" /><circle cx="12" cy="10" r="3" /></svg>{{ 'Open map' | t: 'staff.caseOverview.openMap' }}</a>
                    }
                  </span>
                }
                @if (c.link; as ln) { <a class="btn btn-primary btn-sm zc-btn" [href]="ln.url" target="_blank" rel="noopener noreferrer">{{ ln.label }}</a> }
              </dd>
            </div>
            }
          }
        </dl>
      </section>
    }
  `,
})
export class CaseSummary {
  readonly cards = input.required<CaseCard[]>();
  protected readonly shown = computed(() => this.cards().map((c) => ({ ...c, cells: placeCells(c.cells) })));
}

/** "26.44, 80.32" or '' when neither is given. */
export function coords(lat: unknown, lng: unknown): string {
  const a = String(lat ?? '').trim();
  const b = String(lng ?? '').trim();
  return a || b ? `${a || '—'}, ${b || '—'}` : '';
}

/** A Google map link of the coordinates, or '' when they are not numbers. */
export function mapLink(lat: unknown, lng: unknown): string {
  const a = Number(lat);
  const b = Number(lng);
  return lat && lng && Number.isFinite(a) && Number.isFinite(b) ? `https://www.google.com/maps?q=${a},${b}` : '';
}
