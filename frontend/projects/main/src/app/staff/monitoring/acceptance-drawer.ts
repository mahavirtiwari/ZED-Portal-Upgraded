import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { ActivatedRoute } from '@angular/router';
import { AuthService, MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ASSESSMENT_SYSTEM } from '../assessment/assessment-shared';
import { ChipFilter, FilterChip } from '../chip-filter';
import { SideDrawer } from '../side-drawer';
import { StaffRole } from '../staff-menu';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';
import { PersonLink } from '../linkage/person-link';

export const ACCEPTANCE_LIST_API = '/api/staff/monitoring/agency-acceptance';

/** A unit waiting for its agency (AgencyAcceptance.Item). */
export interface AcceptanceRow {
  zedId: string;
  certification: string;
  levelName: string;
  unitName: string | null;
  state: string | null;
  agencyId: string;
  agencyName: string | null;
  stage: 'Desktop' | 'Site';
  allottedOn: string;
  days: number;
  dueOn: string;
  daysPending: number;
  overdue: boolean;
  /** False: allotted before the feature started, never moved automatically. */
  auto: boolean;
  reminders: number;
}

export interface AcceptanceList { enabled: boolean; autoReallot: boolean; rows: AcceptanceRow[] }


/**
 * 2026-12-04 (agency acceptance window): the Master Admin's "Waiting for agency acceptance" on Monitoring (main and Surveillance): a
 * header button with the count of units waiting for their agency to accept or reject them, opening the side drawer with the days
 * pending, chips (overdue / within time / allotted before the start) and "Re-allot now" for a unit whose time lapsed (the same
 * take-back and round robin as the automatic one; the only way for units allotted before the feature started). ?acceptance=1 opens
 * it (the dashboard's attention tile).
 */
