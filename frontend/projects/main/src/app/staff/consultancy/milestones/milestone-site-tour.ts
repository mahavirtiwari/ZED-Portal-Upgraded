import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe } from '../../../content/page-text';
import { PhotoGeo } from '../../photo-caption';
import type { MilestonePhoto, MilestoneTourSection } from './milestones.api';

/** The milestones whose visit has the site tour (ConsultancySAController.SiteTourMilestones). */
export const SITE_TOUR_MILESTONES = [1, 3] as const;
export type TourMilestone = (typeof SITE_TOUR_MILESTONES)[number];

/** A card: an Admin section (number set) or the photos filed under none ("Other photos"). */
interface TourCard {
  key: string;
  section: MilestoneTourSection | null;
  /** The card's photos per milestone. */
  photos: Record<TourMilestone, MilestonePhoto[]>;
}

/** met: at least the minimum; short: some, fewer than the minimum; none: no photo. */
type TourState = 'met' | 'short' | 'none';

/**
 * 2026-12-01 (approved): the Site tour tab of the handholding milestone page. One card per Admin site tour section (Admin →
 * Site Tour Sections, the unit's) in the Admin's order, each with its own Milestone 1 / Milestone 3 switch (milestones 1 and 3
 * have the tour, each with its own photos), the photos of the milestone chosen against the section's minimum. Photos filed under no section come last. 2026-12-15 (the
 * user: "why you are opening side panel. it is not required"): no View details panel.
 */
