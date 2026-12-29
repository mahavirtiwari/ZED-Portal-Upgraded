import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, input, output, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { uploadProblem } from '../schemes/schemes.api';
import { FormField, IncentiveSchemesApi, filesOf } from './incentive-schemes.api';
import { dayText } from './scheme-text';

/**
 * One field of a scheme's generic form (2026-11-20, approved design), drawn by its type: text / long text with a counter,
 * number, amount (₹, two decimals), date within its bounds, choice (radios, or a drop-down for many options), multiple choice,
 * yes / no, copy (the read-only value of its source) and document / photo (the files with View / Remove, "+ Upload" up to the
 * field's files). The value is a string as the API keeps it (a JSON list for documents and multiple choice).
 */
@Component({
  selector: 'zed-scheme-field',
  imports: [NgTemplateOutlet, TextPipe],
  host: { class: 'isf', '[class.isf-flag]': '!!remark()', '[class.isf-wide]': 'wide()', '[class.isf-half]': 'half()' },
  template: `
    @let f = field();
    <!-- 2026-12-16 (FA flow review: the counter floated under the box): the label, and the counter at its right. -->
    <div class="isf-top">
      <label class="isf-label" [attr.for]="id()">{{ f.label }}@if (f.required && f.type !== 'copy') { <span class="req" aria-hidden="true">*</span> }</label>
      @if (counted() && !readonly()) { <small class="isf-count">{{ (value() ?? '').length }} / {{ maxLength() }}</small> }
    </div>
    @if (f.help) { <small class="isf-help">{{ f.help }}</small> }
    @if (dateRange(); as r) { <small class="isf-help" [id]="id() + '-range'">{{ r }}</small> }
    @if (remark() !== null) {
      <p class="isf-remark" role="note"><b>{{ 'Not valid' | t: 'msme.incentiveScheme.field.notValid' }}</b>@if (remark()) {: {{ remark() }} }</p>
    }
    @switch (f.type) {
      @case ('longtext') {
        <textarea class="form-control" rows="3" [id]="id()" [attr.maxlength]="maxLength()" [disabled]="readonly()" [value]="value() ?? ''" (input)="set($any($event.target).value)"></textarea>
      }
      @case ('number') {
        <input type="number" class="form-control" [attr.step]="f.wholeNumber ? 1 : null" [attr.inputmode]="f.wholeNumber ? 'numeric' : 'decimal'" [id]="id()" [attr.min]="f.min" [attr.max]="f.max" [disabled]="readonly()" [value]="value() ?? ''" (input)="set($any($event.target).value)" />
      }
      @case ('amount') {
        <div class="input-group">
          <span class="input-group-text">₹</span>
          <input type="number" class="form-control" step="0.01" inputmode="decimal" [id]="id()" [attr.min]="f.min ?? 0" [attr.max]="f.max" [disabled]="readonly()" [value]="value() ?? ''" (input)="set($any($event.target).value)" />
        </div>
      }
      @case ('date') {
        <input type="date" class="form-control" [class.is-invalid]="!!dateProblem()" [id]="id()" [attr.min]="minDate() || null" [attr.max]="maxDate() || null" [attr.aria-invalid]="dateProblem() ? true : null"
          [attr.aria-describedby]="dateRange() ? id() + '-range' : null" [disabled]="readonly()" [value]="value() ?? ''" (input)="set($any($event.target).value)" />
        @if (dateProblem(); as problem) { <small class="isf-problem" role="alert">{{ problem }}</small> }
      }
      @case ('choice') {
        @if ((f.options ?? []).length <= 4) {
          <div class="isf-radios" role="radiogroup" [attr.aria-label]="f.label">
            @for (o of f.options ?? []; track o) {
              <label class="isf-opt"><input type="radio" [name]="id()" [value]="o" [checked]="value() === o" [disabled]="readonly()" (change)="set(o)" /> <span>{{ o }}</span></label>
            }
          </div>
        } @else {
          <select class="form-select" [id]="id()" [disabled]="readonly()" (change)="set($any($event.target).value)">
            <option value="" [selected]="!value()">{{ '-Select-' | t: 'msme.incentiveScheme.field.select' }}</option>
            @for (o of f.options ?? []; track o) { <option [value]="o" [selected]="value() === o">{{ o }}</option> }
          </select>
        }
      }
      @case ('multichoice') {
        <div class="isf-radios" role="group" [attr.aria-label]="f.label">
          @for (o of f.options ?? []; track o) {
            <label class="isf-opt"><input type="checkbox" [checked]="picked().includes(o)" [disabled]="readonly()" (change)="toggle(o)" /> <span>{{ o }}</span></label>
          }
        </div>
      }
      @case ('yesno') {
        <div class="isf-radios" role="radiogroup" [attr.aria-label]="f.label">
          <label class="isf-opt"><input type="radio" [name]="id()" value="Yes" [checked]="value() === 'Yes'" [disabled]="readonly()" (change)="set('Yes')" /> <span>{{ 'Yes' | t: 'msme.incentiveScheme.field.yes' }}</span></label>
          <label class="isf-opt"><input type="radio" [name]="id()" value="No" [checked]="value() === 'No'" [disabled]="readonly()" (change)="set('No')" /> <span>{{ 'No' | t: 'msme.incentiveScheme.field.no' }}</span></label>
        </div>
      }
      @case ('copy') {
        <!-- 2026-12-16 (FA flow review: a long certificate name was cut in the read-only box): the copied value as wrapping text. -->
        <div class="isf-copy" [id]="id()">{{ copy() || '—' }}</div>
      }
      @case ('document') { <ng-container [ngTemplateOutlet]="docs" /> }
      @case ('photo') { <ng-container [ngTemplateOutlet]="docs" /> }
      @default {
        <input class="form-control" [id]="id()" [attr.maxlength]="maxLength()" [disabled]="readonly()" [value]="value() ?? ''" (input)="set($any($event.target).value)" />
      }
    }
    <ng-template #docs>
      <!-- 2026-12-16 (FA flow review): the files as chips and the upload button with its limits, in one thin-bordered box. -->
      <div class="isf-docs">
        <ul class="isf-files">
          @for (name of files(); track name) {
            <li>
              <a [href]="fileUrl(name)" target="_blank" rel="noopener">{{ name.endsWith('.pdf') ? ('PDF document' | t: 'msme.incentiveScheme.field.pdf') : ('Image' | t: 'msme.incentiveScheme.field.image') }} {{ $index + 1 }}</a>
              @if (!readonly()) {
                <button type="button" class="isf-remove" [attr.aria-label]="'Remove {label}' | t: 'msme.incentiveScheme.field.removeAria' : { label: f.label }" (click)="remove(name)">&times;</button>
              }
            </li>
          } @empty {
            <li class="isf-none">{{ 'No file uploaded' | t: 'msme.incentiveScheme.field.noFile' }}</li>
          }
        </ul>
        <div class="isf-up-row">
          @if (!readonly() && files().length < maxFiles()) {
            <label class="isf-upload" [class.disabled]="uploading()">
              {{ '+ Upload' | t: 'msme.incentiveScheme.field.uploadButton' }}
              <input type="file" [id]="id()" [attr.accept]="f.type === 'photo' ? 'image/jpeg,image/png' : 'image/jpeg,image/png,application/pdf'" [disabled]="uploading()" (change)="pick($event)" />
            </label>
          }
          <small class="isf-hint">
            @if (f.type === 'photo') { {{ 'JPG / PNG ≤ {mb} MB, up to {n} file(s)' | t: 'msme.incentiveScheme.field.photoHintMb' : { n: maxFiles(), mb: maxMb() } }} }
            @else { {{ 'PDF / JPG / PNG ≤ {mb} MB, up to {n} file(s)' | t: 'msme.incentiveScheme.field.documentHintMb' : { n: maxFiles(), mb: maxMb() } }} }
          </small>
        </div>
      </div>
    </ng-template>
  `,
  styles: `
    :host { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
    :host(.isf-wide) { grid-column: 1 / -1; }
    :host(.isf-flag) { padding: 10px 12px; border: 1px solid #f0c36d; border-radius: 10px; background: #fffaf0; }
    .isf-top { display: flex; align-items: baseline; justify-content: space-between; gap: 10px; }
    .isf-label { margin: 0; font-size: 13px; font-weight: 700; color: #3b4b4c; }
    .req { color: #c0392b; margin-left: 2px; }
    .isf-help, .isf-count, .isf-hint { font-size: 12px; color: #6f8487; }
    .isf-count { flex: none; }
    .isf-problem { font-size: 12.5px; font-weight: 600; color: #b3261e; }
    .isf-remark { margin: 0; font-size: 12.5px; color: #8a5a00; }
    .form-control, .form-select { width: 100%; max-width: none; } /* the legacy skin caps inputs at 280px */
    .isf-copy { min-height: 42px; padding: 9px 12px; border: 1px solid #e3ecec; border-radius: 8px; background: #f3f7f7; font-size: 14px; color: #3b4b4c; overflow-wrap: anywhere; }
    .form-control, .form-select, .input-group-text { min-height: 42px; border-radius: 8px; border-color: #cfdcdd; }
    .input-group { flex-wrap: nowrap; }
    .input-group > .form-control { width: 1%; flex: 1 1 auto; border-top-left-radius: 0; border-bottom-left-radius: 0; }
    .input-group-text { border-top-right-radius: 0; border-bottom-right-radius: 0; background: #f3f7f7; font-weight: 700; color: #3b4b4c; }
    .form-control:focus, .form-select:focus { border-color: var(--zt-mid2); box-shadow: 0 0 0 3px rgba(42, 138, 140, .15); }
    .form-control:disabled, .form-control[readonly] { background: #f3f7f7; color: #3b4b4c; }
    .isf-radios { display: flex; flex-wrap: wrap; gap: 8px; }
    .isf-opt { display: inline-flex; align-items: center; gap: 8px; min-height: 42px; margin: 0; padding: 0 14px; border: 1px solid #cfdcdd; border-radius: 8px; font-size: 14px; cursor: pointer; background: #fff; }
    .isf-opt:has(input:checked) { border-color: var(--zt-dark); background: var(--zt-tint); font-weight: 600; }
    .isf-opt input { accent-color: var(--zt-dark); }
    .isf-docs { display: flex; flex-direction: column; gap: 10px; padding: 12px; border: 1px solid #cfdcdd; border-radius: 10px; background: #fff; }
    .isf-files { list-style: none; margin: 0; padding: 0; display: flex; flex-wrap: wrap; gap: 8px; }
    .isf-files li { display: inline-flex; align-items: center; gap: 6px; padding: 4px 6px 4px 12px; border-radius: 16px; background: var(--zt-tint); overflow-wrap: anywhere; }
    .isf-files a { font-size: 13px; color: var(--zt-dark); font-weight: 700; text-decoration: none; }
    .isf-files .isf-none { padding: 4px 0; background: none; font-size: 13px; color: #6f8487; }
    .isf-remove { border: 0; background: none; padding: 0 4px; font-size: 18px; line-height: 1; color: var(--zt-btn2, #3d5a5e); cursor: pointer; }
    .isf-up-row { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; }
    .isf-upload { position: relative; overflow: hidden; margin: 0; padding: 7px 16px; border-radius: 8px; font-size: 13px; font-weight: 700; color: #fff; background: var(--zt-dark); cursor: pointer; }
    .isf-upload.disabled { opacity: .6; }
    .isf-upload input { position: absolute; inset: 0; opacity: 0; cursor: pointer; }
  `,})
