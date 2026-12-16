import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { FIN_DASHBOARD_API, FIN_DASHBOARD_ROUTE, finKindName, finUnitName } from '../financial-dashboard/financial-dashboard.api';

/** GET api/staff/financial-dashboard/settings (FinancialDashboardController.Settings). */
export interface FinModuleItem { key: string; kind: string; defaultLabel: string; label: string | null; on: boolean; amounts: string[]; choices: string[]; order: number }
export interface FinSettingsResponse {
  modules: FinModuleItem[];
  panels: { key: string; on: boolean }[];
  unit: string;
  period: string;
  paidWhen: string;
  units: string[];
  periods: string[];
  paidWhens: string[];
}

/** One module as edited (the label as typed). */
interface Row { key: string; kind: string; defaultLabel: string; label: string; on: boolean; amounts: string[]; choices: string[] }

/**
 * 2026-12-09 (approved Financial dashboard): Admin → Settings → Financial dashboard. The modules (fee subsidies of the three portals,
 * the reimbursements, each incentive scheme, the agency and consultant payouts — off at the start): on or off, the label shown, the
 * amounts counted, the order; which cards and charts the dashboard shows; the amount unit, the default period and when an amount counts
 * as paid. Kept in dbo.V4Settings of the main portal.
 */
@Component({
  selector: 'zed-staff-financial-dashboard-settings',
  imports: [FormsModule, TextPipe, RouterLink],
  template: `
    <div class="page-head">
      <div>
        <h3 class="registration-title">{{ 'Financial dashboard settings' | t: 'staff.finSettings.title' }}</h3>
        <p class="page-sub">{{ 'What the Financial dashboard shows: the modules and their amounts, the cards and charts, the unit and the default period.' | t: 'staff.finSettings.sub' }}</p>
      </div>
      <a class="btn btn-primary" [routerLink]="dashboardRoute">{{ 'Open the dashboard' | t: 'staff.finSettings.openButton' }}</a>
    </div>
    @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
    @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }

    @if (settings(); as s) {
      <section class="zed-card fs-card">
        <h5 class="card-title">{{ 'Modules' | t: 'staff.finSettings.modules.title' }}</h5>
        <p class="fs-note">{{ 'Switch a module on or off, change the label shown on the dashboard and tick the amounts it counts. Use the arrows to change the order.' | t: 'staff.finSettings.modules.note' }}</p>
        <div class="table-responsive">
          <table class="table table-zed fs-table">
            <thead><tr>
              <th>{{ 'Order' | t: 'staff.finSettings.column.order' }}</th>
              <th>{{ 'On' | t: 'staff.finSettings.column.on' }}</th>
              <th>{{ 'Label' | t: 'staff.finSettings.column.label' }}</th>
              <th>{{ 'Type' | t: 'staff.finSettings.column.kind' }}</th>
              <th>{{ 'Amounts counted' | t: 'staff.finSettings.column.amounts' }}</th>
            </tr></thead>
            <tbody>
              @for (r of rows(); track r.key; let i = $index, last = $last) {
                <tr [attr.data-module]="r.key" [class.off]="!r.on">
                  <td class="fs-order">
                    <button type="button" class="fs-move" [disabled]="i === 0" (click)="move(i, -1)" [attr.aria-label]="'Move up: {module}' | t: 'staff.finSettings.moveUp' : { module: shown(r) }">▲</button>
                    <button type="button" class="fs-move" [disabled]="last" (click)="move(i, 1)" [attr.aria-label]="'Move down: {module}' | t: 'staff.finSettings.moveDown' : { module: shown(r) }">▼</button>
                  </td>
                  <td>
                    <input type="checkbox" class="form-check-input" [id]="'fs-on-' + i" [ngModel]="r.on" (ngModelChange)="edit(i, { on: $event })"
                           [attr.aria-label]="'Show {module}' | t: 'staff.finSettings.onAria' : { module: shown(r) }" />
                  </td>
                  <td class="fs-label">
                    <input type="text" class="form-control" maxlength="60" [ngModel]="r.label" (ngModelChange)="edit(i, { label: $event })" [placeholder]="r.defaultLabel"
                           [attr.aria-label]="'Label of {module}' | t: 'staff.finSettings.labelAria' : { module: r.defaultLabel }" />
                    @if (r.label.trim() && r.label.trim() !== r.defaultLabel) { <small class="fs-sub">{{ 'Standard: {label}' | t: 'staff.finSettings.standardLabel' : { label: r.defaultLabel } }}</small> }
                  </td>
                  <td>{{ kindName(r.kind) }}</td>
                  <td class="fs-amounts">
                    @for (a of r.choices; track a) {
                      <label class="fs-tick">
                        <input type="checkbox" class="form-check-input" [ngModel]="r.amounts.includes(a)" (ngModelChange)="tick(i, a, $event)" [attr.data-amount]="a" />
                        {{ amountName(a) }}
                      </label>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      </section>

      <section class="zed-card fs-card">
        <h5 class="card-title">{{ 'Cards and charts' | t: 'staff.finSettings.panels.title' }}</h5>
        <div class="fs-panels">
          @for (p of panels(); track p.key) {
            <label class="fs-tick" [attr.data-panel]="p.key">
              <input type="checkbox" class="form-check-input" [ngModel]="p.on" (ngModelChange)="togglePanel(p.key, $event)" />
              {{ panelName(p.key) }}
            </label>
          }
        </div>
      </section>

      <section class="zed-card fs-card">
        <h5 class="card-title">{{ 'Defaults' | t: 'staff.finSettings.defaults.title' }}</h5>
        <div class="row g-3">
          <div class="col-md-4">
            <label class="form-label" for="fs-unit">{{ 'Amount unit' | t: 'staff.finSettings.unit' }}</label>
            <select id="fs-unit" class="form-select" [ngModel]="unit()" (ngModelChange)="unit.set($event); dirty.set(true)">
              @for (u of s.units; track u) { <option [value]="u">{{ unitName(u) }}</option> }
            </select>
          </div>
          <div class="col-md-4">
            <label class="form-label" for="fs-period">{{ 'Period shown first' | t: 'staff.finSettings.period' }}</label>
            <select id="fs-period" class="form-select" [ngModel]="period()" (ngModelChange)="period.set($event); dirty.set(true)">
              @for (p of s.periods; track p) { <option [value]="p">{{ periodName(p) }}</option> }
            </select>
          </div>
          <div class="col-md-4">
            <label class="form-label" for="fs-paid">{{ 'An amount counts as paid' | t: 'staff.finSettings.paidWhen' }}</label>
            <select id="fs-paid" class="form-select" [ngModel]="paidWhen()" (ngModelChange)="paidWhen.set($event); dirty.set(true)">
              @for (p of s.paidWhens; track p) { <option [value]="p">{{ paidWhenName(p) }}</option> }
            </select>
          </div>
        </div>
        <p class="fs-note fs-gap">{{ 'Fee subsidies are counted when the fee is paid: the fee less what the unit paid (the state share apart). Pending is sanctioned and not paid yet.' | t: 'staff.finSettings.note' }}</p>
        <div class="form-actions">
          <button type="button" class="btn btn-secondary" [disabled]="busy() || !dirty()" (click)="load()">{{ 'Undo changes' | t: 'staff.finSettings.undoButton' }}</button>
          <button type="button" class="btn btn-primary" [disabled]="busy() || !dirty()" (click)="save()" data-save>{{ 'Save' | t: 'staff.finSettings.saveButton' }}</button>
        </div>
      </section>
    } @else if (busy()) {
      <p class="fs-note">{{ 'Loading…' | t: 'staff.finSettings.loading' }}</p>
    }
  `,
  styles: `
    .page-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-start; gap: 10px; }
    .fs-card { margin-bottom: 18px; }
    .fs-note { margin: 0 0 12px; color: #4f6669; font-size: 13px; }
    .fs-gap { margin: 14px 0 0; }
    .fs-table { margin: 0; font-size: 13px; }
    .fs-table td, .fs-table th { vertical-align: middle; overflow-wrap: anywhere; }
    .fs-table tr.off td { color: #6f8487; }
    .fs-order { white-space: nowrap; }
    .fs-move { border: 1px solid #b9cdcf; background: #fff; border-radius: 6px; width: 28px; height: 28px; margin-right: 4px; font-size: 11px; color: var(--zt-dark); }
    .fs-move:disabled { color: #b9c6c7; }
    .fs-label { min-width: 350px; }
    .fs-label input { width: 100%; }
    .fs-sub { display: block; margin-top: 3px; font-size: 11.5px; color: #6f8487; }
    .fs-amounts { min-width: 200px; }
    .fs-tick { display: inline-flex; align-items: center; gap: 6px; margin: 2px 14px 2px 0; font-size: 13px; }
    .fs-panels { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 6px 14px; }
    .form-actions { display: flex; justify-content: flex-end; gap: 10px; margin-top: 16px; }
  `,
})
export class FinancialDashboardSettingsPage {
  private readonly http = inject(HttpClient);
  protected readonly dashboardRoute = FIN_DASHBOARD_ROUTE;

