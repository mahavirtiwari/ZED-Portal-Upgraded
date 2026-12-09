import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { ExportSheet, TableExport } from '../table-export';
import { FIN_DASHBOARD_API, FinCaseRow, FinCasesResponse, finAmount, finAmountText, finKindName, finUnitName } from './financial-dashboard.api';

/**
 * 2026-12-09 (approved Financial dashboard): the cases behind a figure, in the History-style right panel (side-drawer.ts): ZED ID,
 * unit, module, level or scheme, state and district, date, amount and status (a payout's agency or consultant organisation unless
 * the login hides names), largest first, with an Excel export of the rows shown (amounts in rupees).
 */
@Component({
  selector: 'zed-fin-cases-drawer',
  imports: [SideDrawer, TextPipe],
  template: `
    <zed-side-drawer id="fin-cases" [wide]="true" [title]="title()" [subtitle]="subtitle()" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (loading()) {
        <p class="fc-none">{{ 'Loading the cases…' | t: 'staff.finDashboard.cases.loading' }}</p>
      } @else if (data(); as d) {
        <div class="table-responsive">
          <table class="table table-zed fc-table">
            <thead><tr>
              <th>{{ 'ZED ID' | t: 'staff.finDashboard.cases.column.zedId' }}</th>
              <th>{{ 'Unit' | t: 'staff.finDashboard.cases.column.unit' }}</th>
              <th>{{ 'Module' | t: 'staff.finDashboard.cases.column.module' }}</th>
              <th>{{ 'Level / scheme' | t: 'staff.finDashboard.cases.column.level' }}</th>
              <th>{{ 'State' | t: 'staff.finDashboard.cases.column.state' }}</th>
              <th>{{ 'Date' | t: 'staff.finDashboard.cases.column.date' }}</th>
              <th class="num">{{ 'Amount ({unit})' | t: 'staff.finDashboard.cases.column.amount' : { unit: unitName() } }}</th>
              <th>{{ 'Status' | t: 'staff.finDashboard.cases.column.status' }}</th>
              @if (parties()) { <th>{{ 'Agency / organisation' | t: 'staff.finDashboard.cases.column.party' }}</th> }
            </tr></thead>
            <tbody>
              @for (r of d.rows; track $index) {
                <tr [attr.data-zed]="r.zedId">
                  <td><b>{{ r.zedId }}</b></td>
                  <td>{{ r.unit || '–' }}</td>
                  <td>{{ r.module }}@if (r.milestone) { <small class="sub">{{ 'Milestone {n}' | t: 'staff.finDashboard.cases.milestone' : { n: r.milestone } }}</small> }</td>
                  <td>{{ levelOf(r) || '–' }}</td>
                  <td>{{ r.state }}@if (r.district) { <small class="sub">{{ r.district }}</small> }</td>
                  <td class="nowrap">{{ date(r.date) }}</td>
                  <td class="num">{{ amount(r.amount) }}</td>
                  <td>{{ r.status }}</td>
                  @if (parties()) { <td>{{ r.party || '–' }}</td> }
                </tr>
              } @empty {
                <tr><td [attr.colspan]="parties() ? 9 : 8"><div class="no-data">{{ 'No cases' | t: 'staff.finDashboard.cases.empty' }}</div></td></tr>
              }
            </tbody>
          </table>
        </div>
      }
      <div drawer-foot class="fc-foot">
        <span class="fc-count">@if (data(); as d) { {{ countText(d) }} }</span>
        <button type="button" class="btn btn-primary" [disabled]="!data()?.rows?.length || exporting()" (click)="export()">
          {{ exporting() ? ('Exporting…' | t: 'staff.finDashboard.cases.exporting') : ('Export to Excel' | t: 'staff.finDashboard.cases.export') }}
        </button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .fc-none { padding: 24px; text-align: center; color: #6b7f80; }
    .fc-table { margin: 0; font-size: 12.5px; }
    .fc-table td, .fc-table th { padding: 7px 8px; vertical-align: top; overflow-wrap: anywhere; }
    .fc-table .num { text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; }
    .fc-table .nowrap { white-space: nowrap; }
    .fc-table .sub { display: block; color: #6f8487; font-size: 11.5px; }
    .fc-foot { width: 100%; align-items: center; }
    .fc-count { font-size: 12.5px; color: #3d5559; }
  `,
})
export class FinCasesDrawer {
  private readonly http = inject(HttpClient);
  private readonly tables = inject(TableExport);

