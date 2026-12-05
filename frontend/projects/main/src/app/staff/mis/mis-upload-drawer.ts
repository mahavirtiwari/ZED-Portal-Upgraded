import { formatDate } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { saveBlob } from '../table-export';
import { MisUploadApplied, MisUploadCheck, MisUploadRow } from './mis.api';

/**
 * 2026-12-05 (monthly Excel upload, migration 0141): the owner-entered values of many indicators and months in one .xlsx, in the right
 * panel of MIS Targets (every owner, "on behalf") and of My Targets (the owner's own). The template is a month's rows with the values
 * already entered; "Check" reports every row and saves nothing; "Save" checks the file again and saves all its rows, or nothing while
 * any row has an error.
 */
@Component({
  selector: 'zed-mis-upload-drawer',
  imports: [SideDrawer, TextPipe, FormsModule],
  template: `
    <zed-side-drawer id="mis-upload" [wide]="true" [title]="'Upload monthly values' | t: 'staff.mis.upload.title'"
                     [subtitle]="'Excel (.xlsx): nothing is saved while any row has an error' | t: 'staff.mis.upload.subtitle'" (closed)="closed.emit()">
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (message()) { <div class="alert" [class.alert-success]="done()" [class.alert-warning]="!done()" role="status">{{ message() }}</div> }
      <ol class="mu-steps">
        <li>
          <b>{{ 'Download the template' | t: 'staff.mis.upload.step1' }}</b>
          <div class="mu-row">
            <label class="visually-hidden" for="mu-month">{{ 'Month' | t: 'staff.mis.filter.month' }}</label>
            <select id="mu-month" class="form-select mu-month" [(ngModel)]="month">
              @for (m of months; track m.value) { <option [value]="m.value">{{ m.label }}</option> }
            </select>
            <button type="button" class="btn btn-outline-primary" [disabled]="busy()" (click)="template()">{{ 'Download template' | t: 'staff.mis.upload.templateButton' }}</button>
          </div>
          <small class="mu-hint">{{ 'A row per indicator (a state-wise one: per state) with the values already entered. Fill in Achieved; an empty Achieved leaves the row out.' | t: 'staff.mis.upload.templateHint' }}</small>
        </li>
        <li>
          <b>{{ 'Choose the filled-in file and check it' | t: 'staff.mis.upload.step2' }}</b>
          <div class="mu-row">
            <input id="mu-file" type="file" class="form-control" accept=".xlsx" (change)="pick($any($event.target).files)" />
            <button type="button" class="btn btn-outline-primary" [disabled]="!file() || busy()" (click)="check()">{{ 'Check' | t: 'staff.mis.upload.checkButton' }}</button>
          </div>
        </li>
      </ol>
      @if (report(); as r) {
        <p class="mu-sum" data-summary>
          {{ '{new} new, {changed} changed, {same} the same, {skipped} left out, {errors} with errors' | t: 'staff.mis.upload.summary' : { new: r.new, changed: r.changed, same: r.unchanged, skipped: r.skipped, errors: r.errors } }}
        </p>
        <table class="table table-zed mu-table">
          <thead><tr>
            <th>{{ 'Row' | t: 'staff.mis.upload.column.row' }}</th>
            <th>{{ 'Indicator' | t: 'staff.mis.column.indicator' }}</th>
            <th>{{ 'Month' | t: 'staff.mis.column.month' }}</th>
            <th>{{ 'State' | t: 'staff.mis.column.state' }}</th>
            <th class="num">{{ 'Achieved' | t: 'staff.mis.column.achieved' }}</th>
            <th>{{ 'Result' | t: 'staff.mis.upload.column.result' }}</th>
          </tr></thead>
          <tbody>
            @for (row of rows(); track row.row) {
              <tr [attr.data-row]="row.row" [class.bad]="row.result === 'error'">
                <td>{{ row.row }}</td>
                <td>{{ row.values[3] || row.values[0] }}<small class="sub">{{ row.values[0] }}</small></td>
                <td>{{ row.values[1] }}</td>
                <td>{{ row.values[4] || row.values[2] || '–' }}</td>
                <td class="num">{{ row.values[5] || '–' }}</td>
                <td>
                  <span [class]="'chip ' + row.result">{{ resultText(row.result) }}</span>
                  @for (e of row.errors; track $index) { <small class="sub bad">{{ e }}</small> }
                  @for (n of row.notes; track $index) { <small class="sub">{{ n }}</small> }
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
      <div drawer-foot class="mu-foot">
        <button type="button" class="btn btn-outline-secondary" (click)="closed.emit()">{{ 'Close' | t: 'staff.mis.upload.closeButton' }}</button>
        <button type="button" class="btn btn-primary" [disabled]="!canSave() || busy()" (click)="apply()">
          {{ busy() ? ('Saving…' | t: 'staff.mis.mom.saving') : ('Save all rows' | t: 'staff.mis.upload.saveButton') }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .mu-steps { margin: 0 0 12px; padding-left: 20px; font-size: 13px; color: #17373b; }
    .mu-steps li { margin-bottom: 12px; }
    .mu-row { display: flex; flex-wrap: wrap; gap: 8px; margin: 6px 0 4px; }
    .mu-row .form-control { flex: 1 1 260px; font-size: 13px; }
    .mu-month { width: 180px; font-size: 13px; }
    .mu-hint { display: block; font-size: 11.5px; color: #6f8487; }
    .mu-sum { margin: 0 0 8px; font-size: 13px; font-weight: 700; color: #17373b; }
    .mu-table { margin: 0; font-size: 12.5px; width: 100%; }
    .mu-table td, .mu-table th { padding: 6px 8px; vertical-align: top; overflow-wrap: anywhere; }
    .mu-table .num { text-align: right; }
    .mu-table tr.bad td { background: #fdf3f2; }
    .sub { display: block; font-size: 11px; color: #6f8487; }
    .sub.bad { color: #c0392b; font-weight: 600; }
    .chip { display: inline-block; padding: 2px 9px; border-radius: 12px; font-size: 11.5px; font-weight: 700; white-space: nowrap; background: #edf1f1; color: #4b6064; }
    .chip.new, .chip.changed { background: #e3f3e9; color: #2e7d4f; }
    .chip.error { background: #fbe6e4; color: #c0392b; }
    .mu-foot { width: 100%; display: flex; justify-content: flex-end; gap: 10px; }
  `,
})
export class MisUploadDrawer {
  private readonly http = inject(HttpClient);

