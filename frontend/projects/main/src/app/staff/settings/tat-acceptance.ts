import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ALL_PORTALS, AdminPortalService } from '../admin-portal';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';

/** Under the TAT route: the portal switch sends it to the chosen portal (AgencyAcceptanceSettingsController). */
export const ACCEPTANCE_API = '/api/staff/settings/tat/acceptance';

/** GET api/staff/settings/tat/acceptance. */
export interface AcceptanceSettings {
  autoReallot: boolean;
  /** When the feature started (migration 0136); units allotted before are not moved automatically. */
  startedOn: string | null;
  defaultDays: number;
  maxDays: number;
  levels: { code: string; name: string; days: number | null }[];
}

/**
 * 2026-12-04 (agency acceptance window): Administration → TAT, the card under the relations — the calendar days an assessment
 * agency has to accept (allot its assessor) or reject a unit allotted to it, per level (blank = the default, 3), and whether a unit
 * not accepted in time goes to another agency by round robin. Assessment and Surveillance; since 2026-12-15 (the user: "Same as
 * agencies", migration 0179) also Consultancy, worded for the Consultant Organisation and its handholding milestone.
 */
@Component({
  selector: 'zed-tat-acceptance',
  imports: [FormsModule, DatePipe, TextPipe],
  template: `
    @if (data(); as d) {
      <div class="zed-card ta-card" data-acceptance-window>
        @if (co) {
          <h3 class="ta-h">{{ 'Consultant Organisation acceptance window' | t: 'staff.tat.acceptance.co.heading' }}</h3>
          <p class="ta-note">{{ 'Calendar days a Consultant Organisation has to accept a handholding milestone allotted to it (by allotting its lead consultant) or reject it. The organisation is reminded after day 1 and on the last day. A lapse counts in its rating.' | t: 'staff.tat.acceptance.co.note' }}</p>
        } @else {
          <h3 class="ta-h">{{ 'Agency acceptance window' | t: 'staff.tat.acceptance.heading' }}</h3>
          <p class="ta-note">{{ 'Calendar days an assessment agency has to accept a unit allotted to it (by allotting its assessor) or reject it. The agency is reminded after day 1 and on the last day.' | t: 'staff.tat.acceptance.note' }}</p>
        }
        <label class="form-check ta-switch">
          <input type="checkbox" class="form-check-input" [ngModel]="auto()" (ngModelChange)="auto.set($event); dirty.set(true)" data-auto-reallot />
          @if (co) {
            <span class="form-check-label">{{ 'Re-allot automatically by round robin when the time lapses (never to the same organisation)' | t: 'staff.tat.acceptance.co.auto' }}</span>
          } @else {
            <span class="form-check-label">{{ 'Re-allot automatically by round robin when the time lapses (never to the same agency)' | t: 'staff.tat.acceptance.auto' }}</span>
          }
        </label>
        <div class="table-responsive">
          <table class="table table-zed ta-table">
            <thead><tr><th>{{ 'Level' | t: 'staff.tat.acceptance.column.level' }}</th><th class="ta-days">{{ 'Days to accept or reject' | t: 'staff.tat.acceptance.column.days' }}</th></tr></thead>
            <tbody>
              @for (l of d.levels; track l.code) {
                <tr [attr.data-level]="l.code">
                  <td><b>{{ l.name }}</b></td>
                  <td class="ta-days">
                    <input type="number" class="form-control" min="1" [max]="d.maxDays"
                      [placeholder]="'{days} (default)' | t: 'staff.tat.acceptance.placeholder' : { days: d.defaultDays }"
                      [attr.aria-label]="'Days to accept or reject: {level}' | t: 'staff.tat.acceptance.aria' : { level: l.name }"
                      [ngModel]="draft()[l.code] ?? null" (ngModelChange)="setDays(l.code, $event)" />
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <div class="ta-foot">
          <small class="text-muted">
            @if (co) {
              @if (d.startedOn) { {{ 'Milestones allotted before {date} are not moved automatically.' | t: 'staff.tat.acceptance.co.started' : { date: (d.startedOn | date: 'd MMM y, h:mm a') ?? '' } }} }
              @else { {{ 'Not started: database migration 0179 is not applied.' | t: 'staff.tat.acceptance.co.notStarted' }} }
            } @else {
              @if (d.startedOn) { {{ 'Units allotted before {date} are not moved automatically: the Master Admin re-allots them from Monitoring.' | t: 'staff.tat.acceptance.started' : { date: (d.startedOn | date: 'd MMM y, h:mm a') ?? '' } }} }
              @else { {{ 'Not started: database migration 0136 is not applied.' | t: 'staff.tat.acceptance.notStarted' }} }
            }
          </small>
          <button type="button" class="btn btn-primary" [disabled]="!dirty() || busy()" (click)="save()" data-save-acceptance>{{ 'Save acceptance window' | t: 'staff.tat.acceptance.saveButton' }}</button>
        </div>
      </div>
    }
  `,
  styles: `
    .ta-card { padding: 16px 18px; margin-bottom: 18px; }
    .ta-h { margin: 0 0 6px; font-size: 17px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .ta-note { margin: 0 0 10px; color: #4f6669; font-size: 13px; }
    .ta-switch { display: flex; align-items: flex-start; gap: 8px; margin-bottom: 12px; font-size: 13px; }
    .ta-table { margin-bottom: 0; }
    .ta-table td { vertical-align: middle; }
    .ta-days { width: 220px; }
    .ta-days input { max-width: 160px; }
    .ta-foot { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px; margin-top: 12px; }
  `,
})
export class TatAcceptanceCard {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  /** Consultancy (0179): the Consultant Organisation's window, worded for it. */
  protected readonly co = inject(AdminPortalService).effective(ALL_PORTALS) === 'consultancy';

