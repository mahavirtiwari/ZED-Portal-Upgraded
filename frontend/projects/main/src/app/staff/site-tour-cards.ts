import { Component, computed, input, output, signal } from '@angular/core';
import { TextPipe } from '../content/page-text';
import { PhotoMeta, PhotoName } from './photo-caption';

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
  /** Shows a remove button (the remote assessment page's own photos). */
  deletable?: boolean;
  /** 2026-12-03 (the owner): when and where it was taken, on one line under the photo. */
  createdDate?: string | null;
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
  imports: [TextPipe, PhotoName, PhotoMeta],
  template: `
    <!-- 2026-12-06 (the user, approved design): a jump bar on top, every section with its photo count; one section or all. -->
    @if (cards().length > 1) {
      <div class="tour-bar" role="group" [attr.aria-label]="'Site tour sections' | t: 'staff.siteTourCards.bar.aria'">
        <span class="tour-total" data-tour-total>{{ '{photos} photos in {sections} sections' | t: 'staff.siteTourCards.total' : { photos: photos().length, sections: groups().length } }}</span>
        <button type="button" class="tour-chip" [class.on]="!only()" [attr.aria-pressed]="!only()" (click)="only.set(null)">{{ 'All' | t: 'staff.siteTourCards.bar.all' }}</button>
        @for (g of cards(); track g.key) {
          <button type="button" class="tour-chip" [class.on]="only() === g.key" [class.short]="!!g.number && g.photos.length < g.min" [attr.aria-pressed]="only() === g.key"
                  [attr.data-tour-chip]="g.key" (click)="only.set(g.key)">
            {{ g.number ? g.number + '. ' : '' }}{{ g.title ?? ('Other photos' | t: 'staff.siteTourCards.other.title') }} <b>{{ g.photos.length }}</b>
          </button>
        }
      </div>
    }
    @for (g of shown(); track g.key) {
      <section class="tour-section">
        <h6 class="tour-head">
          @if (g.number) { <span class="tour-num">{{ g.number }}</span> } @else { <span class="tour-num other">&middot;</span> }
          <span class="tour-title">{{ g.title ?? ('Other photos' | t: 'staff.siteTourCards.other.title') }}</span>
          @if (g.number) {
            <span class="tour-count" [class.met]="g.photos.length >= g.min" [class.short]="g.photos.length < g.min">
              {{ '{count} of min {min}' | t: 'staff.siteTourCards.count' : { count: g.photos.length, min: g.min } }}
            </span>
          }
        </h6>
        @if (g.photos.length) {
          <div class="tour-photos">
            @for (pp of g.photos; track $index) {
              <div class="tour-photo">
                @if (pp.url) { <button type="button" class="btn btn-link p-0" (click)="open.emit(pp.url)"><img [src]="pp.url" [alt]="'Site tour photo' | t: 'staff.siteTourCards.photo.alt'" /></button> }
                <p class="sub-heading">
                  <zed-photo-name [name]="g.title ? remark(pp.name, g.title) : pp.name" />
                  @if (pp.deletable) { <button type="button" class="btn btn-link text-danger p-0" [attr.aria-label]="'Remove photo' | t: 'staff.siteTourCards.removeAria'" (click)="remove.emit(pp)">&times;</button> }
                </p>
                <zed-photo-meta [taken]="pp.createdDate" [lat]="pp.latitude" [lng]="pp.longitude" [unit]="unit()" />
              </div>
            }
          </div>
        } @else {
          <p class="tour-none">{{ 'No photos taken for this section.' | t: 'staff.siteTourCards.empty' }}</p>
        }
      </section>
    }
  `,
  styles: `
    .tour-bar { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin: 0 0 12px; }
    .tour-total { flex: 1 0 100%; font-size: 13px; color: #5c7072; }
    .tour-chip { border: 1px solid #dde7e8; border-radius: 16px; background: #fff; padding: 4px 12px; font-size: 13px; color: #23474a; }
    .tour-chip b { margin-left: 4px; }
    .tour-chip.short b { color: #8a5a00; }
    .tour-chip.on { background: #24666b; border-color: #24666b; color: #fff; }
    .tour-chip.on b { color: #fff; }
    .tour-section { border: 1px solid #dfe9ea; border-radius: 8px; margin-bottom: 10px; }
    .tour-head { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; margin: 0; padding: 8px 12px; background: #eef6f6; border-radius: 8px 8px 0 0; font-size: 14px; color: #23474a; }
    .tour-num { min-width: 24px; height: 24px; border-radius: 6px; background: #23656b; color: #fff; font-size: 12px; display: inline-flex; align-items: center; justify-content: center; }
    .tour-num.other { background: #c9d6d7; color: #23474a; }
    .tour-title { flex: 1 1 200px; font-weight: 600; }
    .tour-count { font-size: 12px; padding: 2px 8px; border-radius: 6px; font-weight: 600; }
    .tour-count.met { background: #dff3e4; color: #1e6b34; }
    .tour-count.short { background: #fdf0d5; color: #8a5a00; }
    .tour-photos { display: grid; grid-template-columns: repeat(auto-fill, minmax(170px, 1fr)); gap: 10px; padding: 10px 12px; }
    .tour-photo { text-align: center; border: 1px solid #e6eeef; border-radius: 8px; padding: 6px; }
    .tour-photo img { max-height: 120px; max-width: 100%; }
    .tour-photo .sub-heading { margin: 4px 0 0; font-size: 12px; font-weight: 600; overflow-wrap: anywhere; }
    .tour-none { margin: 0; padding: 10px 12px; font-size: 13px; color: #5c7072; }
  `,
})
export class SiteTourCards<P extends SiteTourPhoto = SiteTourPhoto> {
  readonly groups = input.required<readonly SiteTourGroup[]>();
  readonly photos = input.required<readonly P[]>();
  /** The unit address's point: each photo says how far from it it was taken. */
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  /** A photo's address, to show it large. */
  readonly open = output<string>();
  readonly remove = output<P>();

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