  /** The page's API (MIS Targets or My Targets); the upload is …/upload/template, check, apply. */
  readonly api = input.required<string>();
  readonly closed = output<void>();
  /** Values were saved (the page reloads). */
  readonly saved = output<void>();

  protected readonly file = signal<File | null>(null);
  protected readonly report = signal<MisUploadCheck | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected readonly done = signal(false);

  /** The current month and the eleven before it. */
  protected readonly months = Array.from({ length: 12 }, (_, i) => {
    const d = new Date();
    d.setDate(1);
    d.setMonth(d.getMonth() - i);
    return { value: formatDate(d, 'yyyy-MM', 'en-US'), label: formatDate(d, 'MMM yyyy', 'en-US') };
  });
  protected month = this.months[0].value;

  /** The rows with errors first. */
  protected readonly rows = computed<MisUploadRow[]>(() =>
    [...(this.report()?.rows ?? [])].sort((a, b) => Number(b.result === 'error') - Number(a.result === 'error') || a.row - b.row));

  protected readonly canSave = computed(() => {
    const r = this.report();
    return !!r && !!this.file() && r.errors === 0 && r.new + r.changed > 0 && !this.done();
  });

  protected resultText(result: string): string {
    switch (result) {
      case 'new': return t('staff.mis.upload.result.new', 'New');
      case 'changed': return t('staff.mis.upload.result.changed', 'Changed');
      case 'same': return t('staff.mis.upload.result.same', 'The same');
      case 'skipped': return t('staff.mis.upload.result.skipped', 'Left out');
      default: return t('staff.mis.upload.result.error', 'Error');
    }
  }

  protected async template(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      const blob = await firstValueFrom(this.http.get(`${this.api()}/upload/template`, { params: { month: this.month }, responseType: 'blob' }));
      saveBlob(blob, `mis-values-${this.month}.xlsx`);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected pick(files: FileList | null): void {
    this.file.set(files?.[0] ?? null);
    this.report.set(null);
    this.message.set('');
    this.done.set(false);
  }

  private form(): FormData {
    const data = new FormData();
    data.append('file', this.file()!);
    return data;
  }

  protected async check(): Promise<void> {
    if (!this.file()) return;
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    try {
      this.report.set(await firstValueFrom(this.http.post<MisUploadCheck>(`${this.api()}/upload/check`, this.form())));
    } catch (err) {
      this.report.set(null);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  protected async apply(): Promise<void> {
    if (!this.file()) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.post<MisUploadApplied>(`${this.api()}/upload/apply`, this.form()));
      this.report.set(r.check);
      this.message.set(r.message);
      this.done.set(r.saved);
      if (r.saved) this.saved.emit();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
