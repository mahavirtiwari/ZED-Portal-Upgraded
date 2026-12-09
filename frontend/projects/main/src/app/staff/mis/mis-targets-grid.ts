import { HttpClient } from '@angular/common/http';
import { Component, ElementRef, computed, effect, inject, input, model, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ConfirmService } from '../confirm-dialog';
import {
  MIS_TARGETS_API, MisGridResponse, MisGridRow, MisOption, MisPeriodType, directionText, fyLabel, misAmount, misMonths, misYearOf, unitText,
} from './mis.api';

/** A grid row with its cells as typed (strings: an empty cell is no value) and the cells it started with. */
interface GridLine { row: MisGridRow; cells: string[]; start: string }

/**
 * 2026-12-09 (MIS improvements): MIS Targets → "Targets grid": every active indicator's target of a financial year in one table, under
 * its goal, for all India (the national indicators) or a state (the state-wise ones); the year, its quarters or its months, as the
 * split picked. Only the rows changed are saved, all of them or none (PUT api/staff/mis-targets/grid). A row emptied removes its
 * target. A share, an average or a level ("Ratio" / "Latest") keeps its value per period: its year is the average or the last one.
 */
@Component({
  selector: 'zed-mis-targets-grid',
  imports: [TextPipe, FormsModule],
  template: `
    <section class="mt-box" data-grid>
      <div class="tg-head">
        <h3>{{ 'Targets grid' | t: 'staff.mis.grid.heading' }}</h3>
        <div class="tg-filters">
          <div>
            <label class="form-label" for="tg-fy">{{ 'Financial year' | t: 'staff.mis.filter.year' }}</label>
            <select id="tg-fy" class="form-select" [ngModel]="fy()" (ngModelChange)="pickFy(+$event)">
              @for (y of fys(); track y) { <option [value]="y">{{ fyText(y) }}</option> }
            </select>
          </div>
          <div>
            <label class="form-label" for="tg-state">{{ 'State' | t: 'staff.mis.filter.state' }}</label>
            <select id="tg-state" class="form-select" [ngModel]="state()" (ngModelChange)="pickState($event)">
              <option value="">{{ 'All India (national targets)' | t: 'staff.mis.grid.national' }}</option>
              @for (s of states(); track s.code) { <option [value]="s.code">{{ s.name }}</option> }
            </select>
          </div>
          <div>
            <span class="form-label">{{ 'Split' | t: 'staff.mis.targets.splitColumn' }}</span>
            <div class="tg-splits" role="radiogroup">
              @for (sp of splits; track sp) {
                <label><input type="radio" name="tg-split" [value]="sp" [checked]="split() === sp" (change)="pickSplit(sp)" /> {{ splitText(sp) }}</label>
              }
            </div>
          </div>
          <button type="button" class="btn btn-primary tg-save" [disabled]="busy() || !changed().length" (click)="save()">
            {{ changed().length ? ('Save {n} changed' | t: 'staff.mis.grid.saveCount' : { n: changed().length }) : ('Save' | t: 'staff.mis.grid.save') }}</button>
        </div>
      </div>
      <p class="mt-muted">{{ 'National indicators are set with All India chosen, state-wise ones with their state chosen; the other rows are shown for reference. Empty a row to remove its target.' | t: 'staff.mis.grid.hint' }}</p>
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
      <table class="table table-zed tg-table" [class.months]="split() === 'Month'">
        <thead><tr>
          <th class="tg-name">{{ 'Indicator' | t: 'staff.mis.column.indicator' }}</th>
          <th class="num">{{ 'Year' | t: 'staff.mis.targets.yearColumn' }}</th>
          @if (split() !== 'Year') { @for (c of columns(); track $index) { <th class="num">{{ c }}</th> } }
        </tr></thead>
        <tbody>
          @for (g of byGoal(); track g.goalId) {
            <tr class="goal"><td [attr.colspan]="2 + (split() === 'Year' ? 0 : columns().length)">{{ g.goalName }}</td></tr>
            @for (l of g.lines; track l.row.indicatorId) {
              <tr [attr.data-row]="l.row.code" [class.off]="!l.row.editable" [class.dirty]="isChanged(l)">
                <td class="tg-name">{{ l.row.name }}<small class="sub">{{ unitText(l.row.unit) }} · {{ directionText(l.row.direction) }}@if (!l.row.editable) { · {{ readOnlyText(l.row) }} }</small></td>
                @if (!l.row.editable) {
                  <td class="num">{{ amount(l.row.year, l.row.unit) }}</td>
                  @if (split() !== 'Year') { <td [attr.colspan]="columns().length"></td> }
                } @else if (split() === 'Year') {
                  <td class="num"><input class="form-control tg-in" type="number" min="0" step="0.01" [attr.aria-label]="l.row.name + ' ' + fyText(fy())" [(ngModel)]="l.cells[0]" (ngModelChange)="touch()" /></td>
                } @else {
                  <td class="num tg-year">{{ yearText(l) }}</td>
                  @for (c of columns(); track $index) {
                    <td class="num"><input class="form-control tg-in" type="number" min="0" step="0.01" [attr.aria-label]="l.row.name + ' ' + c" [(ngModel)]="l.cells[$index]" (ngModelChange)="touch()" /></td>
                  }
                }
              </tr>
            }
          } @empty {
            <tr><td [attr.colspan]="2 + (split() === 'Year' ? 0 : columns().length)"><div class="no-data">{{ loading() ? ('Loading…' | t: 'staff.mis.targets.loading') : ('No active indicators' | t: 'staff.mis.grid.none') }}</div></td></tr>
          }
        </tbody>
      </table>
    </section>
  `,
  styles: `
    :host { display: block; }
    .mt-box { display: block; background: #fff; border: 1px solid #dde7e8; border-radius: 14px; box-shadow: 0 3px 10px rgba(16, 61, 64, .06); padding: 12px 18px 16px; margin-bottom: 18px; min-width: 0; }
    h3 { font-size: 15.5px; font-weight: 700; color: #17373b; }
    .mt-muted { margin: 6px 0 10px; font-size: 12.5px; color: #6f8487; }
    .form-label { display: block; margin: 0 0 4px; font-size: 11.5px; font-weight: 600; color: #6f8487; }
    .sub { display: block; font-size: 11px; color: #6f8487; }
    .tg-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: flex-end; gap: 10px; margin-bottom: 6px; }
    .tg-head h3 { margin: 0; }
    .tg-filters { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 10px 14px; }
    .tg-filters .form-select { min-width: 170px; font-size: 13px; }
    .tg-splits { display: flex; flex-wrap: wrap; gap: 4px 14px; font-size: 13px; padding: 6px 0; }
    .tg-save { height: 36px; }
    .tg-table { table-layout: fixed; width: 100%; margin: 0; font-size: 12.5px; }
    .tg-table td, .tg-table th { padding: 5px 4px; vertical-align: middle; overflow-wrap: anywhere; }
    .tg-table .tg-name { width: 26%; }
    .tg-table.months .tg-name { width: 19%; }
    .tg-table .num { text-align: right; }
    .tg-table tr.goal td { background: #f2f7f7; font-size: 11.5px; font-weight: 800; letter-spacing: .6px; text-transform: uppercase; color: #24666b; }
    .tg-table tr.off td { color: #6f8487; background: #fafcfc; }
    .tg-table tr.dirty td { background: #fff8e6; }
    .tg-in { width: 100%; min-width: 0; padding: 3px 5px; font-size: 12px; text-align: right; }
    .tg-year { font-weight: 700; color: #17373b; }
  `,
})
export class MisTargetsGrid {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly fys = input<number[]>([]);
  readonly states = input<MisOption[]>([]);
  /** The financial year shown (shared with the page's setup checklist). */
  readonly fy = model.required<number>();
  /** Targets were saved (the page reloads its checklist). */
  readonly saved = output<void>();

