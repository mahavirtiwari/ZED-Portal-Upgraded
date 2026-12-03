import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, effect, inject, input, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { ExportSheet, TableExport } from '../table-export';
import { TAT_DASHBOARD_API, TatCaseRow, TatCasesResponse, tatDays, tatModuleName, tatOwnerName } from './tat-dashboard.api';

/**
 * 2026-12-03 (approved TAT dashboard): the cases behind a number of the TAT dashboard, in the History-style right panel
 * (side-drawer.ts): ZED ID, unit, module, level or scheme, status, owner, days, TAT and days late, most late first, with an
 * Excel export of the rows shown.
 */
@Component({
  selector: 'zed-tat-cases-drawer',
  imports: [SideDrawer, TextPipe],
  template: `
    <zed-side-drawer id="tat-cases" [wide]="true" [title]="title()" [subtitle]="subtitle()" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (loading()) {
        <p class="tc-none">{{ 'Loading the cases…' | t: 'staff.tatDashboard.cases.loading' }}</p>
      } @else if (data(); as d) {
        <div class="table-responsive">
          <table class="table table-zed tc-table">
            <thead><tr>
              <th>{{ 'ZED ID' | t: 'staff.tatDashboard.cases.column.zedId' }}</th>
              <th>{{ 'Unit' | t: 'staff.tatDashboard.cases.column.unit' }}</th>
              <th>{{ 'Module' | t: 'staff.tatDashboard.cases.column.module' }}</th>
              <th>{{ 'Level / scheme' | t: 'staff.tatDashboard.cases.column.level' }}</th>
              <th>{{ 'Status' | t: 'staff.tatDashboard.cases.column.status' }}</th>
              <th>{{ 'Owner' | t: 'staff.tatDashboard.cases.column.owner' }}</th>
              <th class="num">{{ 'Days' | t: 'staff.tatDashboard.cases.column.days' }}</th>
              <th class="num">{{ 'TAT' | t: 'staff.tatDashboard.cases.column.tat' }}</th>
              <th class="num">{{ 'Days late' | t: 'staff.tatDashboard.cases.column.late' }}</th>
            </tr></thead>
            <tbody>
              @for (r of d.rows; track $index) {
                <tr [attr.data-zed]="r.zedId">
                  <td><b>{{ r.zedId }}</b></td>
                  <td>{{ r.unit || '–' }}</td>
                  <td>{{ moduleName(r.module) }}</td>
                  <td>{{ r.levelName || r.level }}</td>
                  <td>{{ r.statusName }}@if (r.closedOn) { <small class="sub">{{ closedText(r) }}</small> }</td>
                  <td>{{ owner(r) }}</td>
                  <td class="num">{{ days(r.days) }}</td>
                  <td class="num">{{ days(r.tatDays) }}</td>
                  <td class="num" [class.late]="(r.lateDays ?? 0) > 0">{{ lateText(r) }}</td>
                </tr>
              } @empty {
                <tr><td colspan="9"><div class="no-data">{{ 'No cases' | t: 'staff.tatDashboard.cases.empty' }}</div></td></tr>
              }
            </tbody>
          </table>
        </div>
      }
      <div drawer-foot class="tc-foot">
        <span class="tc-count">@if (data(); as d) { {{ countText(d) }} }</span>
        <button type="button" class="btn btn-primary" [disabled]="!data()?.rows?.length || exporting()" (click)="export()">
          {{ exporting() ? ('Exporting…' | t: 'staff.tatDashboard.cases.exporting') : ('Export to Excel' | t: 'staff.tatDashboard.cases.export') }}
        </button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .tc-none { padding: 24px; text-align: center; color: #6b7f80; }
    .tc-table { margin: 0; font-size: 12.5px; }
    .tc-table td, .tc-table th { padding: 7px 8px; vertical-align: top; overflow-wrap: anywhere; }
    .tc-table .num { text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; }
    .tc-table td.late { color: #b3261e; font-weight: 700; }
    .tc-table .sub { display: block; color: #6f8487; font-size: 11.5px; }
    .tc-foot { width: 100%; align-items: center; }
    .tc-count { font-size: 12.5px; color: #3d5559; }
  `,
})
export class TatCasesDrawer {
  private readonly http = inject(HttpClient);
  private readonly tables = inject(TableExport);