export class SchemeFieldComponent {
  private readonly api = inject(IncentiveSchemesApi);

  readonly field = input.required<FormField>();
  readonly value = input<string | null | undefined>(null);
  readonly code = input.required<string>();
  readonly section = input.required<string>();
  readonly item = input(0);
  readonly readonly = input(false);
  /** The value a copy field shows. */
  readonly copy = input<string | null | undefined>(null);
  readonly minDate = input('');
  readonly maxDate = input('');
  /** 2026-12-29: the unit's registration day in ZED ("05 Jan 2026") on which this date starts, '' when it has no such limit. */
  readonly registeredOn = input('');
  /** The assessor's remark when the answer was found not valid ('' without a remark), else null. */
  readonly remark = input<string | null>(null);
  readonly valueChange = output<string | null>();
  readonly failed = output<string>();

  protected readonly uploading = signal(false);
  protected readonly id = computed(() => `isf-${this.section()}-${this.item()}-${this.field().key}`);
  protected readonly maxLength = computed(() => this.field().maxLength ?? (this.field().type === 'longtext' ? 2000 : 200));
  protected readonly maxFiles = computed(() => Math.min(Math.max(this.field().maxFiles ?? 1, 1), 3));
  /** 2026-12-09: the field's size limit of each file (Admin), 1–5 MB. */
  protected readonly maxMb = computed(() => Math.min(Math.max(this.field().maxFileMb ?? 5, 1), 5));
  protected readonly files = computed(() => filesOf(this.value()));
  protected readonly picked = computed(() => filesOf(this.value()));
  /** Text and long text show their characters used. */
  protected readonly counted = computed(() => ['text', 'longtext'].includes(this.field().type));
  /** 2026-12-18 (user: "Quality, Product and Testing … in one line", "copy of certificate upload … full window"): long text,
   *  ticks, uploads and a choice of three or more options take a whole row. */
  protected readonly wide = computed(() => {
    const f = this.field();
    return ['longtext', 'multichoice', 'document'].includes(f.type) || (f.type === 'choice' && [3, 4].includes(f.options?.length ?? 0));
  });
  /** 2026-12-16 (one screen): copied values take half a row (two side by side), other fields a third. */
  protected readonly half = computed(() => this.field().type === 'copy');

