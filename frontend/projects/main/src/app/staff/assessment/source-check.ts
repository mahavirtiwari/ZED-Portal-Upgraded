import { Component, HostListener, computed, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { EXEMPTION_MAX_REMARKS, validExemptionFiles } from './exemption-proof';

/** The longest source the server keeps (SourceValidation.MaxSource). */
export const SOURCE_MAX = 200;

/** A "Validation required" document as the desktop assessor checked it at its source (null: not such a document). */
export interface CpSource {
  /** open: still to check; exempt: the proof of its parameter's exemption counts. */
  state: 'open' | 'valid' | 'invalid' | 'exempt';
  /** A Yes waits for it (a mandatory document, or one the unit sent). */
  holds: boolean;
  at: string;
  remarks: string;
  files: string[];
}

/** The document check of an evidence row as the server marks it (CheckAtSource, SourceGiven, SourceFromExemption). */
export function sourceOf(row: Record<string, unknown>): CpSource | undefined {
  if (row['CheckAtSource'] !== true) return undefined;
  const verdict = String(row['IsVerified'] ?? '').trim().toLowerCase();
  const files = Array.isArray(row['Screenshots']) ? (row['Screenshots'] as unknown[]).map(String).filter(Boolean) : [];
  return {
    state: row['SourceFromExemption'] === true ? 'exempt' : row['SourceGiven'] === true ? 'valid' : verdict === 'no' ? 'invalid' : 'open',
    holds: row['SourceHolds'] === true, at: String(row['SourceOfValidation'] ?? '').trim(), remarks: String(row['AssessorRemarks'] ?? '').trim(), files,
  };
}

/** What the assessor gives in the panel. */
export interface SourceCheckInput {
  verified: 'Yes' | 'No';
  source: string;
  remarks: string;
  files: File[];
}

/**
 * 2026-12-30 (the user on rules 51 and 52): the right side panel where the desktop assessor checks a "Validation required"
 * document at its source, sent by the unit or not. Valid: the source (a link or its name) and a proof file; Not valid: remarks.
 */
@Component({
  selector: 'zed-source-panel',
  imports: [SideDrawer, TextPipe, FormsModule],
  template: `
    <zed-side-drawer id="source-panel" [title]="'Check at source' | t: 'staff.sourceCheck.title'" [subtitle]="document()" (closed)="closed.emit()">
      @if (missing()) { <p class="ep-intro" data-source-missing>{{ 'The unit has not uploaded this document. If you find it valid at its source, the answer can be Yes.' | t: 'staff.sourceCheck.missing' }}</p> }
      <div class="ep-field">
        <span class="ep-label" id="scVerdict">{{ 'Result' | t: 'staff.sourceCheck.result' }} <span class="ep-req" aria-hidden="true">*</span></span>
        <span class="sc-seg" role="radiogroup" aria-labelledby="scVerdict">
          <button type="button" role="radio" class="sc-opt sc-yes" data-verdict="Yes" [class.on]="verdict() === 'Yes'" [attr.aria-checked]="verdict() === 'Yes'" (click)="choose('Yes')">{{ 'Valid' | t: 'staff.sourceCheck.valid' }}</button>
          <button type="button" role="radio" class="sc-opt sc-no" data-verdict="No" [class.on]="verdict() === 'No'" [attr.aria-checked]="verdict() === 'No'" (click)="choose('No')">{{ 'Not valid' | t: 'staff.sourceCheck.notValid' }}</button>
        </span>
      </div>
      @if (verdict() === 'Yes') {
        <div class="ep-field">
          <label for="scSource">{{ 'Source or link' | t: 'staff.sourceCheck.source' }} <span class="ep-req" aria-hidden="true">*</span></label>
          <input id="scSource" type="text" class="form-control" [maxlength]="maxSource" autocomplete="off" required [ngModel]="source()" (ngModelChange)="source.set($event); localError.set('')" />
          <small class="ep-hint">{{ 'Where you checked the document, for example the web address of the issuing department' | t: 'staff.sourceCheck.sourceHint' }}</small>
        </div>
        <div class="ep-field">
          <label for="scFiles">{{ 'Proof file' | t: 'staff.sourceCheck.files' }} <span class="ep-req" aria-hidden="true">*</span></label>
          <input id="scFiles" type="file" class="form-control" accept=".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png" multiple required (change)="pick($event)" />
          <small class="ep-hint">{{ 'Up to 5 files, PDF / JPG / PNG, less than 2 MB each' | t: 'staff.sourceCheck.filesHint' }}</small>
        </div>
      }
      @if (verdict()) {
        <div class="ep-field">
          <label for="scRemarks">{{ verdict() === 'No' ? ('Remarks' | t: 'staff.sourceCheck.remarks') : ('Remarks (optional)' | t: 'staff.sourceCheck.remarksOptional') }}@if (verdict() === 'No') { <span class="ep-req" aria-hidden="true"> *</span> }</label>
          <textarea id="scRemarks" class="form-control" rows="3" [maxlength]="maxRemarks" [ngModel]="remarks()" (ngModelChange)="remarks.set($event); localError.set('')"></textarea>
          @if (verdict() === 'No') { <small class="ep-hint">{{ 'The requirement then becomes non-conforming and the unit sees these remarks.' | t: 'staff.sourceCheck.notValidHint' }}</small> }
        </div>
      }
      @if (shownError()) { <div class="alert alert-danger ep-error" role="alert">{{ shownError() }}</div> }
      <div drawer-foot class="ep-foot">
        <button type="button" class="btn btn-outline-secondary" (click)="closed.emit()">{{ 'Cancel' | t: 'staff.sourceCheck.cancel' }}</button>
        <button type="button" class="btn btn-primary" data-source-save [disabled]="busy() || !verdict()" (click)="save()">{{ 'Save' | t: 'staff.sourceCheck.save' }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .ep-intro { margin: 0 0 16px; padding: 8px 12px; border-radius: 8px; background: #fdf3e1; font-size: 13px; color: #7a4b00; }
    .ep-field { margin-bottom: 16px; }
    .ep-field label, .ep-label { display: block; margin-bottom: 6px; font-size: 13px; font-weight: 600; color: var(--zt-ink); }
    .ep-req { color: #b42318; }
    .ep-hint { display: block; margin-top: 4px; font-size: 12px; color: #5c7072; }
    .ep-error { font-size: 13px; overflow-wrap: anywhere; }
    .ep-foot { display: flex; justify-content: flex-end; gap: 10px; width: 100%; }
    .sc-seg { display: inline-flex; border: 1px solid #cfd9db; border-radius: 9px; overflow: hidden; }
    .sc-opt { border: 0; background: #fff; padding: 8px 20px; font-size: 13px; font-weight: 600; color: #3d5558; }
    .sc-opt + .sc-opt { border-left: 1px solid #cfd9db; }
    .sc-yes.on { background: #1f7a41; color: #fff; }
    .sc-no.on { background: #b42323; color: #fff; }
  `,
})
export class SourcePanel {
  /** The document's name (the panel's subtitle). */
  readonly document = input('');
  /** The unit did not upload it. */
  readonly missing = input(false);
  /** The check saved earlier. */
  readonly was = input<CpSource | null>(null);
  readonly busy = input(false);
  /** The server's refusal of the last save. */
  readonly error = input('');
  readonly saved = output<SourceCheckInput>();
  readonly closed = output<void>();

  protected readonly maxSource = SOURCE_MAX;
  protected readonly maxRemarks = EXEMPTION_MAX_REMARKS;
  // The earlier check as plain values: the page hands over a new object at each refresh, which must not clear what is being entered.
  private readonly wasVerdict = computed<'' | 'Yes' | 'No'>(() => (this.was()?.state === 'valid' ? 'Yes' : this.was()?.state === 'invalid' ? 'No' : ''));
  private readonly wasAt = computed(() => this.was()?.at ?? '');
  private readonly wasRemarks = computed(() => this.was()?.remarks ?? '');
  protected readonly verdict = linkedSignal<'' | 'Yes' | 'No'>(() => this.wasVerdict());
  protected readonly source = linkedSignal(() => this.wasAt());
  protected readonly remarks = linkedSignal(() => this.wasRemarks());
  protected readonly files = signal<File[]>([]);
  protected readonly localError = signal('');
  protected readonly shownError = computed(() => this.localError() || this.error());

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.closed.emit();
  }

  protected choose(v: 'Yes' | 'No'): void {
    this.localError.set('');
    this.files.set([]);
    this.verdict.set(v);
  }

  protected pick(event: Event): void {
    const target = event.target as HTMLInputElement;
    const files = Array.from(target.files ?? []);
    const ok = validExemptionFiles(files);
    if (!ok) target.value = '';
    this.files.set(ok ? files : []);
    this.localError.set(ok ? '' : t('staff.sourceCheck.filesError', 'Please upload up to 5 files (PDF / JPG / PNG), less than 2 MB each.'));
  }

  protected save(): void {
    const verified = this.verdict();
    const source = this.source().trim();
    const remarks = this.remarks().trim();
    if (!verified) return;
    if (verified === 'Yes' && !source) return this.localError.set(t('staff.sourceCheck.sourceError', 'Please enter the source or link.'));
    if (verified === 'Yes' && !this.files().length) return this.localError.set(t('staff.sourceCheck.noFileError', 'Please upload a proof file.'));
    if (verified === 'No' && !remarks) return this.localError.set(t('staff.sourceCheck.remarksError', 'Please enter remarks.'));
    this.localError.set('');
    this.saved.emit({ verified, source: verified === 'Yes' ? source : '', remarks, files: verified === 'Yes' ? this.files() : [] });
  }
}