@Component({
  selector: 'zed-milestone-site-tour',
  imports: [NgTemplateOutlet, TextPipe, PhotoGeo],
  template: `
    <!-- 2026-12-14 (the user, approved): the sections in a left panel; the chosen section on the right with a Milestone 1 /
         Milestone 3 / Compare switch. Compare puts the same photo of each milestone side by side (before and after); one milestone
         shows its photos as tiles. 2026-12-15 (the user chose option B): no summary row and no M1 / M3 counts in the panel; a dot
         per section instead, green when the milestone shown has its minimum, amber when short. -->
    <div class="st-layout" [class.st-one]="cards().length <= 1">
      @if (cards().length > 1) {
        <nav class="st-nav" [attr.aria-label]="'Site tour sections' | t: 'staff.milestoneSiteTour.nav.aria'">
          <div class="st-nav-h">{{ 'Section' | t: 'staff.milestoneSiteTour.nav.section' }}</div>
          @for (c of cards(); track c.key) {
            <button type="button" class="st-si mst-si" [class.on]="cur()?.key === c.key" [attr.aria-current]="cur()?.key === c.key ? 'true' : null"
                    [attr.data-tour-chip]="c.key" (click)="only.set(c.key)">
              <em>{{ c.section?.number ?? '·' }}</em><span class="st-nm">{{ c.section?.title ?? ('Other photos' | t: 'staff.milestoneSiteTour.other.title') }}</span>
              @if (c.section; as sc) {
                @let n = navMilestone();
                <i class="mst-dot" [class.met]="state(c, n) === 'met'" [attr.data-tour-dot]="state(c, n) === 'met' ? 'met' : 'short'"
                   [title]="'{count} of min {min}' | t: 'staff.milestoneSiteTour.count' : { count: c.photos[n].length, min: sc.min }"></i>
              } @else { <i></i> }
            </button>
          }
        </nav>
      }
      <div class="st-main">
        @if (cur(); as c) {
          @let v = viewOf(c);
          @let st = v === 'compare' ? 'met' : state(c, v);
          <section class="st-sec" [attr.data-section]="c.key">
            <h6 class="st-head">
              <span class="st-num">{{ c.section?.number ?? '·' }}</span>
              <span class="st-title">{{ c.section?.title ?? ('Other photos' | t: 'staff.milestoneSiteTour.other.title') }}
                <small class="mst-hint">@if (c.section; as s) { @if (s.hint) { {{ s.hint }} · }{{ '{min} – {max} photos' | t: 'staff.milestoneSiteTour.range' : { min: s.min, max: s.max } }} } @else { {{ 'Photos not filed under a section' | t: 'staff.milestoneSiteTour.other.hint' }} }</small>
              </span>
              <span class="mst-seg" role="group" [attr.aria-label]="'Milestone' | t: 'staff.milestoneSiteTour.switchAria'">
                @for (n of milestones; track n) {
                  <button type="button" [class.on]="v === n" [attr.aria-pressed]="v === n" [attr.data-tour-view]="n" (click)="picked.set(n)">
                    {{ 'Milestone {n}' | t: 'staff.milestoneSiteTour.milestone' : { n } }} ·
                    @if (n === 3 && !hasM3()) { {{ 'not yet' | t: 'staff.milestoneSiteTour.notYet' }} } @else { {{ c.photos[n].length }} }
                  </button>
                }
                @if (canCompare(c)) {
                  <button type="button" [class.on]="v === 'compare'" [attr.aria-pressed]="v === 'compare'" data-tour-view="compare" (click)="picked.set('compare')">{{ 'Compare' | t: 'staff.milestoneSiteTour.compare' }}</button>
                }
              </span>
              @if (c.section && v !== 'compare') {
                <span class="st-count" [class.short]="st !== 'met'">{{ '{count} of min {min}' | t: 'staff.milestoneSiteTour.count' : { count: c.photos[v].length, min: c.section.min } }}</span>
              }
            </h6>
            @if (v === 'compare') {
              <div class="mst-cmp" data-tour-compare>
                <span></span>
                @for (n of milestones; track n) { <span class="mst-ch">{{ 'Milestone {n}' | t: 'staff.milestoneSiteTour.milestone' : { n } }}</span> }
                @for (row of compareRows(c); track $index; let i = $index) {
                  <span class="mst-ch">{{ 'Photo {n}' | t: 'staff.milestoneSiteTour.photoNo' : { n: i + 1 } }}</span>
                  @for (p of row; track $index; let j = $index) {
                    @if (p) {
                      <ng-container [ngTemplateOutlet]="tile" [ngTemplateOutletContext]="{ $implicit: p, i, c }" />
                    } @else {
                      <div class="mst-miss" data-tour-missing>{{ 'Not taken at milestone {n}' | t: 'staff.milestoneSiteTour.cmp.notTaken' : { n: milestones[j] } }}</div>
                    }
                  }
                }
              </div>
            } @else if (c.photos[v].length) {
              <div class="st-grid">
                @for (p of c.photos[v]; track $index; let i = $index) {
                  <ng-container [ngTemplateOutlet]="tile" [ngTemplateOutletContext]="{ $implicit: p, i, c }" />
                }
              </div>
            } @else if (c.section) {
              <p class="st-empty">{{ 'No photo taken at milestone {n} for this section.' | t: 'staff.milestoneSiteTour.emptyAt' : { n: v } }}</p>
            }
          </section>
        }
      </div>
    </div>

    <ng-template #tile let-p let-i="i" let-c="c">
      <div class="st-tile" data-tour-photo>
        <div class="st-ph">
          @if (p.url) {
            <button type="button" class="st-open" (click)="openImage.emit(p.url)"><img [src]="p.url" [alt]="p.name ?? ('Site tour photo' | t: 'staff.milestoneSiteTour.photoAlt')" /></button>
          } @else {
            <span class="st-open mst-missing">{{ 'Photo not available' | t: 'staff.milestoneSiteTour.noFile' }}</span>
          }
          <span class="st-tag">{{ 'Photo {n}' | t: 'staff.milestoneSiteTour.photoNo' : { n: i + 1 } }}</span>
          <zed-photo-geo [taken]="p.takenAt || p.createdDate" [lat]="p.latitude" [lng]="p.longitude" [unit]="unit()" />
        </div>
        <div class="st-cap">
          <span class="st-k">{{ 'Consultant remark' | t: 'staff.milestoneSiteTour.remark' }}</span>
          @let r = remark(p, c.section);
          @if (r) { <span class="st-r">{{ r }}</span> } @else { <span class="st-none">{{ 'No remark' | t: 'staff.milestoneSiteTour.noRemark' }}</span> }
        </div>
      </div>
    </ng-template>

  `,
  styles: `
    .mst-seg { display: inline-flex; flex-wrap: wrap; border: 1px solid var(--zt-dark); border-radius: 8px; overflow: hidden; }
    .mst-seg button { border: 0; background: #fff; color: var(--zt-dark); font-size: 12px; font-weight: 600; padding: 5px 12px; }
    .mst-seg button + button { border-left: 1px solid var(--zt-dark); }
    .mst-seg button.on { background: var(--zt-dark); color: #fff; }
    .met { background: #dff3e4; color: #1e6b34; }
    .short { background: #fdf0d5; color: #8a5a00; }
    .none { background: #fde4e1; color: #a3271b; }
    .mst-hint { display: block; font-size: 12px; font-weight: 400; opacity: 0.85; margin-top: 2px; }
    .mst-seg { flex: none; }
    .mst-seg { border-color: #fff; }
    .mst-seg button + button { border-left-color: #fff; }
    .mst-seg button { background: transparent; color: #fff; }
    .mst-seg button.on { background: #fff; color: var(--zt-dark); }
    .mst-missing { display: grid; place-items: center; font-size: 11px; color: #5c7072; text-align: center; }
    .st-si.mst-si { grid-template-columns: 26px minmax(0, 1fr) auto; }
    .mst-dot { width: 9px; height: 9px; border-radius: 50%; margin-top: 6px; background: #d99a00; }
    .mst-dot.met { background: #2e8b57; }
    .st-si.on .mst-dot.met { background: #8fe0b0; }
    .mst-cmp { display: grid; grid-template-columns: 70px repeat(2, minmax(0, 1fr)); gap: 12px 14px; padding: 16px 18px; align-items: start; }
    .mst-ch { font-size: 12px; font-weight: 700; color: #4d6467; }
    .mst-miss { aspect-ratio: 4 / 3; display: grid; place-items: center; padding: 8px; border: 1px dashed #b5c6c7; border-radius: 10px; color: #5c7072; font-size: 12px; text-align: center; }
    @media (max-width: 700px) { .mst-cmp { grid-template-columns: minmax(0, 1fr); } }
  `,
})
export class MilestoneSiteTour {
  readonly sections = input.required<readonly MilestoneTourSection[]>();
  readonly photos = input.required<readonly MilestonePhoto[]>();
  readonly zedId = input('');
  /** The page's milestone: the cards start on milestone 3 once the unit is there, else on milestone 1. */
  readonly milestone = input(1);
  /** The unit's point: each photo says how far from it it was taken. */
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  /** The section shown (its key); the first when none is picked. */
  protected readonly only = signal<string | null>(null);
  protected readonly cur = computed(() => this.cards().find((c) => c.key === this.only()) ?? this.cards()[0] ?? null);
  /** A photo's address, to show it large. */
  readonly openImage = output<string>();