  /** The last day of a date that starts on the registration: "today", a day, or '' when none. */
  private readonly lastDay = computed(() => (this.field().dateMax === 'today' ? t('msme.incentiveScheme.field.dateToday', 'today') : dayText(this.maxDate())));
  /** 2026-12-29 (the user, rule 19): the days a date may be chosen from, under its label ('' without the registration limit). */
  protected readonly dateRange = computed(() => {
    const from = this.registeredOn();
    if (!from) return '';
    const to = this.lastDay();
    return to
      ? t('msme.incentiveScheme.field.dateFromRegistration', 'From your ZED registration date ({from}) to {to}', { from, to })
      : t('msme.incentiveScheme.field.dateSinceRegistration', 'On or after your ZED registration date ({from})', { from });
  });
  /** The message at the field as soon as a typed (or earlier saved) date is outside those days; a year still being typed is left alone. */
  protected readonly dateProblem = computed(() => {
    const from = this.registeredOn();
    const v = this.value() ?? '';
    if (!from || this.readonly() || !/^[1-9]\d{3}-\d{2}-\d{2}$/.test(v)) return '';
    if (v >= this.minDate() && (!this.maxDate() || v <= this.maxDate())) return '';
    const to = this.lastDay();
    return to
      ? t('msme.incentiveScheme.field.dateOutsideRegistration', 'Please choose a date from your ZED registration date ({from}) to {to}.', { from, to })
      : t('msme.incentiveScheme.field.dateBeforeRegistration', 'Please choose a date on or after your ZED registration date ({from}).', { from });
  });

