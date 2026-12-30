import { DatePipe } from '@angular/common';
import { Component, HostListener, computed, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TextPipe, t } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';

/** One screenshot of an exemption's proof (served by the desktop assessment's file action). */
export interface ExemptionShot {
  Name: string;
  Url: string;
  IsPdf?: boolean;
}

/**
 * 2026-12-09 (migration 0156): the desktop assessor's proof of a parameter's exemption from the remote / site assessment, as the
 * server attaches it to a section row ("Exemption").
 */
export interface ExemptionProofData {
  Url?: string | null;
  Remarks?: string | null;
  Screenshots?: ExemptionShot[];
  ExemptedBy?: string | null;
  ExemptedOn?: string | null;
  Withdrawn?: boolean;
  WithdrawnBy?: string | null;
  WithdrawnOn?: string | null;
}

/** What the assessor gives in the panel. */
export interface ExemptionProofInput {
  url: string;
  remarks: string;
  files: File[];
  /** 2026-12-30 (rule 52): the document whose source and proof files are used instead of a new upload. */
  fromEvidence?: string;
}

/** A document of the parameter already checked at a web address, with its proof files. */
export interface GivenProof { id: string; name: string; url: string }

export const EXEMPTION_MAX_URL = 500;
export const EXEMPTION_MAX_REMARKS = 1000;
export const EXEMPTION_MAX_FILES = 5;
export const EXEMPTION_MAX_FILE_BYTES = 2 * 1024 * 1024;

/** The proof of a section row, if any. */
export function exemptionOf(section: Record<string, unknown> | null | undefined): ExemptionProofData | null {
  const value = section?.['Exemption'];
  return value && typeof value === 'object' ? (value as ExemptionProofData) : null;
}

/** An http(s) address with a host and no spaces, at most {@link EXEMPTION_MAX_URL} characters (as the server checks). */
export function validExemptionUrl(value: string): boolean {
  const v = value.trim();
  if (!v || v.length > EXEMPTION_MAX_URL || /\s/.test(v)) return false;
  try {
    const u = new URL(v);
    return (u.protocol === 'http:' || u.protocol === 'https:') && !!u.hostname;
  } catch {
    return false;
  }
}

/** Screenshots: 1 to 5 files, PDF / JPG / PNG, each under 2 MB (the evidence validation's rules). */
export function validExemptionFiles(files: File[]): boolean {
  return (
    files.length <= EXEMPTION_MAX_FILES &&
    files.every((f) => f.size > 0 && f.size <= EXEMPTION_MAX_FILE_BYTES && /\.(pdf|jpe?g|png)$/i.test(f.name) && (f.type === '' || f.type === 'application/pdf' || f.type === 'image/jpeg' || f.type === 'image/png'))
  );
}

/**
 * The right side panel (History style, not a pop-up) the desktop assessor fills when choosing "Yes" for "Exempted from
 * Remote/Site Assessment": the verification URL (required, http / https), one to five screenshots (required) and optional
 * remarks. Save emits them; the page sends them and shows the server's refusal through <code>error</code>.
 */