  protected readonly state = signal('');
  protected readonly split = signal<MisPeriodType>('Year');
  protected readonly splits: MisPeriodType[] = ['Year', 'Quarter', 'Month'];
  protected readonly lines = signal<GridLine[]>([]);
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  /** Bumped on each edit: the changed rows are recounted. */
  private readonly edits = signal(0);

  protected readonly fyText = fyLabel;
  protected readonly amount = misAmount;
  protected readonly unitText = unitText;
  protected readonly directionText = directionText;

  protected readonly columns = computed(() =>
    this.split() === 'Quarter' ? ['Q1', 'Q2', 'Q3', 'Q4'] : misMonths(this.fy()).map((m) => m.label.slice(0, 3)));

  protected readonly byGoal = computed(() => {
    const groups: { goalId: number; goalName: string; lines: GridLine[] }[] = [];
    for (const l of this.lines()) {
      let g = groups.find((x) => x.goalId === l.row.goalId);
      if (!g) groups.push((g = { goalId: l.row.goalId, goalName: l.row.goalName, lines: [] }));
      g.lines.push(l);
    }
    return groups;
  });

  protected readonly changed = computed(() => {
    this.edits();
    return this.lines().filter((l) => this.isChanged(l));
  });

  constructor() {
    effect(() => {
      const fy = this.fy();
      const state = this.state();
      if (fy) untracked(() => void this.load(fy, state));
    });
  }

