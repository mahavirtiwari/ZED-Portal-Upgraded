import { Component, input, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { TextPipe, t } from '../../content/page-text';
import { BillUsed } from './bill-used';
import { CheckResult } from './check-result';
import { RegisteredOn } from './registered-on';
import { day, dayTime, money, statusLabel, statusTone } from './scheme-shared';
import { SchemeDetail, SchemeField, SchemeFile, SchemeOnsitePhoto, SchemeOnsiteReport, SchemeSection } from './scheme-verification.api';
import { SchemeVisitView } from './scheme-visit-view';

/** An assessor's mark not yet saved. */
export interface CheckEdit {
  status: 'Yes' | 'No';
  remarks: string;
  /** 2026-12-30: the certificate marked valid: its source of validation and its screenshots (one just uploaded has no link yet). */
  source: string;
  screenshots: (Pick<SchemeFile, 'name'> & { url: string | null; label?: string })[];
}

/** The mark of an answer or document as the page shows it: the change made on the page, else the saved check. */
export function markOf(f: SchemeField, edits: Record<string, CheckEdit>): CheckEdit | null {
  const e = f.path ? edits[f.path] : undefined;
  return e ?? (f.check ? { status: f.check.status, remarks: f.check.remarks ?? '', source: f.check.source ?? '', screenshots: f.check.screenshots ?? [] } : null);
}

/** What the certificate marked valid still needs: its source of validation, a screenshot. */
export function missingProof(f: SchemeField, m: CheckEdit | null): { source: boolean; screenshot: boolean } | null {
  if (!f.isCertificate || m?.status !== 'Yes') return null;
  const source = !m.source.trim();
  const screenshot = m.screenshots.length === 0;
  return source || screenshot ? { source, screenshot } : null;
}

/** A screenshot: at most 2 MB (the server judges the content too), at most five for a check. */
const MAX_SCREENSHOT_BYTES = 2 * 1024 * 1024;
const MAX_SCREENSHOTS = 5;

/**
 * The facts of a scheme application (unit, scheme, level, certificate, agency, assessor, status, bank account), its totals
 * (claimed / verified / eligible) and its history, as the staff pages show them.
 */
@Component({
  selector: 'zed-scheme-summary',
  imports: [TextPipe],
  template: `
    @let a = detail().application;
    <div class="zed-card ss">
      <div class="ss-head">
        <div>
          <h3 class="m-0">{{ a.unitName || a.zedId }}</h3>
          <small>{{ a.zedId }}@if (a.unitAddress) { · {{ a.unitAddress }} }</small>
        </div>
        <span [class]="'chip ' + statusTone(a.status)">{{ statusLabel(a.status) }}</span>
      </div>
      <dl class="ss-facts">
        <div><dt>{{ 'Scheme' | t: 'staff.schemeVerification.detail.scheme' }}</dt><dd>{{ a.schemeName }}</dd></div>
        <div><dt>{{ 'Claim for' | t: 'staff.schemeVerification.detail.level' }}</dt><dd>{{ a.levelName || '–' }}@if (a.certNo) { · {{ a.certNo }} }</dd></div>
        <div><dt>{{ 'Submitted on' | t: 'staff.schemeVerification.detail.submitted' }}</dt><dd>{{ day(a.submittedOn) || '–' }}</dd></div>
        <div><dt>{{ 'Agency' | t: 'staff.schemeVerification.detail.agency' }}</dt><dd>{{ a.agency ? (a.agency.name || a.agency.userId) + ' (' + a.agency.userId + ')' : '–' }}</dd></div>
        <div><dt>{{ 'Verification Officer' | t: 'staff.schemeVerification.detail.assessor' }}</dt><dd>{{ a.assessor ? (a.assessor.name || a.assessor.userId) + ' (' + a.assessor.userId + ')' : '–' }}</dd></div>
        <div><dt>{{ 'Correction rounds' | t: 'staff.schemeVerification.detail.rounds' }}</dt>
          <dd>{{ '{used} of {total}' | t: 'staff.schemeVerification.detail.roundsValue' : { used: a.correctionRound, total: a.correctionRounds } }}@if (a.status === 'Correction' && a.correctionDueOn) { · {{ 'due {due}' | t: 'staff.schemeVerification.detail.due' : { due: day(a.correctionDueOn) } }} }</dd></div>
        @if (a.accountNo) {
          <div><dt>{{ 'Bank account' | t: 'staff.schemeVerification.detail.bank' }}</dt><dd>{{ a.accountNo }} · {{ a.ifscCode }} · {{ a.bankName }}@if (a.branchAddress) { · {{ a.branchAddress }} }</dd></div>
        }
      </dl>
      @if (a.holdReason && a.status === 'OnHold') { <div class="alert alert-warning mb-2" role="status">{{ 'On hold: {reason}' | t: 'staff.schemeVerification.detail.hold' : { reason: a.holdReason } }}</div> }
      @else if (a.holdReason) { <div class="alert alert-info mb-2" role="status">{{ 'Resumed. It was on hold: {reason}' | t: 'staff.schemeVerification.detail.resumed' : { reason: resumedText(a.holdReason) } }}</div> }
      @if (a.reasonForRejection) { <div class="alert alert-danger mb-2" role="status">{{ 'Reason for rejection: {reason}' | t: 'staff.schemeVerification.detail.rejected' : { reason: a.reasonForRejection } }}</div> }
      @if (a.agencyRemarks) { <div class="alert alert-info mb-2" role="status">{{ a.agencyRemarks }}</div> }
      <div class="ss-totals" role="list">
        <div role="listitem"><small>{{ 'Claimed' | t: 'staff.schemeVerification.totals.claimed' }}</small><b data-total="claimed">Rs. {{ money(detail().totals.claimed) }}</b></div>
        <div role="listitem"><small>{{ 'Verified' | t: 'staff.schemeVerification.totals.verified' }}</small><b data-total="verified">Rs. {{ money(detail().totals.verified) }}</b></div>
        <div role="listitem"><small>{{ 'Eligible' | t: 'staff.schemeVerification.totals.eligible' }}@if (detail().totals.sharePercent !== null) { ({{ detail().totals.sharePercent }}%, {{ 'max' | t: 'staff.schemeVerification.totals.max' }} Rs. {{ money(detail().totals.maxAmount) }}) }</small><b data-total="eligible">Rs. {{ money(detail().totals.eligible) }}</b></div>
        @if (a.approvedAmount !== null) {
          <div role="listitem"><small>{{ 'Approved' | t: 'staff.schemeVerification.totals.approved' }}</small><b>Rs. {{ money(a.approvedAmount) }}</b></div>
        }
      </div>
    </div>
  `,
  styles: `
    .ss { padding: 18px 20px; margin-bottom: 16px; }
    .ss-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; margin-bottom: 12px; }
    .ss-head h3 { font-size: 18px; }
    .ss-head small { color: #5f6f70; }
    .ss-facts { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 10px 20px; margin: 0 0 12px; }
    .ss-facts dt { font-size: 12px; color: #5f6f70; font-weight: 500; }
    .ss-facts dd { margin: 0; font-size: 13.5px; color: var(--zt-ink); }
    .ss-totals { display: flex; flex-wrap: wrap; gap: 12px; }
    .ss-totals > div { flex: 1 1 160px; border: 1px solid #dde7e8; border-radius: 10px; padding: 10px 14px; background: var(--zt-pale); }
    .ss-totals small { display: block; font-size: 12px; color: #5f6f70; }
    .ss-totals b { font-size: 17px; color: var(--zt-ink); }
  `,
})
export class SchemeSummary {
  readonly detail = input.required<SchemeDetail>();
  protected readonly statusLabel = statusLabel;
  protected readonly statusTone = statusTone;
  protected readonly money = money;
  protected readonly day = day;
  /** The stored "Resumed: …" marker (the sweep does not hold it again for the same certificate state) without its prefix. */
  protected resumedText(reason: string): string {
    return reason.startsWith('Resumed: ') ? reason.slice('Resumed: '.length) : reason;
  }
}

/**
 * The answers by section and item with their documents; for each answer or document the assessor checks, the check (Valid / Not
 * valid with the remark) — editable on the assessor's verification page (<code>editable</code>, the marks in <code>edits</code>).
 */
@Component({
  selector: 'zed-scheme-answers',
  imports: [FormsModule, TextPipe, BillUsed, CheckResult, RegisteredOn],
  template: `
    @for (s of sections(); track s.key) {
      <section class="zed-card sa" [attr.aria-labelledby]="'sa-' + s.key">
        <h4 [id]="'sa-' + s.key">{{ title(s) }}</h4>
        @for (it of s.items; track it.index) {
          <div class="sa-item">
            @if (s.repeating) {
              <h5>{{ 'Item {n}' | t: 'staff.schemeVerification.answers.item' : { n: $index + 1 } }}@if (it.pickName || it.pick) { — {{ it.pickName || it.pick }} }</h5>
            }
            <table class="table sa-table">
              <tbody>
                @for (f of it.fields; track f.key) {
                  <tr [class.sa-no]="mark(f)?.status === 'No'">
                    <th scope="row">{{ label(s, f) }}</th>
                    <td>
                      @if (f.files.length) {
                        @for (file of f.files; track file.name) {
                          <a class="sa-file" [href]="file.url" target="_blank" rel="noopener" (click)="viewed(file)" (auxclick)="viewed(file)">{{ file.isPdf ? ('View PDF' | t: 'staff.schemeVerification.answers.pdf') : ('View image' | t: 'staff.schemeVerification.answers.image') }} {{ $index + 1 }}</a>
                        }
                        @for (file of f.files; track file.name) {
                          @if (file.openedOn) { <small class="sa-opened">{{ f.files.length > 1 ? ('File {n} opened on {time}' | t: 'staff.schemeVerification.answers.openedFile' : { n: $index + 1, time: dayTime(file.openedOn) }) : ('Opened on {time}' | t: 'staff.schemeVerification.answers.opened' : { time: dayTime(file.openedOn) }) }}</small> }
                        }
                      } @else if (f.type === 'amount' && f.value) {
                        Rs. {{ amount(f.value) }}
                      } @else {
                        <span class="sa-val">{{ f.value || '–' }}</span>
                        @if (f.changedFrom) { <small class="sa-opened" data-changed>{{ 'Changed by the unit, earlier: {name}' | t: 'staff.schemeVerification.answers.changedFrom' : { name: f.changedFrom } }}</small> }
                        @if (f.registeredOn) { <zed-registered-on [on]="f.registeredOn" [earlier]="earlierClaim()" /> }
                      }
                    </td>
                    <td class="sa-check">
                      @if (f.path) {
                        @if (editable() && !canMark(f)) {
                          <!-- 2026-12-30 (old rule): a document is marked only once it was opened. -->
                          @if (f.check) { <zed-check-result [check]="f.check" /> }
                          <small class="sub d-block" data-open-first>{{ f.check ? ('Open the document to mark it again.' | t: 'staff.schemeVerification.answers.openAgain') : ('Open the document to mark it.' | t: 'staff.schemeVerification.answers.openFirst') }}</small>
                        } @else if (editable()) {
                          <div class="sa-radios" role="radiogroup" [attr.aria-label]="'Check of {label}' | t: 'staff.schemeVerification.answers.checkAria' : { label: label(s, f) }">
                            <label><input type="radio" [name]="'c-' + f.path" value="Yes" [checked]="mark(f)?.status === 'Yes'" (change)="set(f, 'Yes')" /> {{ 'Valid' | t: 'staff.schemeVerification.answers.valid' }}</label>
                            <label><input type="radio" [name]="'c-' + f.path" value="No" [checked]="mark(f)?.status === 'No'" (change)="set(f, 'No')" /> {{ 'Not valid' | t: 'staff.schemeVerification.answers.notValid' }}</label>
                          </div>
                          @if (mark(f)?.status === 'No') {
                            <input type="text" class="form-control form-control-sm sa-remark" maxlength="1000" [attr.data-path]="f.path"
                                   [placeholder]="'What is not valid (the unit corrects it)' | t: 'staff.schemeVerification.answers.remarkPlaceholder'"
                                   [attr.aria-label]="'Remark for {label}' | t: 'staff.schemeVerification.answers.remarkAria' : { label: label(s, f) }"
                                   [ngModel]="mark(f)?.remarks ?? ''" (ngModelChange)="patch(f, { remarks: $event ?? '' })" />
                          } @else if (f.openFirst && mark(f); as m) {
                            @if (f.isCertificate) {
                              <label class="sa-lab" [for]="'src-' + f.path">{{ 'Source of Validation' | t: 'staff.schemeVerification.answers.sourceLabel' }}<span class="req">*</span></label>
                              <input type="text" class="form-control form-control-sm" maxlength="200" [id]="'src-' + f.path" [placeholder]="'Name of the source or its web link' | t: 'staff.schemeVerification.answers.sourcePlaceholder'"
                                     [ngModel]="m.source" (ngModelChange)="patch(f, { source: $event ?? '' })" />
                              @if (tried() && !m.source.trim()) { <span class="help-block">{{ 'This is required.' | t: 'staff.schemeVerification.answers.required' }}</span> }
                              <label class="sa-lab" [for]="'shot-' + f.path">{{ 'Upload Screenshot' | t: 'staff.schemeVerification.answers.screenshotLabel' }}<span class="req">*</span></label>
                              @for (x of m.screenshots; track x.name) {
                                <span class="sa-shot">
                                  @if (x.url) { <a [href]="x.url" target="_blank" rel="noopener">{{ 'Screenshot {n}' | t: 'staff.schemeVerification.answers.screenshot' : { n: $index + 1 } }}</a> } @else { <span>{{ x.label }}</span> }
                                  <button type="button" class="btn btn-link btn-sm p-0" (click)="removeShot(f, x.name)">{{ 'Remove' | t: 'staff.schemeVerification.answers.removeShot' }}</button>
                                </span>
                              }
                              @if (m.screenshots.length < maxShots) {
                                <input type="file" class="form-control form-control-sm" accept="application/pdf,image/jpeg,image/png" [id]="'shot-' + f.path" [disabled]="uploading() === f.path" (change)="pickShot(f, $event)" />
                                <small class="sub d-block">{{ '(Valid file types: PDF/JPG/PNG, file size < 2MB)' | t: 'staff.schemeVerification.answers.fileNote' }}</small>
                              }
                              @if (shotError()?.path === f.path) { <span class="help-block" role="alert">{{ shotError()!.text }}</span> }
                              @else if (tried() && !m.screenshots.length) { <span class="help-block">{{ 'This is required.' | t: 'staff.schemeVerification.answers.required' }}</span> }
                            }
                            <label class="sa-lab" [for]="'rem-' + f.path">{{ 'Remarks (optional)' | t: 'staff.schemeVerification.answers.remarksLabel' }}</label>
                            <input type="text" class="form-control form-control-sm" maxlength="1000" [id]="'rem-' + f.path" [ngModel]="m.remarks" (ngModelChange)="patch(f, { remarks: $event ?? '' })" />
                          }
                        } @else if (f.check) {
                          <zed-check-result [check]="f.check" />
                        } @else {
                          <span class="sub">{{ 'Not checked' | t: 'staff.schemeVerification.answers.unchecked' }}</span>
                        }
                      }
                    </td>
                  </tr>
                  <!-- Its own line under the bill number: in the answer's column it was a hundred pixels wide on a phone. -->
                  @if (f.usedIn?.length) { <tr><td class="bu-cell" colspan="3"><zed-bill-used [uses]="f.usedIn!" /></td></tr> }
                }
              </tbody>
            </table>
          </div>
        } @empty {
          <p class="sub m-0">{{ 'No answers.' | t: 'staff.schemeVerification.answers.empty' }}</p>
        }
      </section>
    }
  `,
  styles: `
    .sa { padding: 16px 20px; margin-bottom: 16px; }
    .sa h4 { font-size: 16px; margin-bottom: 10px; }
    .sa h5 { font-size: 14px; color: var(--zt-dark); margin: 6px 0; }
    .sa-item + .sa-item { border-top: 1px dashed #dde7e8; padding-top: 8px; }
    .sa-table { margin: 0; font-size: 13px; }
    .sa-table th { width: 30%; font-weight: 500; color: #5f6f70; }
    .sa-check { width: 36%; }
    .bu-cell { padding-top: 0; }
    .sa-val { white-space: pre-wrap; }
    /* 2026-12-16: a light tint, not a coloured stripe on the left (no accent lines). */ tr.sa-no > th, tr.sa-no > td { background: #fdf3f1; }
    .sa-file { margin-right: 10px; }
    .sa-radios { display: flex; flex-wrap: wrap; gap: 4px 14px; }
    .sa-radios label { display: inline-flex; align-items: center; gap: 4px; cursor: pointer; }
    .sa-remark { margin-top: 6px; }
    .sa-opened { display: block; margin-top: 3px; color: #5f6f70; }
    .sa-lab { display: block; margin: 8px 0 3px; font-weight: 600; }
    .sa-shot { display: flex; flex-wrap: wrap; gap: 2px 10px; align-items: center; margin-bottom: 4px; overflow-wrap: anywhere; }
    /* On a phone the three columns fit the screen (the page scrolled sideways). */
    @media (max-width: 575.98px) {
      .sa { padding: 14px 10px; }
      .sa-table th, .sa-table td { padding: 8px 6px; overflow-wrap: anywhere; }
    }
  `,
})
export class SchemeAnswers {
  readonly sections = input.required<SchemeSection[]>();
  readonly editable = input(false);
  /** 2026-12-29: the claim was sent before the rule that its dates start on the unit's registration in ZED. */
  readonly earlierClaim = input(false);
  /** The marks changed on the page, by path (not saved yet). */
  readonly edits = model<Record<string, CheckEdit>>({});

  /** 2026-12-30: a save was tried, so what the certificate still needs is named at its field. */
  readonly tried = input(false);
  /** 2026-12-30: stores a screenshot for the check at the path and gives its stored name; an error's text is shown at the field. */
  readonly upload = input<(path: string, file: File) => Promise<string>>();

  /** The files opened on this page (the server notes each opening too and refuses a mark without it). */
  private readonly openedHere = signal<ReadonlySet<string>>(new Set());
  protected readonly uploading = signal('');
  protected readonly shotError = signal<{ path: string; text: string } | null>(null);
  protected readonly maxShots = MAX_SCREENSHOTS;
  protected readonly dayTime = dayTime;

  protected mark(f: SchemeField): CheckEdit | null {
    return markOf(f, this.edits());
  }

  /** 2026-12-30 (old rule): a document is marked Valid / Not valid only once the assessor opened all its files. */
  protected canMark(f: SchemeField): boolean {
    return !f.openFirst || f.files.every((x) => !!x.openedOn || this.openedHere().has(x.name));
  }

  protected viewed(file: SchemeFile): void {
    this.openedHere.set(new Set([...this.openedHere(), file.name]));
  }

  protected set(f: SchemeField, status: 'Yes' | 'No'): void {
    if (!f.path) return;
    const now = this.mark(f);
    this.edits.set({ ...this.edits(), [f.path]: { status, remarks: status === 'No' ? (now?.remarks ?? '') : '', source: now?.source ?? '', screenshots: now?.screenshots ?? [] } });
  }

  protected patch(f: SchemeField, change: Partial<CheckEdit>): void {
    const now = this.mark(f);
    if (f.path && now) this.edits.set({ ...this.edits(), [f.path]: { ...now, ...change } });
  }

  protected removeShot(f: SchemeField, name: string): void {
    this.patch(f, { screenshots: (this.mark(f)?.screenshots ?? []).filter((x) => x.name !== name) });
  }

  protected async pickShot(f: SchemeField, event: Event): Promise<void> {
    const box = event.target as HTMLInputElement;
    const file = box.files?.[0];
    const path = f.path;
    const upload = this.upload();
    if (!file || !path || !upload) return;
    this.shotError.set(null);
    if (file.size > MAX_SCREENSHOT_BYTES || !/\.(pdf|jpe?g|png)$/i.test(file.name)) {
      box.value = '';
      this.shotError.set({ path, text: t('staff.schemeVerification.answers.fileError', 'Please upload valid document (PDF / JPG / PNG, less than 2 MB).') });
      return;
    }
    this.uploading.set(path);
    try {
      const name = await upload(path, file);
      this.patch(f, { screenshots: [...(this.mark(f)?.screenshots ?? []), { name, url: null, label: file.name }] });
    } catch (err) {
      this.shotError.set({ path, text: apiErrorMessage(err) });
    } finally {
      this.uploading.set('');
      box.value = '';
    }
  }

  protected amount(v: string): string {
    return money(Number(v));
  }

  /** The standard bank block (section "_bank") has fixed wording of its own; other sections show the scheme's titles. */
  protected title(s: SchemeSection): string {
    return s.key === BANK_SECTION ? t('staff.schemeVerification.answers.bankTitle', 'Bank account') : s.title;
  }

  /** 2026-11-20: the bank block's account details (number, IFSC, bank, branch) and cancelled cheque are checked like the answers. */
  protected label(s: SchemeSection, f: SchemeField): string {
    if (s.key !== BANK_SECTION) return f.label;
    if (f.key === 'account') return t('staff.schemeVerification.answers.bankAccount', 'Bank account details');
    if (f.key === 'cheque') return t('staff.schemeVerification.answers.cheque', 'Cancelled cheque');
    return f.label;
  }
}

/** The answers' key of the standard bank block (ApplicantForm.BankSection). */
const BANK_SECTION = '_bank';

/**
 * Phase 2 (2026-11-20): the onsite stage of a Desktop + Onsite application, as the Master Admin and the onsite agency (its final QC)
 * see it: the onsite agency and assessor, the date of verification (the day the visit started in the assessor app), the unit's
 * representative (shown in full on this signed-in page), where the visit started, the claim verified onsite and its eligible amount,
 * the photos (selfie, site, each item's), the answers checked at the visit and the assessor's remarks.
 */
@Component({
  selector: 'zed-scheme-onsite-report',
  imports: [SchemeVisitView, TextPipe],
  template: `
    @let o = report();
    <section class="zed-card so" aria-labelledby="so-h">
      <h4 id="so-h">{{ 'Onsite verification' | t: 'staff.schemeVerification.onsite.title' }}</h4>
      <dl class="so-facts">
        <div><dt>{{ 'Onsite agency' | t: 'staff.schemeVerification.onsite.agency' }}</dt>
          <dd>@if (o.agency) { {{ (o.agency.name || o.agency.userId) + ' (' + o.agency.userId + ')' }}@if (o.allotmentType === 'RoundRobin') { <span class="zed-chip so-auto">{{ 'Auto' | t: 'staff.schemeVerification.row.auto' }}</span> } } @else { {{ 'Not yet allotted' | t: 'staff.schemeVerification.row.notAllotted' }} }</dd></div>
        <div><dt>{{ 'Allotted on' | t: 'staff.schemeVerification.onsite.allotted' }}</dt><dd>{{ day(o.allotmentDate) || '–' }}</dd></div>
        <div><dt>{{ 'Onsite verification officer' | t: 'staff.schemeVerification.onsite.assessor' }}</dt>
          <dd>{{ o.assessor ? (o.assessor.name || o.assessor.userId) + ' (' + o.assessor.userId + ')' : ('Not yet named' | t: 'staff.schemeVerification.row.notNamed') }}</dd></div>
        <div><dt>{{ 'Date of verification' | t: 'staff.schemeVerification.onsite.visit' }}</dt><dd data-visit>{{ o.visitStartedOn ? day(o.visitStartedOn) + ' ' + time(o.visitStartedOn) : ('Visit not started' | t: 'staff.schemeVerification.onsite.notStarted') }}</dd></div>
        @if (o.visitSubmittedOn) { <div><dt>{{ 'Report submitted on' | t: 'staff.schemeVerification.onsite.submitted' }}</dt><dd>{{ day(o.visitSubmittedOn) }}</dd></div> }
        @if (o.representativeName || o.representativeMobile) {
          <div><dt>{{ 'Unit representative' | t: 'staff.schemeVerification.onsite.representative' }}</dt><dd>{{ o.representativeName }}@if (o.representativeMobile) { · {{ o.representativeMobile }} }</dd></div>
        }
        @if (o.latitude && o.longitude) {
          <div><dt>{{ 'Visit location' | t: 'staff.schemeVerification.onsite.location' }}</dt><dd>{{ o.latitude }}, {{ o.longitude }}</dd></div>
        }
        @if (o.rejectedAgencies) { <div><dt>{{ 'Rejected by' | t: 'staff.schemeVerification.onsite.rejectedBy' }}</dt><dd>{{ o.rejectedAgencies }}</dd></div> }
      </dl>
      @if (o.verifiedClaim !== null) {
        <div class="so-totals" role="list">
          <div role="listitem"><small>{{ 'Claim verified onsite' | t: 'staff.schemeVerification.onsite.verified' }}</small><b data-onsite="verified">Rs. {{ money(o.verifiedClaim) }}</b></div>
          <div role="listitem"><small>{{ 'Eligible on it' | t: 'staff.schemeVerification.onsite.eligible' }}</small><b data-onsite="eligible">Rs. {{ money(o.eligible) }}</b></div>
        </div>
      }
      @if (o.remarks) {
        <p class="so-remarks"><b>{{ 'Verification Officer’s remarks' | t: 'staff.schemeVerification.onsite.remarks' }}:</b> {{ o.remarks }}</p>
      }
      @if (o.visit && o.visitStartedOn) {
        <zed-scheme-visit [report]="o" />
      } @else {
      @if (o.photos.length) {
        <h5>{{ 'Photos' | t: 'staff.schemeVerification.onsite.photos' }} <small>{{ '{min} to {max} per item' | t: 'staff.schemeVerification.onsite.photosRule' : { min: o.photosMin, max: o.photosMax } }}</small></h5>
        <ul class="so-photos">
          @for (p of o.photos; track p.photoId) {
            <li>
              <a [href]="p.url" target="_blank" rel="noopener"><img [src]="p.url" [alt]="photoLabel(p)" loading="lazy" /></a>
              <span>{{ photoLabel(p) }}</span>
              @if (p.latitude && p.longitude) { <small>{{ p.latitude }}, {{ p.longitude }}</small> }
              @if (p.timeStamp || p.on) { <small>{{ p.timeStamp || day(p.on) }}</small> }
            </li>
          }
        </ul>
      } @else if (o.visitStartedOn) {
        <p class="sub">{{ 'No photo yet.' | t: 'staff.schemeVerification.onsite.noPhotos' }}</p>
      }
      @if (o.checks.length) {
        <h5>{{ 'Checked at the visit' | t: 'staff.schemeVerification.onsite.checks' }}</h5>
        <table class="table so-table">
          <tbody>
            @for (c of o.checks; track c.path) {
              <tr [class.so-no]="c.status === 'No'">
                <th scope="row">{{ c.label }}</th>
                <td>
                  @for (file of c.files ?? []; track file.name) {
                    <a class="so-file" [href]="file.url" target="_blank" rel="noopener">{{ file.isPdf ? ('View PDF' | t: 'staff.schemeVerification.answers.pdf') : ('View image' | t: 'staff.schemeVerification.answers.image') }} {{ $index + 1 }}</a>
                  } @empty { {{ c.value || '–' }} }
                  @if (c.openedOn) { <small class="d-block">{{ 'Opened on {time}' | t: 'staff.schemeVerification.answers.opened' : { time: dayTime(c.openedOn) } }}</small> }
                </td>
                <td>
                  @if (c.status) {
                    <span [class]="'chip ' + (c.status === 'Yes' ? 'is-good' : 'is-bad')">{{ c.status === 'Yes' ? ('Valid' | t: 'staff.schemeVerification.answers.valid') : ('Not valid' | t: 'staff.schemeVerification.answers.notValid') }}</span>
                    @if (c.remarks) { <small class="d-block">{{ c.remarks }}</small> }
                  } @else {
                    <span class="sub">{{ 'Not checked' | t: 'staff.schemeVerification.answers.unchecked' }}</span>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
      }
    </section>
  `,
  styles: `
    .so { padding: 16px 20px; margin-bottom: 16px; }
    .so h4 { font-size: 16px; margin-bottom: 10px; }
    .so h5 { font-size: 14px; color: var(--zt-dark); margin: 14px 0 8px; }
    .so h5 small { color: #5f6f70; font-weight: 400; margin-left: 6px; }
    .so-facts { display: grid; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); gap: 10px 20px; margin: 0 0 12px; }
    .so-facts dt { font-size: 12px; color: #5f6f70; font-weight: 500; }
    .so-facts dd { margin: 0; font-size: 13.5px; color: var(--zt-ink); }
    .so-auto { background: var(--zt-tint); color: var(--zt-mid2); margin-left: 4px; }
    .so-totals { display: flex; flex-wrap: wrap; gap: 12px; margin-bottom: 8px; }
    .so-totals > div { flex: 1 1 160px; border: 1px solid #dde7e8; border-radius: 10px; padding: 10px 14px; background: var(--zt-pale); }
    .so-totals small { display: block; font-size: 12px; color: #5f6f70; }
    .so-totals b { font-size: 17px; color: var(--zt-ink); }
    .so-remarks { font-size: 13px; white-space: pre-wrap; margin: 8px 0; }
    .so-photos { list-style: none; padding: 0; margin: 0; display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 12px; }
    .so-photos li { display: flex; flex-direction: column; gap: 2px; font-size: 12.5px; }
    .so-photos img { width: 100%; height: 110px; object-fit: cover; border-radius: 8px; border: 1px solid #dde7e8; }
    .so-photos small { color: #5f6f70; }
    .so-table { margin: 0; font-size: 13px; }
    .so-file { margin-right: 10px; }
    .so-table th { width: 34%; font-weight: 500; color: #5f6f70; }
    tr.so-no > th, tr.so-no > td { background: #fdf3f1; }
  `,
})
export class SchemeOnsiteReportView {
  readonly report = input.required<SchemeOnsiteReport>();
  readonly status = input<string>('');
  protected readonly dayTime = dayTime;
  protected readonly money = money;
  protected readonly day = day;

  protected time(v: string | null): string {
    if (!v) return '';
    const d = new Date(v);
    return Number.isNaN(d.getTime()) ? '' : d.toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' });
  }

  protected photoLabel(p: SchemeOnsitePhoto): string {
    switch (p.kind) {
      case 'selfie': return t('staff.schemeVerification.onsite.selfie', 'Selfie at the unit');
      case 'site': return t('staff.schemeVerification.onsite.site', 'Site photo');
      // 2026-11-21: a photo of an earlier visit (the visit was started again after the onsite QC sent it back), kept as evidence.
      case 'earlier': return t('staff.schemeVerification.onsite.earlier', 'Earlier visit: {what}', { what: p.title ?? '' });
      default: return p.title ?? t('staff.schemeVerification.onsite.item', 'Item');
    }
  }
}