  protected readonly data = signal<AcceptanceSettings | null>(null);
  protected readonly draft = signal<Record<string, number | null>>({});
  protected readonly auto = signal(true);
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<AcceptanceSettings>(ACCEPTANCE_API));
      this.data.set(d);
      this.auto.set(d.autoReallot);
      this.draft.set(Object.fromEntries(d.levels.map((l) => [l.code, l.days])));
      this.dirty.set(false);
    } catch {
      // An older portal without the endpoint: no card.
      this.data.set(null);
    }
  }

  protected setDays(code: string, value: unknown): void {
    const n = value === null || value === '' || value === undefined ? null : Number(value);
    this.draft.update((d) => ({ ...d, [code]: n }));
    this.dirty.set(true);
  }

  protected async save(): Promise<void> {
    const d = this.data();
    if (!d) return;
    const draft = this.draft();
    const bad = d.levels.find((l) => draft[l.code] !== null && draft[l.code] !== undefined && !(Number.isInteger(draft[l.code]) && draft[l.code]! >= 1 && draft[l.code]! <= d.maxDays));
    const title = this.co
      ? t('staff.tat.acceptance.co.toast.title', 'Consultant Organisation acceptance window')
      : t('staff.tat.acceptance.toast.title', 'Agency acceptance window');
    if (bad) {
      this.toast.error(title, t('staff.tat.acceptance.toast.range', '{level}: enter 1 to {max} days, or leave it blank for {days}.', { level: bad.name, max: d.maxDays, days: d.defaultDays }));
      return;
    }
    this.busy.set(true);
    try {
      const body = { autoReallot: this.auto(), levels: d.levels.map((l) => ({ code: l.code, days: draft[l.code] ?? null })) };
      const res = await firstValueFrom(this.http.put<MessageResponse>(ACCEPTANCE_API, body));
      this.toast.success(title, res.message);
      await this.load();
    } catch (err) {
      this.toast.error(title, apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