  readonly title = input.required<string>();
  readonly subtitle = input('');
  /** The page's filters and the pick (TatDashboardController.Cases). */
  readonly query = input.required<Record<string, string>>();
  readonly closed = output<void>();

  protected readonly data = signal<TatCasesResponse | null>(null);
  protected readonly loading = signal(false);
  protected readonly exporting = signal(false);
  protected readonly error = signal('');

  protected readonly moduleName = tatModuleName;
  protected readonly days = tatDays;

  constructor() {
    effect(() => void this.load(this.query()));
  }

  private async load(query: Record<string, string>): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.data.set(await firstValueFrom(this.http.get<TatCasesResponse>(`${TAT_DASHBOARD_API}/cases`, { params: query })));
    } catch (err) {
      this.data.set(null);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected owner(r: TatCaseRow): string {
    if (!r.ownerType) return '–';
    return r.ownerName ? `${r.ownerName} (${tatOwnerName(r.ownerType)})` : tatOwnerName(r.ownerType);
  }

  protected closedText(r: TatCaseRow): string {
    const on = formatDate(r.closedOn!, 'd MMM yyyy', 'en-US');
    return r.closedWithin ? t('staff.tatDashboard.cases.closedWithin', 'Closed {date}, within TAT', { date: on })
      : t('staff.tatDashboard.cases.closedLate', 'Closed {date}, after the TAT', { date: on });
  }

  protected lateText(r: TatCaseRow): string {
    if (r.lateDays === null) return r.tatDays === null && !r.closedOn ? t('staff.tatDashboard.cases.noTat', 'No TAT') : '–';
    return r.lateDays > 0 ? tatDays(r.lateDays) : t('staff.tatDashboard.cases.onTime', 'On time');
  }

  protected countText(d: TatCasesResponse): string {
    return d.shown < d.total
      ? t('staff.tatDashboard.cases.countCut', 'Showing the {shown} most late of {total} cases', { shown: d.shown, total: d.total })
      : t('staff.tatDashboard.cases.count', '{total} cases', { total: d.total });
  }

  protected async export(): Promise<void> {
    const d = this.data();
    if (!d) return;
    const sheet: ExportSheet = {
      name: t('staff.tatDashboard.cases.sheet', 'Cases'),
      columns: [
        t('staff.tatDashboard.cases.column.zedId', 'ZED ID'), t('staff.tatDashboard.cases.column.unit', 'Unit'),
        t('staff.tatDashboard.cases.column.module', 'Module'), t('staff.tatDashboard.cases.column.level', 'Level / scheme'),
        t('staff.tatDashboard.cases.column.status', 'Status'), t('staff.tatDashboard.cases.column.owner', 'Owner'),
        t('staff.tatDashboard.cases.column.days', 'Days'), t('staff.tatDashboard.cases.column.tat', 'TAT'),
        t('staff.tatDashboard.cases.column.late', 'Days late'),
      ],
      rows: d.rows.map((r) => [r.zedId, r.unit, tatModuleName(r.module), r.levelName || r.level, r.closedOn ? `${r.statusName} (${this.closedText(r)})` : r.statusName,
        this.owner(r), round(r.days), r.tatDays, r.lateDays === null ? null : round(r.lateDays)]),
    };
    this.exporting.set(true);
    try {
      await this.tables.xlsx(`tat-cases-${formatDate(new Date(), 'yyyy-MM-dd', 'en-US')}`, [sheet]);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }
}

function round(n: number): number {
  return Math.round(n * 10) / 10;
}
