import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe } from '../content/page-text';
import { PhotoGeo } from './photo-caption';

/** A site tour section of the unit (its number in the unit's list), with the ids of the site tour photos filed under it. */
export interface SiteTourGroup {
  id: string;
  number: number;
  title: string;
  min: number;
  max: number;
  photoIds: number[];
}

/** A site tour photo as the staff pages list it. */
export interface SiteTourPhoto {
  id: number | null;
  name?: string | null;
  url?: string | null;
  /** 2026-12-03 (the owner): when and where it was taken, on one line under the photo. */
  createdDate?: string | null;
  takenAt?: string | null;
  latitude?: string | null;
  longitude?: string | null;
}

interface Card<P> {
  key: string;
  number: number | null;
  title: string | null;
  min: number;
  photos: P[];
}

/**
 * 2026-11-30 (the owner, option A): an onsite assessment's site tour, one card per Admin site tour section (Admin → Site Tour
 * Sections, the unit's) in the Admin's order with "N of min M" (green when met, amber when short), then the photos filed under
 * none ("Other photos"). Used by the remote assessment page's onsite review and the Assessment Details page.
 */
@Component({
  selector: 'zed-site-tour-cards',
  imports: [TextPipe, PhotoGeo],
  template: `
    <!-- 2026-12-11 (the user, approved design v3): the sections as a list beside the photos (any number of sections; it scrolls on
         its own and stays in view), a line between them, the numbers in their own column; each section's head filled teal with its
         count; the photos as tiles with where and when they were taken on the picture and the full remark under it. -->
    <div class="st-layout" [class.st-one]="cards().length <= 1">
      @if (cards().length > 1) {
        <nav class="st-nav" [attr.aria-label]="'Site tour sections' | t: 'staff.siteTourCards.bar.aria'">
          <div class="st-nav-h">{{ 'Sections' | t: 'staff.siteTourCards.nav.title' }}</div>
          <button type="button" class="st-si" [class.on]="!only()" [attr.aria-pressed]="!only()" (click)="only.set(null)" data-tour-all>
            <em></em><span class="st-nm">{{ 'All sections' | t: 'staff.siteTourCards.bar.all' }}</span><b>{{ photos().length }}</b>
          </button>
          @for (g of cards(); track g.key) {
            <button type="button" class="st-si" [class.on]="only() === g.key" [attr.aria-pressed]="only() === g.key"
                    [attr.data-tour-chip]="g.key" (click)="only.set(g.key)">
              <em>{{ g.number ?? '·' }}</em><span class="st-nm">{{ g.title ?? ('Other photos' | t: 'staff.siteTourCards.other.title') }}</span>
              <b>{{ g.photos.length }}</b>
            </button>
          }
        </nav>
      }
      <div class="st-main">
        @for (g of shown(); track g.key) {
          <section class="st-sec" [attr.data-tour-section]="g.key">
            <h6 class="st-head">
              <span class="st-num">{{ g.number ?? '·' }}</span>
              <span class="st-title">{{ g.title ?? ('Other photos' | t: 'staff.siteTourCards.other.title') }}</span>
              <!-- 2026-12-16 (the user: "Remove the highlighted part"): no "N of min M" chip on the section head. -->
            </h6>
            @if (g.photos.length) {
              <div class="st-grid">
                @for (pp of g.photos; track $index; let i = $index) {
                  <div class="st-tile" data-tour-photo>
                    <div class="st-ph">
                      @if (pp.url) { <button type="button" class="st-open" (click)="open.emit(pp.url)"><img [src]="pp.url" [alt]="'Site tour photo' | t: 'staff.siteTourCards.photo.alt'" /></button> }
                      <span class="st-tag">{{ 'Photo {n}' | t: 'staff.siteTourCards.photoNo' : { n: i + 1 } }}</span>
                      <zed-photo-geo [taken]="pp.takenAt || pp.createdDate" [received]="pp.createdDate" [lat]="pp.latitude" [lng]="pp.longitude" [unit]="unit()" [place]="place()" />
                    </div>
                    <div class="st-cap">
                      <span class="st-k">{{ byUnit() ? ('Picture name' | t: 'staff.siteTourCards.pictureName') : ('Assessor remark' | t: 'staff.siteTourCards.remark') }}</span>
                      @let r = g.title ? remark(pp.name, g.title) : (pp.name ?? '');
                      @if (r) { <span class="st-r">{{ r }}</span> } @else { <span class="st-none">{{ 'No remark' | t: 'staff.siteTourCards.noRemark' }}</span> }
                    </div>
                  </div>
                }
              </div>
            } @else {
              <p class="st-empty">{{ 'No photo taken for this section.' | t: 'staff.siteTourCards.empty' }}</p>
            }
          </section>
        }
      </div>
    </div>
  `,
})
export class SiteTourCards<P extends SiteTourPhoto = SiteTourPhoto> {
  readonly groups = input.required<readonly SiteTourGroup[]>();
  readonly photos = input.required<readonly P[]>();
  /** The unit address's point: each photo says how far from it it was taken. */
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  /** 2026-12-21: false: the photos say when they were taken only (the applicant's page, which gets no locations). */
  readonly place = input(true);
  /** 2026-12-30 (rule 59): the unit took the tour (a remote assessment): the text under a picture is its name. */
  readonly byUnit = input(false);
  /** A photo's address, to show it large. */
  readonly open = output<string>();

  /** The one section shown (its key), null: all. */
  protected readonly only = signal<string | null>(null);
  protected readonly shown = computed(() => (this.only() ? this.cards().filter((c) => c.key === this.only()) : this.cards()));

  protected readonly cards = computed(() => {
    const byId = new Map(this.photos().filter((p) => p.id != null).map((p) => [p.id as number, p]));
    const used = new Set<P>();
    const cards: Card<P>[] = this.groups().map((s) => ({
      key: s.id,
      number: s.number,
      title: s.title,
      min: s.min,
      photos: s.photoIds.flatMap((id) => {
        const p = byId.get(id);
        if (!p || used.has(p)) return [];
        used.add(p);
        return [p];
      }),
    }));
    const other = this.photos().filter((p) => !used.has(p));
    if (other.length) cards.push({ key: '__other', number: null, title: null, min: 0, photos: other });
    return cards;
  });

  /** "3. Utilities - DG set" under Utilities shows "DG set" (nothing when the photo has no remark). */
  protected remark(name: string | null | undefined, title: string): string {
    const n = (name ?? '').trim();
    const m = /^\d+\.\s+(.*)$/s.exec(n);
    const rest = m ? m[1] : n;
    if (rest.toLowerCase().startsWith(title.toLowerCase())) {
      const after = rest.slice(title.length);
      return after.startsWith(' - ') ? after.slice(3).trim() : after.trim();
    }
    return n;
  }
}