@Component({
  selector: 'zed-acceptance-waiting',
  imports: [PersonLink, DatePipe, SideDrawer, ChipFilter, TextPipe],
  template: `
    @if (shown && list(); as l) {
      @if (l.enabled) {
        <button type="button" class="btn btn-primary aw-btn" (click)="open.set(true)" data-acceptance-open>
          {{ 'Waiting for agency acceptance' | t: 'staff.monitoring.acceptance.button' }}
          <span class="aw-n" [class.is-bad]="overdueCount() > 0">{{ l.rows.length }}</span>
        </button>
      }
      @if (open()) {
        <zed-side-drawer id="acceptance-drawer" [wide]="true" (closed)="open.set(false)"
          [title]="'Waiting for agency acceptance' | t: 'staff.monitoring.acceptance.title'"
          [subtitle]="subtitle()">
          <zed-chip-filter [label]="'Show' | t: 'staff.monitoring.acceptance.chips.label'" [chips]="chips()" [value]="pick()" (valueChange)="pick.set($event)" />
          <div class="table-responsive aw-wrap">
            <table class="table table-zed aw-table">
              <thead>
                <tr>
                  <th>{{ 'Unit' | t: 'staff.monitoring.acceptance.column.unit' }}</th>
                  <th>{{ 'Level / step' | t: 'staff.monitoring.acceptance.column.level' }}</th>
                  <th>{{ 'Agency' | t: 'staff.monitoring.acceptance.column.agency' }}</th>
                  <th>{{ 'Allotted on' | t: 'staff.monitoring.acceptance.column.allotted' }}</th>
                  <th>{{ 'Days pending' | t: 'staff.monitoring.acceptance.column.pending' }}</th>
                  <th class="text-end">{{ 'Action' | t: 'staff.monitoring.acceptance.column.action' }}</th>
                </tr>
              </thead>
              <tbody>
                @for (r of rows(); track r.zedId + r.certification) {
                  <tr [attr.data-zed]="r.zedId" [class.is-over]="r.overdue">
                    <td><b>{{ r.zedId }}</b><small class="aw-sub">{{ r.unitName }}@if (r.state) { · {{ r.state }} }</small></td>
                    <td>{{ r.levelName }}<small class="aw-sub">{{ r.stage === 'Site' ? ('Site assessment' | t: 'staff.monitoring.acceptance.stage.site') : ('Desktop assessment' | t: 'staff.monitoring.acceptance.stage.desktop') }}</small></td>
                    <td><zed-person-link [id]="r.agencyId" [name]="r.agencyName" [bold]="false" /><small class="aw-sub">{{ r.agencyId }}</small></td>
                    <td>{{ r.allottedOn | date: 'd MMM y' }}<small class="aw-sub">{{ 'Due by {date}' | t: 'staff.monitoring.acceptance.due' : { date: (r.dueOn | date: 'd MMM y, h:mm a') ?? '' } }}</small></td>
                    <td>
                      <span class="chip" [class.is-bad]="r.overdue" [class.is-info]="!r.overdue">{{ pending(r) }}</span>
                      @if (!r.auto) { <small class="aw-sub">{{ 'Allotted before the start' | t: 'staff.monitoring.acceptance.older' }}</small> }
                    </td>
                    <td class="text-end">
                      @if (r.overdue) {
                        @if (asking() === r) {
                          <span class="aw-ask">{{ 'Take it back and re-allot?' | t: 'staff.monitoring.acceptance.confirmText' }}</span>
                          <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="reallot(r)" data-acceptance-confirm>{{ 'Yes, re-allot' | t: 'staff.monitoring.acceptance.confirmButton' }}</button>
                          <button type="button" class="btn btn-sm btn-default" [disabled]="busy()" (click)="asking.set(null)">{{ 'Cancel' | t: 'staff.monitoring.acceptance.cancelButton' }}</button>
                        } @else {
                          <button type="button" class="btn btn-sm btn-primary" [disabled]="busy()" (click)="asking.set(r)" data-acceptance-reallot>{{ 'Re-allot now' | t: 'staff.monitoring.acceptance.reallotButton' }}</button>
                        }
                      } @else {
                        <small class="text-muted">{{ 'Within time' | t: 'staff.monitoring.acceptance.within' }}</small>
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="6"><div class="no-data">{{ 'No unit is waiting for its agency.' | t: 'staff.monitoring.acceptance.empty' }}</div></td></tr>
                }
              </tbody>
            </table>
          </div>
          <div drawer-foot>
            <small class="text-muted">{{ 'Re-allot now takes the unit back from the agency as a rejection ("Not accepted within the time limit") and allots it by round robin, never to the same agency.' | t: 'staff.monitoring.acceptance.foot' }}</small>
            <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="load()">{{ 'Refresh' | t: 'staff.monitoring.acceptance.refreshButton' }}</button>
          </div>
        </zed-side-drawer>
      }
    }
  `,
  styles: `
    .aw-btn { display: inline-flex; align-items: center; gap: 8px; }
    .aw-n { min-width: 22px; padding: 1px 7px; border-radius: 11px; background: #fff; color: var(--zt-dark); font-size: 12px; font-weight: 700; text-align: center; }
    .aw-n.is-bad { background: #fde8e8; color: #b42318; }
    .aw-wrap { margin-top: 12px; }
    .aw-table { margin-bottom: 0; font-size: 13px; }
    .aw-table td { vertical-align: middle; overflow-wrap: anywhere; }
    .aw-table tr.is-over td { background: #fff8f7; }
    .aw-sub { display: block; color: #6f8487; font-size: 11.5px; }
    .aw-ask { display: block; margin-bottom: 4px; font-size: 12px; font-weight: 600; color: var(--zt-ink); }
    .aw-table .btn-sm { margin-left: 4px; margin-top: 2px; }
  `,
})
export class AcceptanceWaiting {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);
  private readonly system = inject(ASSESSMENT_SYSTEM);
  /** The Master Admin on main and Surveillance (the agency acceptance step is not on Consultancy). */
  protected readonly shown = this.system !== 'consultancy' && inject(AuthService).currentUser()?.roleId === StaffRole.MasterAdmin;

  protected readonly list = signal<AcceptanceList | null>(null);
  protected readonly open = signal(inject(ActivatedRoute, { optional: true })?.snapshot?.queryParamMap?.get('acceptance') === '1');
  protected readonly pick = signal('');
  protected readonly asking = signal<AcceptanceRow | null>(null);
  protected readonly busy = signal(false);

  protected readonly subtitle = computed(() => this.list()?.autoReallot
    ? t('staff.monitoring.acceptance.subAuto', 'Units the agency has not accepted or rejected yet. When the time lapses they are re-allotted automatically; units allotted before the start are re-allotted here.')
    : t('staff.monitoring.acceptance.subManual', 'Units the agency has not accepted or rejected yet. Automatic re-allotment is off: re-allot the overdue ones here.'));
  protected readonly overdueCount = computed(() => (this.list()?.rows ?? []).filter((r) => r.overdue).length);
  protected readonly chips = computed<FilterChip[]>(() => {
    const rows = this.list()?.rows ?? [];
    return [
      { key: '', label: t('staff.monitoring.acceptance.chip.all', 'All'), count: rows.length },
      { key: 'overdue', label: t('staff.monitoring.acceptance.chip.overdue', 'Overdue'), count: rows.filter((r) => r.overdue).length },
      { key: 'within', label: t('staff.monitoring.acceptance.chip.within', 'Within time'), count: rows.filter((r) => !r.overdue).length },
      { key: 'older', label: t('staff.monitoring.acceptance.chip.older', 'Allotted before the start'), count: rows.filter((r) => !r.auto).length },
    ];
  });
  protected readonly rows = computed(() => {
    const rows = this.list()?.rows ?? [];
    switch (this.pick()) {
      case 'overdue': return rows.filter((r) => r.overdue);
      case 'within': return rows.filter((r) => !r.overdue);
      case 'older': return rows.filter((r) => !r.auto);
      default: return rows;
    }
  });

  constructor() {
    if (this.shown) void this.load();
  }

  protected pending(r: AcceptanceRow): string {
    return r.daysPending === 1
      ? t('staff.monitoring.acceptance.pendingOne', '{n} day of {days}', { n: r.daysPending, days: r.days })
      : t('staff.monitoring.acceptance.pendingMany', '{n} days of {days}', { n: r.daysPending, days: r.days });
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    try {
      this.list.set(await firstValueFrom(this.http.get<AcceptanceList>(ACCEPTANCE_LIST_API)));
    } catch {
      // A portal without the endpoint (an older API): no button.
      this.list.set(null);
    } finally {
      this.busy.set(false);
    }
  }

  protected async reallot(r: AcceptanceRow): Promise<void> {
    this.busy.set(true);
    const title = t('staff.monitoring.acceptance.toast.title', 'Re-allot now');
    try {
      const res = await firstValueFrom(this.http.post<MessageResponse>(`${ACCEPTANCE_LIST_API}/reallot`, { zedId: r.zedId, certification: r.certification }));
      this.toast.success(title, res.message);
    } catch (err) {
      this.toast.error(title, apiErrorMessage(err));
    } finally {
      this.asking.set(null);
      this.busy.set(false);
    }
    await this.load();
  }
}