@Component({
  selector: 'zed-exemption-panel',
  imports: [SideDrawer, TextPipe, FormsModule],
  template: `
    <zed-side-drawer id="exemption-panel" [title]="'Exempt from remote / site assessment' | t: 'staff.exemption.panel.title'" [subtitle]="parameter()" (closed)="closed.emit()">
      <p class="ep-intro">{{ 'Give the address where you verified the certificate and a screenshot of it. The parameter is then left out of the remote / site assessment.' | t: 'staff.exemption.panel.intro' }}</p>
      @if (given().length) {
        <div class="ep-field" role="radiogroup" [attr.aria-label]="'Proof' | t: 'staff.exemption.panel.proof'" data-given-proofs>
          @for (g of given(); track g.id) {
            <label class="ep-given"><input type="radio" name="epFrom" [checked]="from() === g.id" (change)="use(g.id)" /> <span>{{ 'Use the proof already given for {name}' | t: 'staff.exemption.panel.useGiven' : { name: g.name } }}<small>{{ g.url }}</small></span></label>
          }
          <label class="ep-given"><input type="radio" name="epFrom" [checked]="!from()" (change)="use('')" /> <span>{{ 'Give another proof' | t: 'staff.exemption.panel.useNew' }}</span></label>
        </div>
      }
      @if (!from()) {
      <div class="ep-field">
        <label for="epUrl">{{ 'Verification URL' | t: 'staff.exemption.panel.url.label' }} <span class="ep-req" aria-hidden="true">*</span></label>
        <input id="epUrl" type="url" class="form-control" [maxlength]="maxUrl" placeholder="https://" autocomplete="off" required [ngModel]="url()" (ngModelChange)="url.set($event); localError.set('')" />
        <small class="ep-hint">{{ 'The web address of the source, starting with http:// or https://' | t: 'staff.exemption.panel.url.hint' }}</small>
      </div>
      <div class="ep-field">
        <label for="epFiles">{{ 'Screenshots' | t: 'staff.exemption.panel.files.label' }} <span class="ep-req" aria-hidden="true">*</span></label>
        <input id="epFiles" type="file" class="form-control" accept=".pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png" multiple required (change)="pick($event)" />
        <small class="ep-hint">{{ 'Up to 5 files, PDF / JPG / PNG, less than 2 MB each' | t: 'staff.exemption.panel.files.hint' }}</small>
        @if (files().length) {
          <ul class="ep-files">
            @for (f of files(); track $index) { <li>{{ f.name }}</li> }
          </ul>
        }
      </div>
      }
      <div class="ep-field">
        <label for="epRemarks">{{ 'Remarks (optional)' | t: 'staff.exemption.panel.remarks.label' }}</label>
        <textarea id="epRemarks" class="form-control" rows="3" [maxlength]="maxRemarks" [ngModel]="remarks()" (ngModelChange)="remarks.set($event)"></textarea>
      </div>
      @if (shownError()) { <div class="alert alert-danger ep-error" role="alert">{{ shownError() }}</div> }
      <div drawer-foot class="ep-foot">
        <button type="button" class="btn btn-outline-secondary" (click)="closed.emit()">{{ 'Cancel' | t: 'staff.exemption.panel.cancel' }}</button>
        <button type="button" class="btn btn-primary" data-exemption-save [disabled]="busy()" (click)="save()">{{ 'Save exemption' | t: 'staff.exemption.panel.save' }}</button>
      </div>
    </zed-side-drawer>
  `,
  styles: `
    .ep-intro { margin: 0 0 16px; font-size: 13px; color: #46595c; }
    .ep-field { margin-bottom: 16px; }
    .ep-field label { display: block; margin-bottom: 6px; font-size: 13px; font-weight: 600; color: var(--zt-ink); }
    .ep-field .ep-given { display: flex; gap: 8px; align-items: flex-start; font-weight: 400; overflow-wrap: anywhere; }
    .ep-given span { min-width: 0; }
    .ep-given small { display: block; font-size: 12px; color: #5c7072; }
    .ep-req { color: #b42318; }
    .ep-hint { display: block; margin-top: 4px; font-size: 12px; color: #6f8487; }
    .ep-files { margin: 8px 0 0; padding-left: 18px; font-size: 12.5px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .ep-error { font-size: 13px; overflow-wrap: anywhere; }
    .ep-foot { display: flex; justify-content: flex-end; gap: 10px; width: 100%; }
  `,
})
export class ExemptionPanel {
  /** The parameter's name (the panel's subtitle). */
  readonly parameter = input('');
  readonly busy = input(false);
  /** The server's refusal of the last save. */
  readonly error = input('');
  /** 2026-12-30 (rule 52): the parameter's documents already checked at their source; the first one's proof is offered. */
  readonly given = input<GivenProof[]>([]);
  /** The first proof's id as a plain value: a new list at each refresh of the page must not undo the choice. */
  private readonly firstGiven = computed(() => this.given()[0]?.id ?? '');
  protected readonly from = linkedSignal(() => this.firstGiven());
  protected use(id: string): void {
    this.localError.set('');
    this.files.set([]);
    this.from.set(id);
  }
  readonly saved = output<ExemptionProofInput>();
  readonly closed = output<void>();

