import { Component, computed, inject, input } from '@angular/core';
import { DatesPipe } from '../date-text';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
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
  /** 2026-12-30: the line under the value is a warning (red). */
  warn?: boolean;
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
  map?: { coords: string; url: string; title?: string | null } | null;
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
  /** 2026-12-11 (the user, approved design): a chip in the card's head (the stage's own result). */
  badge?: { label: string; tone?: CaseTone } | null;
  /**
   * 2026-12-11 (the user: "include Lat long in maps ... the map for DA and SA separately"): the stage's own map under its facts,
   * its latitude and longitude on the map, and how far it is from the other stage's point. A page whose cards carry their own
   * maps has no separate Location card.
   */
  place?: CasePlace | null;
  /** 2026-12-11: the line in place of the map when the stage's location was not recorded. */
  noPlace?: string | null;
}

/** A stage's point on the map (2026-12-11). */
export interface CasePlace {
  title: string;
  lat: number;
  lng: number;
  url: string;
  distance?: string | null;
}

/** The place of a point given as two loose values, or null when either is missing or not a number (2026-12-11). */
export function placeOf(title: string, lat: unknown, lng: unknown, distance?: string | null): CasePlace | null {
  const a = Number(String(lat ?? '').trim());
  const b = Number(String(lng ?? '').trim());
  if (!String(lat ?? '').trim() || !String(lng ?? '').trim() || !Number.isFinite(a) || !Number.isFinite(b)) return null;
  return { title, lat: a, lng: b, url: mapLink(a, b), distance: distance ?? null };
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

/** A level name at the end of a title ("Sample Unit · Gold"): shown as the level badge. */
const LEVEL_TAIL = /^(.*\S)\s+·\s+(bronze|silver|gold|zed-?x|platinum|diamond)$/i;

/** The title split into the unit and its level (empty when the title does not end with a level). */
export function titleParts(title: string): { name: string; level: string } {
  const m = LEVEL_TAIL.exec(title ?? '');
  return m ? { name: m[1], level: m[2] } : { name: title ?? '', level: '' };
}

/**
 * 2026-12-06 (the approved details-page design): the header facts strip: the case's people and its key date, so they show on
 * every tab. The cells of the given keys in that order (the first four with a value); by default the cells with a login ID
 * (agency, assessors, consultants) and then the completed / submitted date.
 */
export function headFacts(cards: CaseCard[], keys?: string[]): CaseCell[] {
  const cells = cards.flatMap((c) => c.cells).filter((c) => (c.value ?? '').trim() && !c.chip);
  const picked = keys
    ? keys.map((k) => cells.find((c) => c.key === k)).filter((c): c is CaseCell => !!c)
    : [...cells.filter((c) => c.personId), ...['completed', 'submitted'].map((k) => cells.find((c) => c.key === k)).filter((c): c is CaseCell => !!c)];
  return picked.slice(0, 4).map((c) => ({ label: c.label, value: c.value, sub: c.sub, key: c.key }));
}

/**
 * The header card: the breadcrumb, the unit as the title with its level badge and the result beside it, a line under it with
 * the ZED ID and the mode, the page's buttons (projected) on the right. 2026-12-06 (the approved design): under a line the
 * facts strip (the case's people and key date); a page that gives no facts keeps the slim status line (the stage then shows
 * as the overview's timeline).
 */
@Component({
  selector: 'zed-case-header',
  imports: [RouterLink, TextPipe, DatesPipe],
  host: { class: 'd-block zc-head' },
  template: `
    <div class="zc-head-top">
      <div class="zc-head-text">
        <nav class="zc-crumb" [attr.aria-label]="'Breadcrumb' | t: 'common.pageHead.crumbsAria'">
          @for (c of crumbs(); track $index; let last = $last) {
            @if (c.link && !last) { <a [routerLink]="c.link" [fragment]="c.fragment">{{ c.label }}</a> } @else { <span [attr.aria-current]="last ? 'page' : null">{{ c.label }}</span> }
            @if (!last) { <span class="zc-sep" aria-hidden="true">›</span> }
          }
          <!-- 2026-12-11 (the user, approved design): the level badge beside the ZED ID of the breadcrumb. -->
          @if (parts().level; as lv) { <span class="zc-lvl" [attr.data-level]="lv.toLowerCase()">{{ lv }}</span> }
        </nav>
        <!-- 2026-12-11 (the user, approved design): the mode in the level's old place beside the unit name, then the result. -->
        <h2 class="zc-title">
          <span>{{ parts().name }}</span>
          @for (c of modeChips(); track $index) { <span [class]="'zc-chip zc-mode ' + (c.tone || 'plain')" [attr.data-chip]="c.key || null">{{ c.label }}</span> }
          @for (c of resultChips(); track $index) { <span [class]="'zc-res ' + (c.tone || 'plain')" [attr.data-chip]="c.key || null">{{ c.label }}</span> }
        </h2>
        @if (subChips().length) {
          <div class="zc-chips">
            @for (c of subChips(); track $index) { <span [class]="'zc-chip ' + (c.tone || 'plain')" [attr.data-chip]="c.key || null">{{ c.label }}</span> }
          </div>
        }
      </div>
      <div class="zc-actions"><ng-content /></div>
    </div>
    @if (facts().length) {
      <dl class="zc-facts" [style.--zc-n]="facts().length">
        @for (f of facts(); track $index) {
          <div class="zc-fact" [attr.data-fact]="f.key || null">
            <dt>{{ f.label }}</dt>
            <dd>{{ f.value | dates }}@if (f.sub && f.sub !== f.value) {&ngsp;<em>{{ f.sub | dates }}</em>}</dd>
          </div>
        }
      </dl>
    } @else if (steps().length) {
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
  /** 2026-12-06: the facts strip under the title (headFacts); none = the status line. */
  readonly facts = input<CaseCell[]>([]);
  protected readonly name = computed(() => this.label() || t('common.stepTracker.aria', 'Progress'));
  protected readonly parts = computed(() => titleParts(this.title()));
  /**
   * The mode and the result beside the title; the other chips on the line under it. 2026-12-11 (the user, approved design):
   * no ZED ID chip when the breadcrumb already ends with it.
   */
  protected readonly resultChips = computed(() => this.chips().filter((c) => c.key === 'result'));
  protected readonly modeChips = computed(() => this.chips().filter((c) => c.key === 'mode'));
  protected readonly subChips = computed(() => {
    const inCrumbs = new Set(this.crumbs().map((c) => c.label));
    return this.chips().filter((c) => c.key !== 'result' && c.key !== 'mode' && !(c.key === 'zed-id' && inCrumbs.has(c.label)));
  });
  protected state(i: number): 'done' | 'now' | 'next' {
    return stepState(i, this.current());
  }
  protected brief(note: string | null | undefined): string {
    return briefDate(note);
  }
}

/** One row of the fact table: two label / value pairs, or one wide pair across the row. */
export interface FactRow {
  cells: CaseCell[];
  wide: boolean;
}

/** A point on the location card: its label, coordinates and map link. */
export interface MapPoint {
  label: string;
  lat: number;
  lng: number;
  coords: string;
  url: string;
}

/** The latitude and longitude of a Google map link (mapLink), or null. */
export function pointOf(url: string | null | undefined): { lat: number; lng: number } | null {
  const m = /[?&]q=(-?\d+(?:\.\d+)?),(-?\d+(?:\.\d+)?)/.exec(url ?? '');
  return m ? { lat: Number(m[1]), lng: Number(m[2]) } : null;
}

/** The distance between two points in metres (haversine). */
export function distanceM(a: { lat: number; lng: number }, b: { lat: number; lng: number }): number {
  const r = 6371000;
  const rad = (x: number) => (x * Math.PI) / 180;
  const dLat = rad(b.lat - a.lat);
  const dLng = rad(b.lng - a.lng);
  const h = Math.sin(dLat / 2) ** 2 + Math.cos(rad(a.lat)) * Math.cos(rad(b.lat)) * Math.sin(dLng / 2) ** 2;
  return 2 * r * Math.asin(Math.min(1, Math.sqrt(h)));
}

/** "120 m" or "2.4 km". */
export function distanceText(m: number): string {
  return m < 1000 ? `${Math.round(m)} m` : `${(m / 1000).toFixed(m < 10000 ? 1 : 0)} km`;
}

/**
 * 2026-12-06 (the approved design, "the old overview section is looking much better"): the cards' cells as the old record
 * table, two label / value pairs to a row (a wide cell, the address, takes its own row), the rows without a value left out.
 * A cell whose value is only its map's coordinates moves to the location card.
 */
export function factRows(cells: CaseCell[]): FactRow[] {
  const onlyCoords = (c: CaseCell) => !!c.map && /^\s*-?[\d.]+\s*,\s*-?[\d.]+\s*$/.test(c.value ?? '');
  const shown = cells.filter((c) => (c.samePan || c.chip || c.link || (c.value ?? '').trim()) && !onlyCoords(c));
  const rows: FactRow[] = [];
  let pair: CaseCell[] = [];
  const flush = () => {
    if (pair.length) rows.push({ cells: pair, wide: false });
    pair = [];
  };
  for (const c of shown) {
    if (c.wide) {
      flush();
      rows.push({ cells: [c], wide: true });
    } else {
      pair.push(c);
      if (pair.length === 2) flush();
    }
  }
  flush();
  return rows;
}

/** 2026-12-06 (the user, Attendance): minutes as "8 h 22 m" ("45 m" under an hour). */
export function hoursText(minutes: number): string {
  const m = Math.max(0, Math.round(minutes || 0));
  return m >= 60
    ? t('staff.caseOverview.hours.hoursMinutes', '{hours} h {minutes} m', { hours: (m - (m % 60)) / 60, minutes: m % 60 })
    : t('staff.caseOverview.hours.minutes', '{minutes} m', { minutes: m });
}

/** The points of the cards' map cells that have coordinates. */
export function mapPoints(cards: CaseCard[]): MapPoint[] {
  return cards.flatMap((c) => c.cells).flatMap((c) => {
    const p = pointOf(c.map?.url);
    return p && c.map ? [{ label: c.map.title || c.label, ...p, coords: c.map.coords || `${p.lat}, ${p.lng}`, url: c.map.url }] : [];
  });
}

/**
 * The overview (2026-12-06, the approved design): on the left the fact table of each card (the unit, the assessment) and the
 * location card with the map; on the right the timeline of the case's stages with their dates. A page that gives no steps
 * has the fact tables across the width.
 */
@Component({
  selector: 'zed-case-summary',
  imports: [SamePanCount, TextPipe, PersonLink, DatesPipe],
  host: { class: 'zc-summary' },
  // 2026-12-16 (the user: separate maps for separate milestones): a map per point, two to a row, the unit's first. Here, not in
  // the global _case-overview.scss, to keep the portals' start-up bundle under its 1 MB budget.
  styles: `
    .zc-maps { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 14px; padding: 14px; }
    .zc-maps-one { grid-template-columns: minmax(0, 1fr); }
    .zc-mapcell { min-width: 0; border: 1px solid #dde7e8; border-radius: 10px; overflow: hidden; background: #fff; }
    .zc-mapcell-head { min-height: 46px; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 6px 10px; padding: 10px 14px; border-bottom: 1px solid #e6eded; }
    .zc-mapcell-title { font-size: 14px; font-weight: 700; color: var(--zt-ink); overflow-wrap: anywhere; }
    .zc-mapcell .zc-geo { border-top: 1px solid #e6eded; }
    @media (max-width: 767.98px) { .zc-maps { grid-template-columns: minmax(0, 1fr); padding: 10px; } }
  `,
  template: `
    <div class="zc-ov" [class.zc-ov-one]="!steps().length">
      <div class="zc-ov-main">
        @for (card of tables(); track card.key ?? $index) {
          <section class="zc-card" [attr.aria-label]="card.title" [attr.data-card]="card.key || null">
            <div class="zc-card-head" [attr.data-tone]="card.icon === 'unit' ? null : 'blue'">
              <span class="zc-ico" aria-hidden="true">
                @if (card.icon === 'unit') {
                  <svg viewBox="0 0 24 24"><path d="M3 21h18M5 21V8l7-4 7 4v13M9 21v-6h6v6M9 11h.01M15 11h.01" /></svg>
                } @else {
                  <svg viewBox="0 0 24 24"><path d="M9 4h6v3H9zM7 5.5H5V21h14V5.5h-2M8.5 13.5l2.5 2.5 4.5-5" /></svg>
                }
              </span>
              <h3 class="zc-card-title">{{ card.title }}</h3>
              @if (card.badge; as b) { <span [class]="'zc-res zc-card-badge ' + (b.tone || 'plain')" data-badge>{{ b.label }}</span> }
            </div>
            <table class="zc-kv">
              <tbody>
                @for (row of card.rows; track $index) {
                  <tr>
                    @for (c of row.cells; track $index) {
                      <th scope="row">{{ c.label }}</th>
                      <td [attr.colspan]="row.wide ? 3 : null" [class.zc-kv-wide]="row.wide" [attr.data-cell]="c.key || null">
                        @if (c.samePan) {
                          <zed-same-pan-count [zedId]="c.samePan" variant="chip" />
                        } @else if (c.personId && c.value) {
                          @if (c.sub && c.sub !== c.value) { <span class="zc-id">{{ c.sub }}</span> }<zed-person-link [id]="c.personId" [name]="c.value" />
                        } @else if (c.chip) {
                          <span [class]="'zc-res ' + c.chip">{{ c.value || '—' }}</span>
                        } @else {
                          <span [class.zc-strong]="c.strong">{{ c.value | dates }}</span>
                          @if (c.sub) {&ngsp;<small class="zc-sub" [class.zc-warn]="c.warn">{{ c.sub }}</small> }
                        }
                        @if (c.link; as ln) { <a class="btn btn-primary btn-sm zc-btn" [href]="ln.url" target="_blank" rel="noopener noreferrer">{{ ln.label }}</a> }
                      </td>
                    }
                    @if (!row.wide && row.cells.length === 1) { <th class="zc-kv-empty" aria-hidden="true"></th><td class="zc-kv-empty"></td> }
                  </tr>
                }
              </tbody>
            </table>
            @if (card.place; as pl) {
              <div class="zc-place" data-place>
                <div class="zc-place-head"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0z" /><circle cx="12" cy="10" r="3" /></svg>{{ pl.title }}</div>
                <div class="zc-map-wrap">
                  @if (card.frame; as fr) { <iframe class="zc-map-frame" [src]="fr" [title]="pl.title" loading="lazy" referrerpolicy="no-referrer"></iframe> }
                  <div class="zc-ll" data-latlng><b>{{ 'Latitude, longitude' | t: 'staff.caseOverview.location.latLngLabel' }}</b><span>{{ pl.lat }}, {{ pl.lng }}</span></div>
                  <a class="zc-map-open" [href]="pl.url" target="_blank" rel="noopener">{{ 'Open in Google Maps' | t: 'staff.caseOverview.location.open' }}</a>
                  @if (pl.distance) { <span class="zc-map-dist" data-distance>{{ '{distance} from the unit location' | t: 'staff.caseOverview.location.fromUnit' : { distance: pl.distance } }}</span> }
                </div>
              </div>
            } @else if (card.noPlace) {
              <div class="zc-place-none" data-place-none>{{ card.noPlace }}</div>
            }
          </section>
        }
        @if (points().length && !ownMaps()) {
          <section class="zc-card zc-loc" [attr.aria-label]="'Location' | t: 'staff.caseOverview.location.title'" data-card="location">
            <div class="zc-card-head" data-tone="amber">
              <span class="zc-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M21 10c0 7-9 13-9 13s-9-6-9-13a9 9 0 0 1 18 0z" /><circle cx="12" cy="10" r="3" /></svg></span>
              <h3 class="zc-card-title">{{ 'Location' | t: 'staff.caseOverview.location.title' }}</h3>
            </div>
            <!-- 2026-12-16 (the user: "Please show separate maps for separate milestones. For the first one will be the certification
                 map"): one map per point, the unit's (ZED certification) location first, each later one with its distance from it. -->
            <div class="zc-maps" [class.zc-maps-one]="points().length === 1">
              @for (p of points(); track $index) {
                <div class="zc-mapcell" data-map-point>
                  <div class="zc-mapcell-head">
                    <span class="zc-mapcell-title">{{ p.label }}</span>
                    @if (fromFirst()[$index]; as d) { <span class="zc-res info" data-from-unit>{{ '{distance} from the unit location' | t: 'staff.caseOverview.location.fromUnit' : { distance: d } }}</span> }
                  </div>
                  <div class="zc-map-wrap">
                    <iframe class="zc-map-frame" [src]="frames()[$index]" [title]="p.label" loading="lazy" referrerpolicy="no-referrer"></iframe>
                    <a class="zc-map-open" [href]="p.url" target="_blank" rel="noopener">{{ 'Open in Google Maps' | t: 'staff.caseOverview.location.open' }}</a>
                  </div>
                  <div class="zc-geo"><div><span>{{ 'Latitude, longitude' | t: 'staff.caseOverview.location.latLngLabel' }}</span><strong>{{ p.coords }}</strong></div></div>
                </div>
              }
            </div>
          </section>
        }
      </div>
      @if (steps().length) {
        <section class="zc-card zc-tl-card" [attr.aria-label]="'Timeline' | t: 'staff.caseOverview.timeline.title'" data-card="timeline">
          <div class="zc-card-head" data-tone="purple">
            <span class="zc-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></svg></span>
            <h3 class="zc-card-title">{{ 'Timeline' | t: 'staff.caseOverview.timeline.title' }}</h3>
          </div>
          <ol class="zc-tl">
            @for (s of steps(); track $index; let i = $index) {
              @let st = state(i);
              <li [class]="'zc-tl-' + st" [attr.aria-current]="st === 'now' ? 'step' : null">
                <span class="zc-tl-dot" aria-hidden="true"></span>
                <div class="zc-tl-t">{{ s.label }}</div>
                <div class="zc-tl-w">{{ s.note || (st === 'next' ? ('Not yet' | t: 'staff.caseOverview.notYet') : '') }}</div>
              </li>
            }
          </ol>
        </section>
      }
    </div>
  `,
})
export class CaseSummary {
  private readonly sanitizer = inject(DomSanitizer);
  readonly cards = input.required<CaseCard[]>();
  /** 2026-12-06: the case's stages for the timeline (the header's status steps) and the 0-based current one. */
  readonly steps = input<TrackerStep[]>([]);
  readonly current = input(0);
  protected readonly tables = computed(() => this.cards()
    .map((c) => ({ ...c, rows: factRows(c.cells), frame: c.place ? this.embed(c.place.lat, c.place.lng) : null }))
    .filter((c) => c.rows.length));
  /** 2026-12-11: the cards carry their own maps (no separate Location card). */
  protected readonly ownMaps = computed(() => this.cards().some((c) => c.place !== undefined || c.noPlace));
  protected readonly points = computed(() => mapPoints(this.cards()));
  /** 2026-12-16: each point's own embedded map. */
  protected readonly frames = computed<SafeResourceUrl[]>(() => this.points().map((p) => this.embed(p.lat, p.lng)));
  /** 2026-12-16: how far each later point is from the first (the unit's location); '' for the first. */
  protected readonly fromFirst = computed(() => {
    const [first] = this.points();
    return this.points().map((p, i) => (i && first ? distanceText(distanceM(first, p)) : ''));
  });
  /** The embedded Google map of a point (numbers only in the address). */
  private embed(lat: number, lng: number): SafeResourceUrl {
    return this.sanitizer.bypassSecurityTrustResourceUrl(`https://maps.google.com/maps?q=${lat},${lng}&z=16&output=embed`);
  }
  protected state(i: number): 'done' | 'now' | 'next' {
    return stepState(i, this.current());
  }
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
