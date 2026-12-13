import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ALL_PORTALS, AdminPortal, AdminPortalService } from '../admin-portal';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';

/** Main portal only, outside the switched TAT route (TatBandsController). */
export const BANDS_API = '/api/staff/tat-dashboard/bands';

/** GET api/staff/tat-dashboard/bands. */
export interface BandsSettings {
  minChecks: number;
  withinBelow: number;
  breachingFrom: number;
  defaultMinChecks: number;
  defaultWithinBelow: number;
  defaultBreachingFrom: number;
  maxMinChecks: number;
}

/** 2026-12-13 (Admin audit follow-up): where the card shows (the TAT page shows its tab only there). */
export const bandsShown = (portal: AdminPortal): boolean => portal === 'main';

/**
 * 2026-12-05 (TAT console views): Administration → TAT, the card "Agency rating bands" — the limits of the TAT dashboard's agency
 * risk ranking, one set for every module (the Ratings module reads the same): under how many stage checks an agency is "Low volume",
 * the breach share under which it is "Within" and the share from which it is "Breaching" (between: "Average"). Shown with the
 * switch on the main portal (the dashboard reads the main database).
 */
@Component({
  selector: 'zed-tat-bands',
  imports: [FormsModule, TextPipe],
  template: `
    @if (draft(); as d) {
      <div class="zed-card tb-card" data-agency-bands>
        <h3 class="tb-h">{{ 'Agency rating bands' | t: 'staff.tat.bands.heading' }}</h3>
        <p class="tb-note">{{ 'The TAT dashboard ranks every agency by the share of its stage checks (statuses and relations with a TAT) that went past the TAT. These limits decide its band.' | t: 'staff.tat.bands.note' }}</p>
        <div class="tb-grid">
          <label class="tb-field">
            <span class="form-label">{{ 'Within: breach share below (%)' | t: 'staff.tat.bands.within' }}</span>
            <input type="number" class="form-control" min="1" max="99" [ngModel]="d.withinBelow" (ngModelChange)="setValue('withinBelow', $event)" data-band-within />
          </label>
          <label class="tb-field">
            <span class="form-label">{{ 'Breaching: breach share from (%)' | t: 'staff.tat.bands.breaching' }}</span>
            <input type="number" class="form-control" min="2" max="100" [ngModel]="d.breachingFrom" (ngModelChange)="setValue('breachingFrom', $event)" data-band-breaching />
          </label>
          <label class="tb-field">
            <span class="form-label">{{ 'Low volume: fewer stage checks than' | t: 'staff.tat.bands.minChecks' }}</span>
            <input type="number" class="form-control" min="1" [max]="d.maxMinChecks" [ngModel]="d.minChecks" (ngModelChange)="setValue('minChecks', $event)" data-band-min />
          </label>
        </div>
        <div class="tb-foot">
          <small class="text-muted">{{ 'Between the two limits: Average. Standard: within below {within}%, breaching from {breaching}%, low volume under {min} checks.' | t: 'staff.tat.bands.standard' : { within: d.defaultWithinBelow, breaching: d.defaultBreachingFrom, min: d.defaultMinChecks } }}</small>
          <button type="button" class="btn btn-primary" [disabled]="!dirty() || busy()" (click)="save()" data-save-bands>{{ 'Save bands' | t: 'staff.tat.bands.saveButton' }}</button>
        </div>
      </div>
    }
  `,
  styles: `
    .tb-card { padding: 16px 18px; margin-bottom: 18px; }
    .tb-h { margin: 0 0 6px; font-size: 17px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .tb-note { margin: 0 0 12px; color: #4f6669; font-size: 13px; }
    .tb-grid { display: grid; grid-template-columns: repeat(3, minmax(0, 260px)); gap: 12px 18px; }
    .tb-field { display: block; margin: 0; }
    .tb-field .form-label { display: block; margin-bottom: 5px; font-size: 12px; font-weight: 600; color: #4f6669; }
    .tb-field input { max-width: 160px; }
    .tb-foot { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px; margin-top: 12px; }
    @media (max-width: 767.98px) { .tb-grid { grid-template-columns: 1fr; } }
  `,
})
export class TatBandsCard {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  /** The bands are kept on the main portal: no card with the switch on another portal. */
  private readonly shown = bandsShown(inject(AdminPortalService).effective(ALL_PORTALS));

  protected readonly draft = signal<BandsSettings | null>(null);
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);

  constructor() {
    if (this.shown) void this.load();
  }

  protected async load(): Promise<void> {
    try {
      this.draft.set(await firstValueFrom(this.http.get<BandsSettings>(BANDS_API)));
      this.dirty.set(false);
    } catch {
      // An older portal without the endpoint: no card.
      this.draft.set(null);
    }
  }

  protected setValue(key: 'withinBelow' | 'breachingFrom' | 'minChecks', value: unknown): void {
    const n = value === null || value === '' || value === undefined ? NaN : Number(value);
    this.draft.update((d) => (d ? { ...d, [key]: n } : d));
    this.dirty.set(true);
  }

  protected async save(): Promise<void> {
    const d = this.draft();
    if (!d) return;
    const title = t('staff.tat.bands.toast.title', 'Agency rating bands');
    const whole = (n: number, min: number, max: number) => Number.isInteger(n) && n >= min && n <= max;
    if (!whole(d.withinBelow, 1, 99) || !whole(d.breachingFrom, 2, 100) || d.breachingFrom <= d.withinBelow) {
      this.toast.error(title, t('staff.tat.bands.toast.range', 'Enter whole percentages, the Breaching limit higher than the Within limit.'));
      return;
    }
    if (!whole(d.minChecks, 1, d.maxMinChecks)) {
      this.toast.error(title, t('staff.tat.bands.toast.min', 'Enter 1 to {max} stage checks for low volume.', { max: d.maxMinChecks }));
      return;
    }
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.http.put<MessageResponse>(BANDS_API, { minChecks: d.minChecks, withinBelow: d.withinBelow, breachingFrom: d.breachingFrom }));
      this.toast.success(title, res.message);
      await this.load();
    } catch (err) {
      this.toast.error(title, apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