  protected readonly maxUrl = EXEMPTION_MAX_URL;
  protected readonly maxRemarks = EXEMPTION_MAX_REMARKS;
  protected readonly url = signal('');
  protected readonly remarks = signal('');
  protected readonly files = signal<File[]>([]);
  protected readonly localError = signal('');
  protected readonly shownError = computed(() => this.localError() || this.error());

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.closed.emit();
  }

  protected pick(event: Event): void {
    const target = event.target as HTMLInputElement;
    const files = Array.from(target.files ?? []);
    if (!validExemptionFiles(files)) {
      target.value = '';
      this.files.set([]);
      this.localError.set(t('staff.exemption.panel.filesError', 'Please upload up to 5 files (PDF / JPG / PNG), less than 2 MB each.'));
      return;
    }
    this.localError.set('');
    this.files.set(files);
  }

  protected save(): void {
    const given = this.given().find((g) => g.id === this.from());
    if (!given && !validExemptionUrl(this.url())) {
      this.localError.set(t('staff.exemption.panel.urlError', 'Please enter a valid verification URL starting with http:// or https://.'));
      return;
    }
    if (!given && this.files().length === 0) {
      this.localError.set(t('staff.exemption.panel.noFileError', 'Please upload at least one screenshot of the verification.'));
      return;
    }
    if (this.remarks().trim().length > EXEMPTION_MAX_REMARKS) {
      this.localError.set(t('staff.exemption.panel.remarksError', 'Remarks must be at most 1000 characters.'));
      return;
    }
    this.localError.set('');
    this.saved.emit(given ? { url: given.url, remarks: this.remarks().trim(), files: [], fromEvidence: given.id }
      : { url: this.url().trim(), remarks: this.remarks().trim(), files: this.files() });
  }
}

/**
 * Where "Exempted" shows: the proof — "Verified at" the URL (a link), the remarks, the screenshots as thumbnails that open in
 * the right side panel — and, once the exemption went back to No, that it was withdrawn (the proof is kept for the record).
 */