  protected readonly settings = signal<FinSettingsResponse | null>(null);
  protected readonly rows = signal<Row[]>([]);
  protected readonly panels = signal<{ key: string; on: boolean }[]>([]);
  protected readonly unit = signal('lakh');
  protected readonly period = signal('current-fy');
  protected readonly paidWhen = signal('status');
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');

  protected readonly kindName = finKindName;
  protected readonly unitName = finUnitName;

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const s = await firstValueFrom(this.http.get<FinSettingsResponse>(`${FIN_DASHBOARD_API}/settings`));
      this.settings.set(s);
      this.rows.set([...s.modules].sort((a, b) => a.order - b.order).map((m) => ({
        key: m.key, kind: m.kind, defaultLabel: m.defaultLabel, label: m.label ?? '', on: m.on, amounts: [...m.amounts], choices: m.choices,
      })));
      this.panels.set(s.panels.map((p) => ({ ...p })));
      this.unit.set(s.unit);
      this.period.set(s.period);
      this.paidWhen.set(s.paidWhen);
      this.dirty.set(false);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected shown(r: Row): string {
    return r.label.trim() || r.defaultLabel;
  }

  protected edit(i: number, change: Partial<Row>): void {
    this.rows.update((rows) => rows.map((r, j) => (j === i ? { ...r, ...change } : r)));
    this.dirty.set(true);
    this.success.set('');
  }