  readonly title = input.required<string>();
  readonly subtitle = input('');
  /** The page's filters and the pick (FinancialDashboardController.Cases). */
  readonly query = input.required<Record<string, string>>();
  /** The Admin's unit (lakh / crore / rupees). */
  readonly unit = input('lakh');
  readonly closed = output<void>();

  protected readonly data = signal<FinCasesResponse | null>(null);
  protected readonly loading = signal(false);
  protected readonly exporting = signal(false);
  protected readonly error = signal('');

  protected readonly unitName = computed(() => finUnitName(this.unit()));
  /** The agency / organisation column: payouts listed and names not hidden. */
  protected readonly parties = computed(() => !!this.data() && !this.data()!.hideNames && this.data()!.rows.some((r) => r.kind === 'payout'));

  constructor() {
    effect(() => void this.load(this.query()));
  }

  private async load(query: Record<string, string>): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.data.set(await firstValueFrom(this.http.get<FinCasesResponse>(`${FIN_DASHBOARD_API}/cases`, { params: query })));
    } catch (err) {
      this.data.set(null);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected amount(rupees: number): string {
    return finAmount(rupees, this.unit());
  }

  /** The scheme of an incentive, else the level (the reimbursements' scheme codes are internal). */
  protected levelOf(r: FinCaseRow): string | null {
    return r.kind === 'incentive' ? (r.scheme || r.level) : (r.level || r.scheme);
  }

  protected date(value: string | null): string {
    return value ? formatDate(value, 'd MMM yyyy', 'en-US') : '–';
  }

  protected countText(d: FinCasesResponse): string {
    const sum = finAmountText(d.sum, this.unit());
    return d.shown < d.total
      ? t('staff.finDashboard.cases.countCut', 'Showing the {shown} largest of {total} cases · {sum}', { shown: d.shown, total: d.total, sum })
      : t('staff.finDashboard.cases.count', '{total} cases · {sum}', { total: d.total, sum });
  }

  protected async export(): Promise<void> {
    const d = this.data();
    if (!d) return;
    const columns = [
      t('staff.finDashboard.cases.column.zedId', 'ZED ID'), t('staff.finDashboard.cases.column.unit', 'Unit'),
      t('staff.finDashboard.cases.column.module', 'Module'), t('staff.finDashboard.cases.column.kind', 'Type'),
      t('staff.finDashboard.cases.column.level', 'Level / scheme'), t('staff.finDashboard.cases.column.state', 'State'),
      t('staff.finDashboard.cases.column.district', 'District'), t('staff.finDashboard.cases.column.date', 'Date'),
      t('staff.finDashboard.cases.column.amountRupees', 'Amount (Rs.)'), t('staff.finDashboard.cases.column.sanctioned', 'Sanctioned (Rs.)'),
      t('staff.finDashboard.cases.column.paid', 'Paid (Rs.)'), t('staff.finDashboard.cases.column.status', 'Status'),
    ];
    const parties = this.parties();
    if (parties) columns.push(t('staff.finDashboard.cases.column.party', 'Agency / organisation'));
    const sheet: ExportSheet = {
      name: t('staff.finDashboard.cases.sheet', 'Cases'),
      columns,
      rows: d.rows.map((r: FinCaseRow) => [r.zedId, r.unit, r.milestone ? `${r.module} (M${r.milestone})` : r.module, finKindName(r.kind), this.levelOf(r),
        r.state, r.district, r.date ? formatDate(r.date, 'yyyy-MM-dd', 'en-US') : null, r.amount, r.sanctioned, r.paid, r.status, ...(parties ? [r.party] : [])]),
    };
    this.exporting.set(true);
    try {
      await this.tables.xlsx(`financial-cases-${formatDate(new Date(), 'yyyy-MM-dd', 'en-US')}`, [sheet]);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.exporting.set(false);
    }
  }
}