@Component({
  selector: 'zed-exemption-proof',
  imports: [SideDrawer, TextPipe, DatePipe],
  template: `
    @if (proof(); as p) {
      <div class="xp" [class.xp-withdrawn]="p.Withdrawn" data-exemption-proof>
        @if (p.Withdrawn) {
          <div class="xp-row"><span class="xp-tag">{{ 'Exemption withdrawn' | t: 'staff.exemption.proof.withdrawn' }}</span>
            @if (p.WithdrawnOn) { <small class="xp-meta">{{ p.WithdrawnBy ? ('by {user} on {date}' | t: 'staff.exemption.proof.withdrawnBy' : { user: p.WithdrawnBy, date: (p.WithdrawnOn | date: 'dd MMM yyyy, hh:mm a') }) : ('on {date}' | t: 'staff.exemption.proof.withdrawnOn' : { date: (p.WithdrawnOn | date: 'dd MMM yyyy, hh:mm a') }) }}</small> }
          </div>
        }
        @if (p.Url) {
          <div class="xp-row"><span class="xp-k">{{ 'Verified at' | t: 'staff.exemption.proof.verifiedAt' }}</span> <a class="xp-url" [href]="p.Url" target="_blank" rel="noopener noreferrer">{{ p.Url }}</a></div>
        }
        @if (p.Remarks) { <div class="xp-row"><span class="xp-k">{{ 'Remarks' | t: 'staff.exemption.proof.remarks' }}</span> <span class="xp-v">{{ p.Remarks }}</span></div> }
        @if (p.Screenshots?.length) {
          <div class="xp-row xp-shots-row"><span class="xp-k">{{ 'Screenshots' | t: 'staff.exemption.proof.screenshots' }}</span>
            <span class="xp-shots">
              @for (s of p.Screenshots; track s.Url; let i = $index) {
                <button type="button" class="xp-thumb" [attr.aria-label]="'Open screenshot {n}' | t: 'staff.exemption.proof.openAria' : { n: i + 1 }" (click)="open.set(s)">
                  @if (s.IsPdf) { <span class="xp-pdf">PDF</span> } @else { <img [src]="s.Url" alt="" loading="lazy" /> }
                </button>
              }
            </span>
          </div>
        }
        @if (p.ExemptedOn) {
          <small class="xp-meta">{{ p.ExemptedBy ? ('Exempted by {user} on {date}' | t: 'staff.exemption.proof.exemptedBy' : { user: p.ExemptedBy, date: (p.ExemptedOn | date: 'dd MMM yyyy, hh:mm a') }) : ('Exempted on {date}' | t: 'staff.exemption.proof.exemptedOn' : { date: (p.ExemptedOn | date: 'dd MMM yyyy, hh:mm a') }) }}</small>
        }
      </div>
    }
    @if (open(); as s) {
      <zed-side-drawer id="exemption-shot" [title]="'Exemption screenshot' | t: 'staff.exemption.shot.title'" [subtitle]="parameter()" (closed)="open.set(null)">
        @if (s.IsPdf) {
          <p class="xp-pdf-note">{{ 'This screenshot is a PDF document.' | t: 'staff.exemption.shot.pdfNote' }}</p>
        } @else {
          <img class="xp-big" [src]="s.Url" [alt]="'Exemption screenshot' | t: 'staff.exemption.shot.title'" />
        }
        <div drawer-foot class="xp-foot">
          <a class="btn btn-primary" [href]="s.Url" target="_blank" rel="noopener">{{ 'Open in new tab' | t: 'staff.exemption.shot.newTab' }}</a>
          <button type="button" class="btn btn-outline-secondary" (click)="open.set(null)">{{ 'Close' | t: 'staff.exemption.shot.close' }}</button>
        </div>
      </zed-side-drawer>
    }
  `,
  styles: `
    .xp { margin: 8px 0 12px; padding: 12px 14px; border: 1px solid #cfe3e4; border-radius: 8px; background: var(--zt-tint-2); font-size: 13px; color: var(--zt-ink); }
    .xp-withdrawn { border-left-color: #9aa9ab; background: #f6f7f7; color: #46595c; }
    .xp-row { display: flex; flex-wrap: wrap; align-items: baseline; gap: 6px 10px; margin-bottom: 6px; }
    .xp-k { flex: none; min-width: 92px; font-weight: 600; color: #46595c; }
    .xp-v, .xp-url { flex: 1; min-width: 0; overflow-wrap: anywhere; }
    .xp-url { color: var(--zt-dark); text-decoration: underline; }
    .xp-tag { display: inline-block; padding: 2px 8px; border-radius: 999px; background: #e3e8e9; color: #46595c; font-size: 12px; font-weight: 600; }
    .xp-shots { display: flex; flex-wrap: wrap; gap: 8px; }
    .xp-thumb { width: 64px; height: 64px; padding: 0; border: 1px solid #cfe3e4; border-radius: 6px; overflow: hidden; background: #fff; display: grid; place-items: center; cursor: pointer; }
    .xp-thumb img { width: 100%; height: 100%; object-fit: cover; }
    .xp-pdf { font-size: 12px; font-weight: 700; color: #b42318; }
    .xp-meta { display: block; font-size: 12px; color: #6f8487; }
    .xp-big { display: block; max-width: 100%; height: auto; border: 1px solid #dde7e8; border-radius: 6px; }
    .xp-pdf-note { font-size: 13px; color: #46595c; }
    .xp-foot { display: flex; justify-content: flex-end; gap: 10px; width: 100%; }
  `,
})
export class ExemptionProof {
  readonly proof = input<ExemptionProofData | null>(null);
  /** The parameter's name (the screenshot panel's subtitle). */
  readonly parameter = input('');
  protected readonly open = signal<ExemptionShot | null>(null);

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    this.open.set(null);
  }
}
