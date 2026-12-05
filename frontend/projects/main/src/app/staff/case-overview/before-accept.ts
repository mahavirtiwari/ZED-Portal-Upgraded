import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe } from '../../content/page-text';
import { SamePanDrawer, SamePanResponse, SamePanStore } from '../msme-profile/same-pan';

/**
 * 2026-12-02 (the user approved): "Before you accept · N checks" in the Assessment overview, between the tabs and the summary
 * cards. It took the place of the same-PAN amber strip and the yellow "validate the photos" notes of the Basic information
 * tab. One row per check (rows with nothing to say are left out; the card too when it has no row):
 *  - Same PAN: the other ZED units of the unit's PAN (name and complete address), "View units" opens the side panel (never by
 *    itself, as since 2fc3c12d);
 *  - Validate the photos: the site exterior and product photos, with a link to the Basic information tab (the assessor
 *    only, while the assessment is open). Its line is the Admin's "site photos note" (Texts), so customised wording stays.
 */
@Component({
  selector: 'zed-before-accept',
  imports: [TextPipe, SamePanDrawer, ContentTextComponent],
  host: { class: 'd-block' },
  template: `
    @if (count()) {
      <section class="zc-ba" data-before-accept [attr.aria-label]="'Before you accept' | t: 'staff.caseOverview.beforeAccept.aria'">
        <div class="zc-ba-head">
          <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4l9 16H3zM12 10v4M12 17h.01" /></svg>
          @if (accepting()) {
            <b>{{ count() === 1 ? ('Before you accept · 1 check' | t: 'staff.caseOverview.beforeAccept.titleOne') : ('Before you accept · {count} checks' | t: 'staff.caseOverview.beforeAccept.titleMany' : { count: count() }) }}</b>
          } @else {
            <b>{{ count() === 1 ? ('Checks on this unit · 1 check' | t: 'staff.caseOverview.beforeAccept.reviewTitleOne') : ('Checks on this unit · {count} checks' | t: 'staff.caseOverview.beforeAccept.reviewTitleMany' : { count: count() }) }}</b>
          }
        </div>
        @if (pan(); as d) {
          <div class="zc-ba-row" data-check="same-pan">
            <svg class="zc-ba-ico" viewBox="0 0 24 24" aria-hidden="true"><path d="M3 21h18M5 21V8l7-4 7 4v13M9 21v-6h6v6" /></svg>
            <div class="zc-ba-text">
              <b>{{ d.others.length === 1 ? ('Same PAN: 1 other ZED unit is registered with PAN {pan}' | t: 'staff.samePan.strip.one' : { pan: d.pan }) : ('Same PAN: {count} other ZED units are registered with PAN {pan}' | t: 'staff.samePan.strip.many' : { count: d.others.length, pan: d.pan }) }}</b>
              <span class="zc-ba-muted">{{ 'Check that this is a different plant.' | t: 'staff.caseOverview.beforeAccept.samePanNote' }}</span>
              <ul class="zc-ba-list">
                @for (u of d.others; track $index) { <li><b>{{ u.unitName || '—' }}</b> · <span>{{ u.address || '—' }}</span></li> }
              </ul>
            </div>
            <button type="button" class="zc-ba-link" (click)="open.set(true)">{{ 'View units' | t: 'staff.samePan.viewButton' }}</button>
          </div>
        }
        @if (validate()) {
          <div class="zc-ba-row" data-check="photos">
            <svg class="zc-ba-ico" viewBox="0 0 24 24" aria-hidden="true"><path d="M4 7h3l2-3h6l2 3h3v13H4zM12 17a4 4 0 1 0 0-8 4 4 0 0 0 0 8z" /></svg>
            <div class="zc-ba-text">
              <b>{{ 'Validate the photos' | t: 'staff.caseOverview.beforeAccept.photosTitle' }}</b>
              <span class="zc-ba-muted"><zed-text key="staff.assessment.desktop.validateNote.sitePhotos" [inline]="true">{{ 'Site exterior photos and product photos, in Basic information.' | t: 'staff.caseOverview.beforeAccept.photosNote' }}</zed-text></span>
            </div>
            <button type="button" class="zc-ba-link" (click)="openBasic.emit()">{{ 'Open Basic information' | t: 'staff.caseOverview.beforeAccept.openBasic' }} ›</button>
          </div>
        }
      </section>
      @if (open() && pan(); as d) { <zed-same-pan-drawer [data]="d" (closed)="open.set(false)" /> }
    }
  `,
})
export class BeforeAccept {
  private readonly store = inject(SamePanStore);
  readonly zedId = input.required<string>();
  /** Show "Validate the photos" (the desktop assessor, while the assessment is open). */
  readonly validate = input(false);
  /**
   * 2026-12-05 (Operation Admin audit): false for the Master Admin and its operation admins, who never accept a case, so the
   * heading reads "Checks on this unit" instead of "Before you accept".
   */
  readonly accepting = input(true);
  readonly openBasic = output<void>();
  protected readonly data = signal<SamePanResponse | null>(null);
  protected readonly open = signal(false);
  /** The PAN's units when there are others. */
  protected readonly pan = computed(() => (this.data()?.others.length ? this.data() : null));
  protected readonly count = computed(() => (this.pan() ? 1 : 0) + (this.validate() ? 1 : 0));

  constructor() {
    effect(() => {
      const z = this.zedId();
      if (z) untracked(() => void this.load(z));
    });
  }

  private async load(zedId: string): Promise<void> {
    try {
      this.data.set(await this.store.get(zedId));
    } catch {
      // Not visible to this user, or not served on this portal: no same-PAN row.
      this.data.set(null);
    }
  }
}