  protected tick(i: number, amount: string, on: boolean): void {
    const r = this.rows()[i];
    const amounts = on ? r.choices.filter((c) => c === amount || r.amounts.includes(c)) : r.amounts.filter((a) => a !== amount);
    this.edit(i, { amounts });
  }

  protected move(i: number, by: number): void {
    const rows = [...this.rows()];
    const j = i + by;
    if (j < 0 || j >= rows.length) return;
    [rows[i], rows[j]] = [rows[j], rows[i]];
    this.rows.set(rows);
    this.dirty.set(true);
    this.success.set('');
  }

  protected togglePanel(key: string, on: boolean): void {
    this.panels.update((ps) => ps.map((p) => (p.key === key ? { ...p, on } : p)));
    this.dirty.set(true);
    this.success.set('');
  }

  protected async save(): Promise<void> {
    this.error.set('');
    this.success.set('');
    const missing = this.rows().find((r) => r.on && r.amounts.length === 0);
    if (missing) {
      this.error.set(t('staff.finSettings.needAmount', 'Tick at least one amount for {module}, or switch it off.', { module: this.shown(missing) }));
      return;
    }
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.http.put<MessageResponse>(`${FIN_DASHBOARD_API}/settings`, {
        modules: this.rows().map((r) => ({ key: r.key, on: r.on, label: r.label.trim() || null, amounts: r.amounts })),
        panels: this.panels().filter((p) => p.on).map((p) => p.key),
        unit: this.unit(), period: this.period(), paidWhen: this.paidWhen(),
      }));
      await this.load();
      this.success.set(res.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected amountName(a: string): string {
    switch (a) {
      case 'govt': return t('staff.finSettings.amount.govt', 'Government of India share');
      case 'state': return t('staff.finSettings.amount.state', 'State share');
      case 'sanctioned': return t('staff.finSettings.amount.sanctioned', 'Sanctioned');
      case 'paid': return t('staff.finSettings.amount.paid', 'Paid');
      case 'pending': return t('staff.finSettings.amount.pending', 'Pending');
      default: return a;
    }
  }

  protected panelName(key: string): string {
    switch (key) {
      case 'card-total': return t('staff.finSettings.panel.cardTotal', 'Card: Total government support');
      case 'card-subsidies': return t('staff.finSettings.panel.cardSubsidies', 'Card: Fee subsidies');
      case 'card-reimbursements': return t('staff.finSettings.panel.cardReimbursements', 'Card: Reimbursements');
      case 'card-incentives': return t('staff.finSettings.panel.cardIncentives', 'Card: Incentives');
      case 'card-pending': return t('staff.finSettings.panel.cardPending', 'Card: Pending payouts');
      case 'chart-modules': return t('staff.finSettings.panel.chartModules', 'Chart: Module wise');
      case 'chart-months': return t('staff.finSettings.panel.chartMonths', 'Chart: Month by month');
      case 'chart-states': return t('staff.finSettings.panel.chartStates', 'Chart: Top states and the state table');
      case 'chart-ageing': return t('staff.finSettings.panel.chartAgeing', 'Chart: Pending payouts by age');
      default: return key;
    }
  }

  protected periodName(p: string): string {
    switch (p) {
      case 'previous-fy': return t('staff.finSettings.periodOption.previous', 'Previous financial year');
      case 'all': return t('staff.finSettings.periodOption.all', 'All years');
      default: return t('staff.finSettings.periodOption.current', 'Current financial year');
    }
  }

  protected paidWhenName(p: string): string {
    return p === 'reference'
      ? t('staff.finSettings.paidWhenOption.reference', 'When marked paid and the payment reference is recorded')
      : t('staff.finSettings.paidWhenOption.status', 'When marked paid');
  }
}
