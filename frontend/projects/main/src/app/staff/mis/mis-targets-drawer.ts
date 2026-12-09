import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ConfirmService } from '../confirm-dialog';
import { SideDrawer } from '../side-drawer';
import { MIS_TARGETS_API, MisOption, MisPeriodType, fyLabel, misAmount, misMonths, misQuarters, misYearOf } from './mis.api';

/** GET api/staff/mis-targets/targets/{id}?fy= (MisTargetsController.TargetsView). */
export interface MisTargetState { stateCode: string; stateName: string; split: MisPeriodType; values: number[]; year: number }
export interface MisTargetsView { indicatorId: number; fyStart: number; targetScope: string; states: MisTargetState[] }

/**
 * 2026-12-03 (approved MIS module): an indicator's targets of a financial year (April–March) in the right panel: national, or one per
 * state, each for the year or split into its quarters or months (without a split the year is spread evenly). Saving a state's target
 * replaces it; removing it leaves the state without one.
 */
@Component({
  selector: 'zed-mis-targets-drawer',
  imports: [SideDrawer, TextPipe, FormsModule],
  template: `
    <zed-side-drawer id="mis-targets" [title]="name()" [subtitle]="'Targets' | t: 'staff.mis.targets.drawerSubtitle'" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
      <div class="mt-row">
        <label class="form-label" for="mt-fy">{{ 'Financial year' | t: 'staff.mis.filter.year' }}</label>
        <select id="mt-fy" class="form-select" [ngModel]="fy()" (ngModelChange)="fy.set(+$event)">
          @for (y of fys(); track y) { <option [value]="y">{{ fyText(y) }}</option> }
        </select>
      </div>
      <table class="table table-zed mt-table">
        <thead><tr>
          <th>{{ perState() ? ('State' | t: 'staff.mis.column.state') : ('Scope' | t: 'staff.mis.targets.scopeColumn') }}</th>
          <th>{{ 'Split' | t: 'staff.mis.targets.splitColumn' }}</th>
          <th class="num">{{ 'Year' | t: 'staff.mis.targets.yearColumn' }}</th>
          <th></th>
        </tr></thead>
        <tbody>
          @for (s of view()?.states ?? []; track s.stateCode) {
            <tr [attr.data-target]="s.stateCode || 'national'">
              <td>{{ s.stateName }}</td>
              <td>{{ splitText(s.split) }}</td>
              <td class="num">{{ amount(s.year, unit()) }}</td>
              <td class="mt-actions">
                <button type="button" class="mt-link" (click)="edit(s)">{{ 'Change' | t: 'staff.mis.targets.changeButton' }}</button>
                <button type="button" class="mt-link bad" [disabled]="busy()" (click)="remove(s)">{{ 'Remove' | t: 'staff.mis.targets.removeButton' }}</button>
              </td>
            </tr>
          } @empty {
            <tr><td colspan="4"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.mis.targets.loading') : ('No target set for this year' | t: 'staff.mis.targets.none') }}</div></td></tr>
          }
        </tbody>
      </table>

      <form class="mt-form" (ngSubmit)="save()">
        <h4>{{ 'Set a target' | t: 'staff.mis.targets.formHeading' }}</h4>
        @if (perState()) {
          <label class="form-label" for="mt-state">{{ 'State' | t: 'staff.mis.column.state' }}</label>
          <select id="mt-state" class="form-select" name="mt-state" [(ngModel)]="state">
            <option value="">{{ 'Choose the state' | t: 'staff.mis.entries.chooseState' }}</option>
            @for (s of states(); track s.code) { <option [value]="s.code">{{ s.name }}</option> }
          </select>
        }
        <span class="form-label">{{ 'Split' | t: 'staff.mis.targets.splitColumn' }}</span>
        <div class="mt-splits" role="radiogroup">
          @for (sp of splits; track sp) {
            <label><input type="radio" name="mt-split" [value]="sp" [checked]="split() === sp" (change)="setSplit(sp)" /> {{ splitText(sp) }}</label>
          }
        </div>
        <div class="mt-values">
          @for (l of labels(); track $index) {
            <div>
              <label class="form-label" [for]="'mt-v' + $index">{{ l }}</label>
              <input class="form-control" type="number" min="0" step="0.01" [id]="'mt-v' + $index" [name]="'mt-v' + $index" [(ngModel)]="values[$index]" />
            </div>
          }
        </div>
        <p class="mt-hint">{{ aggregate() === 'Sum' ? ('Year total: {total}' | t: 'staff.mis.targets.total' : { total: amount(total(), unit()) })
          : aggregate() === 'Ratio' ? ('Year (the average of the periods): {total}' | t: 'staff.mis.targets.totalAverage' : { total: amount(total(), unit()) })
          : ('Year (the last period): {total}' | t: 'staff.mis.targets.totalLatest' : { total: amount(total(), unit()) }) }}</p>
        <div class="mt-save"><button type="submit" class="btn btn-primary" [disabled]="busy() || (perState() && !state)">{{ 'Save target' | t: 'staff.mis.targets.saveButton' }}</button></div>
      </form>
    </zed-side-drawer>
  `,
  styles: `
    .mt-row { max-width: 240px; margin-bottom: 12px; }
    .form-label { display: block; margin: 8px 0 4px; font-size: 11.5px; font-weight: 600; color: #6f8487; }
    .form-select, .form-control { font-size: 13px; }
    .mt-table { font-size: 12.5px; }
    .mt-table td, .mt-table th { padding: 6px 8px; overflow-wrap: anywhere; }
    .mt-table .num { text-align: right; white-space: nowrap; }
    .mt-actions { display: flex; flex-wrap: wrap; gap: 4px 10px; }
    .mt-link { border: 0; background: none; padding: 0; font-weight: 700; color: #24666b; }
    .mt-link.bad { color: #b3261e; }
    .mt-form { padding: 12px; border: 1px solid #dde7e8; border-radius: 12px; background: #f7fbfb; }
    .mt-form h4 { margin: 0 0 4px; font-size: 15px; font-weight: 700; color: #17373b; }
    .mt-splits { display: flex; flex-wrap: wrap; gap: 6px 16px; font-size: 13px; }
    .mt-values { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 0 10px; }
    .mt-hint { margin: 10px 0 0; font-size: 12.5px; color: #3d5559; }
    .mt-save { display: flex; justify-content: flex-end; margin-top: 10px; }
  `,
})
export class MisTargetsDrawer {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);

  readonly indicatorId = input.required<number>();
  readonly name = input.required<string>();
  readonly unit = input('Count');
  /** 'National' or 'State'. */
  readonly targetScope = input('National');
  /** 2026-12-09: how its periods add up ("Sum"; "Ratio" averages them, "Latest" takes the last). */
  readonly aggregate = input('Sum');
  readonly fys = input<number[]>([]);
  readonly startFy = input.required<number>();
  readonly states = input<MisOption[]>([]);
  readonly closed = output<void>();
  readonly changed = output<void>();

  protected readonly fy = signal(0);
  protected readonly view = signal<MisTargetsView | null>(null);
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly split = signal<MisPeriodType>('Year');
  protected readonly splits: MisPeriodType[] = ['Year', 'Quarter', 'Month'];
  protected state = '';
  protected values: (number | null)[] = [null];

  protected readonly amount = misAmount;
  protected readonly fyText = fyLabel;
  protected readonly perState = computed(() => this.targetScope() === 'State');
  protected readonly labels = computed(() =>
    this.split() === 'Quarter' ? misQuarters(this.fy()).map((q) => q.label)
      : this.split() === 'Month' ? misMonths(this.fy()).map((m) => m.label) : [fyLabel(this.fy())]);
  /** Recomputed from the inputs on each change detection. */
  protected total(): number {
    return misYearOf(this.aggregate(), this.values.map((v) => Number(v) || 0));
  }

  constructor() {
    effect(() => this.fy.set(this.startFy()));
    effect(() => {
      const fy = this.fy();
      if (fy) void this.load(this.indicatorId(), fy);
    });
  }

  private async load(id: number, fy: number): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      this.view.set(await firstValueFrom(this.http.get<MisTargetsView>(`${MIS_TARGETS_API}/targets/${id}`, { params: { fy: String(fy) } })));
    } catch (err) {
      this.view.set(null);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected splitText(split: string): string {
    return split === 'Quarter' ? t('staff.mis.targets.split.quarter', 'By quarter')
      : split === 'Month' ? t('staff.mis.targets.split.month', 'By month') : t('staff.mis.targets.split.year', 'For the year');
  }

  protected setSplit(split: MisPeriodType): void {
    this.split.set(split);
    this.values = Array.from({ length: split === 'Quarter' ? 4 : split === 'Month' ? 12 : 1 }, () => null);
  }

  protected edit(s: MisTargetState): void {
    this.state = s.stateCode;
    this.split.set(s.split);
    this.values = [...s.values];
  }

  protected async save(): Promise<void> {
    if (this.values.some((v) => v === null || v === undefined || (v as unknown) === '' || Number(v) < 0)) {
      this.error.set(t('staff.mis.targets.valuesRequired', 'Please enter every target (0 or more).'));
      return;
    }
    await this.put(this.perState() ? this.state : '', this.split(), this.values.map((v) => Number(v)));
  }

  protected async remove(s: MisTargetState): Promise<void> {
    if (!(await this.confirms.ask({
      title: t('staff.mis.targets.removeTitle', 'Remove This Target?'),
      message: t('staff.mis.targets.removeMessage', 'The {fy} target of {scope} is removed.', { fy: fyLabel(this.fy()), scope: s.stateName }),
      confirmLabel: t('staff.mis.targets.removeButton', 'Remove'), danger: true,
    }))) return;
    await this.put(s.stateCode, s.split, []);
  }

  private async put(stateCode: string, split: MisPeriodType, values: number[]): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(`${MIS_TARGETS_API}/targets/${this.indicatorId()}`,
        { fyStart: this.fy(), stateCode: stateCode || null, split, values }));
      this.success.set(r.message);
      this.changed.emit();
      await this.load(this.indicatorId(), this.fy());
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