  protected readonly milestones = SITE_TOUR_MILESTONES;
  /** The view picked (a milestone or Compare); it stays as the sections change, where the section has it. */
  protected readonly picked = signal<TourMilestone | 'compare' | null>(null);

  private readonly start = computed<TourMilestone>(() => (this.milestone() >= 3 ? 3 : 1));

  protected readonly hasM3 = computed(() => this.photos().some((p) => p.ncCount === 3));

  protected readonly cards = computed<TourCard[]>(() => {
    const byId = new Map(this.photos().filter((p) => p.id != null).map((p) => [p.id as number, p]));
    const used = new Set<MilestonePhoto>();
    const split = (list: MilestonePhoto[]): Record<TourMilestone, MilestonePhoto[]> => ({
      1: list.filter((p) => p.ncCount === 1),
      3: list.filter((p) => p.ncCount === 3),
    });
    const cards: TourCard[] = this.sections().map((s) => {
      const list = s.photoIds.flatMap((id) => {
        const p = byId.get(id);
        if (!p || used.has(p)) return [];
        used.add(p);
        return [p];
      });
      return { key: s.id, section: s, photos: split(list) };
    });
    const other = split(this.photos().filter((p) => !used.has(p)));
    if (other[1].length || other[3].length) cards.push({ key: '__other', section: null, photos: other });
    return cards;
  });


  /** Compare needs photos at both milestones. */
  protected canCompare(c: TourCard): boolean {
    return SITE_TOUR_MILESTONES.every((m) => c.photos[m].length > 0);
  }

  /** The picked view where the section has it; else Compare when it can, else the page's milestone. */
  protected viewOf(c: TourCard): TourMilestone | 'compare' {
    const p = this.picked();
    if (p === 'compare') return this.canCompare(c) ? 'compare' : this.start();
    if (p !== null) return p;
    return this.canCompare(c) ? 'compare' : this.start();
  }

  /** Compare: photo n of each milestone side by side (null where a milestone has fewer). */
  protected compareRows(c: TourCard): (MilestonePhoto | null)[][] {
    const rows = Math.max(...SITE_TOUR_MILESTONES.map((m) => c.photos[m].length));
    return Array.from({ length: rows }, (_, i) => SITE_TOUR_MILESTONES.map((m) => c.photos[m][i] ?? null));
  }

  /** The milestone the panel's dots show: the one picked, else the page's (Compare shows both; the dots the page's). */
  protected readonly navMilestone = computed<TourMilestone>(() => {
    const p = this.picked();
    return p === 1 || p === 3 ? p : this.start();
  });

  protected state(c: TourCard, m: TourMilestone): TourState {
    const n = c.photos[m].length;
    if (n === 0) return 'none';
    return c.section && n < c.section.min ? 'short' : 'met';
  }

  /** "3. Utilities - DG set" under Utilities shows "DG set"; a photo of no section shows its whole name. */
  protected remark(p: MilestonePhoto, s: MilestoneTourSection | null): string {
    const n = (p.name ?? '').trim();
    if (!s) return n;
    const m = /^\d+\.\s+(.*)$/s.exec(n);
    const rest = m ? m[1] : n;
    if (!rest.toLowerCase().startsWith(s.title.toLowerCase())) return n;
    const after = rest.slice(s.title.length);
    return after.startsWith(' - ') ? after.slice(3).trim() : after.trim();
  }
}
