import { Component, computed, input, signal } from '@angular/core';
import { TextPipe } from '../content/page-text';
import { photoTime, pictureClock } from './date-text';
import { distanceM, distanceText } from './case-overview/case-overview';

/**
 * 2026-12-03 (the owner: "restrict evidence Name maximum by 100 character"): a picture's name is typed with at most 100
 * characters (EvidenceNames.MaxLength on the server, EVIDENCE_NAME_MAX in the apps).
 */
export const EVIDENCE_NAME_MAX = 100;

export { photoTime };

/** "28.56858, 77.21986" (5 decimals); null when either is missing, not a number, or both are 0 (no fix). */
export function photoCoordinates(lat: string | number | null | undefined, lng: string | number | null | undefined): string | null {
  if (lat == null || lng == null || `${lat}`.trim() === '' || `${lng}`.trim() === '') return null;
  const a = Number(lat);
  const b = Number(lng);
  if (!Number.isFinite(a) || !Number.isFinite(b) || (a === 0 && b === 0)) return null;
  return `${a.toFixed(5)}, ${b.toFixed(5)}`;
}

/**
 * 2026-12-03 (the owner): a picture's name. Names stored before the 100-character limit stay as they are: the first 100
 * characters show, then a "more" button opens the whole name in place (no "…" cut, the owner's rule); the whole name is
 * also the tooltip.
 */
@Component({
  selector: 'zed-photo-name',
  imports: [TextPipe],
  template: `<span class="pn" [attr.title]="long() ? full() : null">{{ long() && !open() ? short() : full() }}</span>@if (long()) {
      <button type="button" class="pn-more" [attr.aria-expanded]="open()" (click)="open.set(!open())">{{ open() ? ('less' | t: 'staff.photoCaption.name.lessButton') : ('more' | t: 'staff.photoCaption.name.moreButton') }}</button>
    }`,
  styles: `
    :host { overflow-wrap: anywhere; }
    .pn-more { border: 0; background: none; padding: 0 0 0 4px; color: var(--zt-ink); font-size: 11px; font-weight: 700; text-decoration: underline; cursor: pointer; }
  `,
})
export class PhotoName {
  readonly name = input<string | null | undefined>(null);
  protected readonly open = signal(false);
  protected readonly full = computed(() => (this.name() ?? '').trim());
  protected readonly long = computed(() => this.full().length > EVIDENCE_NAME_MAX);
  protected readonly short = computed(() => this.full().slice(0, EVIDENCE_NAME_MAX).trimEnd());
}

/**
 * 2026-12-03 (the owner: "show lat lon in single line on each picture", "Make it in one line", "Captured on"): when and
 * where a picture was taken, on one line under it: "Captured on 02 Dec 2026, 05:57 PM · [pin] 28.56858, 77.21986". The
 * coordinates never break; at a narrow width the location moves below the time as a whole, after the "·".
 */