  protected splitText(sp: string): string {
    return sp === 'Quarter' ? t('staff.mis.targets.split.quarter', 'By quarter') : sp === 'Month' ? t('staff.mis.targets.split.month', 'By month') : t('staff.mis.targets.split.year', 'For the year');
  }

  protected readOnlyText(r: MisGridRow): string {
    return r.targetScope === 'State' ? t('staff.mis.grid.perState', 'set per state: choose a state') : t('staff.mis.grid.nationalOnly', 'national: choose All India');
  }

  protected isChanged(l: GridLine): boolean {
    return l.row.editable && l.cells.join('|') !== l.start;
  }

  protected touch(): void {
    this.edits.update((n) => n + 1);
    this.success.set('');
  }

  /** The year of a row's quarters or months as typed (added up, averaged or the last, by how it adds up). */
  protected yearText(l: GridLine): string {
    const values = l.cells.filter((c) => c !== '' && c !== null).map(Number);
    return values.length === l.cells.length ? misAmount(misYearOf(l.row.aggregate, values), l.row.unit) : '–';
  }

  private async load(fy: number, state: string): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.get<MisGridResponse>(`${MIS_TARGETS_API}/grid`, { params: { fy: String(fy), state } }));
      this.lines.set(r.rows.map((row) => this.line(row, this.split())));
    } catch (err) {
      this.lines.set([]);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  /** A row's cells in a split: its stored values when stored so, else its stored figures carried over (rounded to 2 decimals). */
  private line(row: MisGridRow, split: MisPeriodType): GridLine {
    const count = split === 'Quarter' ? 4 : split === 'Month' ? 12 : 1;
    let values: number[] | null = null;
    const stored = row.values ?? [];
    const sum = row.aggregate === 'Sum';
    if (row.split === split && stored.length === count) values = stored;
    else if (row.year !== null && row.split) {
      if (split === 'Year') values = [row.year];
      else if (split === 'Quarter' && row.split === 'Month' && stored.length === 12)
        values = [0, 1, 2, 3].map((q) => misYearOf(row.aggregate, stored.slice(3 * q, 3 * q + 3)));
      else if (split === 'Month' && row.split === 'Quarter' && stored.length === 4)
        values = Array.from({ length: 12 }, (_, m) => (sum ? stored[Math.floor(m / 3)] / 3 : stored[Math.floor(m / 3)]));
      else values = Array.from({ length: count }, () => (sum ? row.year! / count : row.year!));
    }
    const cells = values ? values.map((v) => String(Math.round(v * 100) / 100)) : Array.from({ length: count }, () => '');
    return { row, cells, start: cells.join('|') };
  }

  private async leaveChanges(): Promise<boolean> {
    if (!this.changed().length) return true;
    return this.confirms.ask({
      title: t('staff.mis.grid.discardTitle', 'Leave the changes unsaved?'),
      message: t('staff.mis.grid.discardMessage', '{n} changed row(s) are not saved yet. They are lost if you go on.', { n: this.changed().length }),
      confirmLabel: t('staff.mis.grid.discardButton', 'Go on'),
    });
  }

  protected async pickFy(fy: number): Promise<void> {
    if (fy === this.fy() || !(await this.leaveChanges())) return;
    this.success.set('');
    this.fy.set(fy);
  }

  protected async pickState(state: string): Promise<void> {
    if (state === this.state() || !(await this.leaveChanges())) return;
    this.success.set('');
    this.state.set(state);
  }

  protected async pickSplit(split: MisPeriodType): Promise<void> {
    if (split === this.split()) return;
    if (!(await this.leaveChanges())) {
      // The radio already moved: put it back.
      const keep = this.host.nativeElement.querySelector<HTMLInputElement>(`input[name="tg-split"][value="${this.split()}"]`);
      if (keep) keep.checked = true;
      return;
    }
    this.split.set(split);
    this.lines.update((ls) => ls.map((l) => this.line(l.row, split)));
  }

  protected async save(): Promise<void> {
    const rows: { indicatorId: number; values: number[] }[] = [];
    for (const l of this.changed()) {
      const filled = l.cells.filter((c) => c !== '' && c !== null);
      if (filled.length && filled.length !== l.cells.length) {
        this.error.set(t('staff.mis.grid.partial', '{name}: please fill in every period of the row, or empty it to remove the target.', { name: l.row.name }));
        return;
      }
      rows.push({ indicatorId: l.row.indicatorId, values: filled.map(Number) });
    }
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(`${MIS_TARGETS_API}/grid`, { fyStart: this.fy(), stateCode: this.state(), split: this.split(), rows }));
      await this.load(this.fy(), this.state());
      this.success.set(r.message);
      this.saved.emit();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