  protected set(v: string): void {
    this.valueChange.emit(v === '' ? null : v);
  }

  protected toggle(option: string): void {
    const list = this.picked();
    const next = list.includes(option) ? list.filter((o) => o !== option) : [...list, option];
    this.valueChange.emit(next.length ? JSON.stringify(next) : null);
  }

  protected fileUrl(name: string): string {
    return this.api.fileUrl(this.code(), name);
  }

  protected remove(name: string): void {
    const next = this.files().filter((n) => n !== name);
    this.valueChange.emit(next.length ? JSON.stringify(next) : null);
  }

  protected async pick(event: Event): Promise<void> {
    const el = event.target as HTMLInputElement;
    const file = el.files?.[0];
    el.value = '';
    if (!file) return;
    const problem = uploadProblem(file);
    if (problem) {
      this.failed.emit(problem);
      return;
    }
    // 2026-12-09: the field's own size limit (Admin: Size of each file).
    if (file.size > this.maxMb() * 1024 * 1024) {
      this.failed.emit(t('msme.incentiveScheme.field.sizeError', 'Please upload a file of at most {mb} MB.', { mb: this.maxMb() }));
      return;
    }
    if (this.field().type === 'photo' && !file.type.startsWith('image/')) {
      this.failed.emit(t('msme.incentiveScheme.field.photoError', 'Please upload a photo (JPG / PNG).'));
      return;
    }
    this.uploading.set(true);
    try {
      const up = await firstValueFrom(this.api.upload(this.code(), this.section(), this.item(), this.field().key, file));
      this.valueChange.emit(JSON.stringify([...this.files(), up.fileName]));
    } catch (err) {
      this.failed.emit(apiErrorMessage(err));
    } finally {
      this.uploading.set(false);
    }
  }
}