@Component({
  selector: 'zed-photo-meta',
  imports: [TextPipe],
  template: `@if (time() || coords() || showNone() || unconfirmed()) {
      <p class="pm" data-photo-meta>
        @if (unconfirmed()) { <span class="pm-real" data-photo-unconfirmed>{{ 'Not confirmed as real' | t: 'staff.photoCaption.notConfirmed' }}</span> }
        @if (time()) { <span class="pm-time">{{ 'Captured on {date}' | t: 'staff.photoCaption.capturedOn' : { date: time() } }}</span> }
        @if (clock(); as k) {
          <span class="pm-sep" aria-hidden="true">{{ " · " }}</span>
          @if (k.ahead) { <span class="pm-ahead" data-photo-ahead>{{ 'Time does not match: received on {date}' | t: 'staff.photoCaption.receivedAhead' : { date: k.received } }}</span> }
          @else { <span data-photo-received>{{ 'Received on {date}' | t: 'staff.photoCaption.receivedOn' : { date: k.received } }}</span> }
        }
        @if (time() && (coords() || showNone())) { <span class="pm-sep" aria-hidden="true">{{ " · " }}</span> }
        @if (coords(); as c) {
          <span class="pm-loc">
            <span class="visually-hidden">{{ ('Location' | t: 'staff.photoCaption.location.label') + ' ' }}</span><svg class="pm-pin" viewBox="0 0 24 24" width="12" height="12" aria-hidden="true" focusable="false"><path fill="currentColor" d="M12 2a7 7 0 0 0-7 7c0 5.2 7 13 7 13s7-7.8 7-13a7 7 0 0 0-7-7Zm0 9.5A2.5 2.5 0 1 1 12 6.5a2.5 2.5 0 0 1 0 5Z"/></svg>{{ c }}
          </span>
        } @else if (showNone()) {
          <span class="pm-loc pm-none">{{ 'No location' | t: 'staff.photoCaption.noLocation' }}</span>
        }
        @if (away(); as far) { <span class="pm-sep" aria-hidden="true">{{ " · " }}</span><span class="pm-far" data-photo-far>{{ '{distance} from the unit' | t: 'staff.photoCaption.fromUnit' : { distance: far } }}</span> }
      </p>
    }`,
  styles: `
    .pm { display: flex; flex-wrap: wrap; justify-content: center; align-items: center; column-gap: 4px; margin: 4px 0 0; font-size: 11px; line-height: 1.4; color: #3d5559; font-weight: 400; }
    .pm-loc { white-space: nowrap; display: inline-flex; align-items: center; gap: 2px; font-variant-numeric: tabular-nums; }
    .pm-pin { color: var(--zt-ink); flex: none; }
    .pm-none { color: #5c7072; }
    .pm-ahead { color: #b3261e; font-weight: 700; }
    .pm-real { background: #fdebc8; color: #7a4a00; font-weight: 700; border-radius: 4px; padding: 0 6px; }
    :host(.start) .pm { justify-content: flex-start; }
  `,
})
export class PhotoMeta {
  /** When it was taken (any stored form; shown as "02 Dec 2026, 05:57 PM"). */
  readonly taken = input<string | null | undefined>(null);
  readonly lat = input<string | number | null | undefined>(null);
  readonly lng = input<string | number | null | undefined>(null);
  /** Shows "No location" when the photo has no coordinates (else nothing). */
  readonly showNone = input(false);
  /** 2026-12-30: an outside picture the app let through after three tries without confirming it as real. */
  readonly unconfirmed = input<boolean | undefined>(false);
  protected readonly time = computed(() => photoTime(this.taken()));
  protected readonly coords = computed(() => photoCoordinates(this.lat(), this.lng()));
  /** 2026-12-30: when the server received it; shown when it is not the time the picture shows, or always (the meetings). */
  readonly received = input<string | null | undefined>(null);
  protected readonly clock = computed(() => {
    const k = pictureClock(this.taken(), this.received());
    return k && (k.apart || this.always()) ? k : null;
  });
  readonly always = input(false);
  /** 2026-12-06 (the approved design): the place it is measured from (2026-12-30: the site exterior picture's); the caption then says how far away the photo was taken. */
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  protected readonly away = computed(() => {
    const u = this.unit();
    const a = Number(this.lat());
    const b = Number(this.lng());
    return u && this.lat() && this.lng() && Number.isFinite(a) && Number.isFinite(b) ? distanceText(distanceM(u, { lat: a, lng: b })) : '';
  });
}

/**
 * 2026-12-11 (the user, approved Site Tour design v3: "On picture lat long information will be there"): a photo's latitude,
 * longitude, distance from the unit (amber above 500 m) and the time it was taken, as a strip on the picture. Put it inside the
 * photo's positioned box; "Location not recorded" without a fix.
 */
@Component({
  selector: 'zed-photo-geo',
  imports: [TextPipe],
  host: { class: 'pg-host' },
  template: `@if (place()) {
      <span class="pg" [class.pg-none]="!coords()" [class.pg-shade]="shade()" data-geo>
        @if (unconfirmed()) { <span class="pg-real" data-photo-unconfirmed>{{ 'Not confirmed as real' | t: 'staff.photoCaption.notConfirmed' }}</span><br /> }
        @if (coords(); as c) { <b>{{ c }}</b> } @else { {{ 'Location not recorded' | t: 'staff.photoCaption.noLocationRecorded' }} }
        @if (away(); as a) { · <span [class.pg-far]="far()">{{ '{distance} from the unit' | t: 'staff.photoCaption.fromUnit' : { distance: a } }}</span> }
        @if (time()) { <br /><span class="pg-time">{{ time() }}</span> }
        @if (clock(); as k) { <br /><span [class.pg-ahead]="k.ahead" data-geo-received>{{ k.ahead ? ('Time does not match: received on {date}' | t: 'staff.photoCaption.receivedAhead' : { date: k.received }) : ('Received on {date}' | t: 'staff.photoCaption.receivedOn' : { date: k.received }) }}</span> }
      </span>
    } @else if (time()) {
      <span class="pg" [class.pg-shade]="shade()" data-geo-time><span class="pg-time">{{ time() }}</span></span>
    }`,
  styles: `
    :host { position: absolute; left: 0; right: 0; bottom: 0; display: block; }
    .pg { display: block; background: rgba(15, 40, 43, 0.8); color: #fff; font-size: 12px; line-height: 1.4; padding: 6px 10px; text-align: left; overflow-wrap: anywhere; font-variant-numeric: tabular-nums; }
    .pg b { font-weight: 700; }
    .pg-none { background: rgba(80, 90, 92, 0.75); }
    .pg-far { color: #ffd27a; font-weight: 700; }
    .pg-time { opacity: 0.85; }
    .pg-ahead { display: inline-block; background: #b3261e; color: #fff; font-weight: 700; border-radius: 4px; padding: 0 6px; }
    .pg-real { display: inline-block; background: #fdebc8; color: #7a4a00; font-weight: 700; border-radius: 4px; padding: 0 6px; }
    .pg.pg-shade { background: linear-gradient(transparent, rgba(0, 0, 0, 0.7)); padding-top: 22px; }
  `,
})
export class PhotoGeo {
  readonly taken = input<string | null | undefined>(null);
  readonly lat = input<string | number | null | undefined>(null);
  readonly lng = input<string | number | null | undefined>(null);
  /** 2026-12-30: when the server received it; shown when it is not the time the picture shows. */
  readonly received = input<string | null | undefined>(null);
  protected readonly clock = computed(() => {
    const k = pictureClock(this.taken(), this.received());
    return k && k.apart ? k : null;
  });
  readonly unit = input<{ lat: number; lng: number } | null>(null);
  /** 2026-12-30: an outside picture the app let through after three tries without confirming it as real. */
  readonly unconfirmed = input<boolean | undefined>(false);
  /** 2026-12-15 (approved Trainings mock-up): a light shade at the bottom of the picture instead of the band. */
  readonly shade = input(false);
  /**
   * 2026-12-21 (the applicant's site page in the staff design): false shows only when the photo was taken; the unit's own page
   * gets no location of its certification photos (it never showed them), so it does not say "Location not recorded" either.
   */
  readonly place = input(true);
  protected readonly time = computed(() => photoTime(this.taken()));
  protected readonly coords = computed(() => photoCoordinates(this.lat(), this.lng()));
  private readonly metres = computed(() => {
    const u = this.unit();
    const a = Number(this.lat());
    const b = Number(this.lng());
    return u && this.coords() && Number.isFinite(a) && Number.isFinite(b) ? distanceM(u, { lat: a, lng: b }) : null;
  });
  protected readonly away = computed(() => (this.metres() === null ? '' : distanceText(this.metres()!)));
  protected readonly far = computed(() => (this.metres() ?? 0) > 500);
}
