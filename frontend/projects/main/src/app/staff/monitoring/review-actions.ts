import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { ChecklistItem, SubmissionChecklistApi } from '../quality/quality.api';
import { SubmitChecklist, allTicked } from '../quality/submit-checklist';
import { RemarksKind, ReviewActions, ReviewApi } from './review.api';
import { TextPipe, t } from '../../content/page-text';

type Dialog = 'finalSubmit' | 'sendBack' | 'reject' | null;

/**
 * Agency / master-admin buttons of the DA and SA review pages (old DaDetails / SaDetails: "Final Submit",
 * "Send Back to Assessor", "Reject") with their pop-ups. The server decides which actions apply
 * (`actions`). 2026-11-17 (approved): the final-submit pop-up asks the Admin's agency quality-check checklist of the stage
 * (Admin → Submission checklists; it replaced the old exemptions and quality-check boxes); the rejection box stays.
 */
@Component({
  selector: 'zed-review-actions',
  imports: [FormsModule, ContentTextComponent, SubmitChecklist, TextPipe],
  template: `
    @if (actions().finalSubmit) {
      <input type="button" [value]="'Final Submit' | t: 'staff.reviewActions.finalSubmitButton'" class="btn btn-primary btn-md" [disabled]="busy()" (click)="open('finalSubmit')" />
    }
    @if (actions().sendBack) {
      <input type="button" [value]="'Send Back to Assessor' | t: 'staff.reviewActions.sendBackButton'" class="btn btn-outline-primary btn-md" [disabled]="busy()" (click)="open('sendBack')" />
    }
    @if (actions().reject) {
      <input type="button" [value]="'Reject' | t: 'staff.reviewActions.rejectButton'" class="btn btn-outline-danger btn-md" [disabled]="busy() || rejectHeld() > 0"
        [attr.aria-describedby]="rejectHeld() > 0 ? 'reviewRejectHeld' : null" (click)="open('reject')" />
      <!-- 2026-12-22 (the user): no rejection while the ZED team's observation waits; the server refuses it too. -->
      @if (rejectHeld() > 0) {
        <p class="zc-reject-held" id="reviewRejectHeld" role="note" data-reject-held>{{ rejectHeldLine() }}</p>
      }
    }

    @if (dialog(); as d) {
      <div class="modal d-block text-start" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="reviewDialogTitle">
        <div class="modal-dialog modal-popup" [class.modal-lg]="d === 'sendBack'">
          <div class="modal-content">
            <div class="modal-header justify-content-between">
              <h5 class="modal-title" id="reviewDialogTitle">
                {{ d === 'finalSubmit' ? ('Confirm Final Submit' | t: 'staff.reviewActions.finalSubmit.title') : d === 'reject' ? ('Confirm Reject Certification' | t: 'staff.reviewActions.reject.title') : ('Send Back to Assessor' | t: 'staff.reviewActions.sendBack.title') }}
              </h5>
              <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.reviewActions.closeAria'" (click)="close()"></button>
            </div>
            <div class="modal-body">
              @if (d === 'finalSubmit') {
                <!-- 2026-11-17 (approved): the Admin's agency quality-check checklist (it replaced the fixed exemptions / quality boxes). -->
                @if (checklistLoading()) {
                  <p class="text-muted mb-0">{{ 'Loading the checklist…' | t: 'staff.reviewActions.finalSubmit.loading.text' }}</p>
                } @else if (checklistError()) {
                  <div class="alert alert-danger mb-0" role="alert">{{ checklistError() }}</div>
                } @else {
                  <zed-submit-checklist [items]="checklist()" [(ticked)]="ticked" />
                  @if (!checklist().length) { <p class="mb-0">{{ stage() === 'desktop' ? ('Submit the desktop verification review?' | t: 'staff.reviewActions.finalSubmit.desktop.text') : ('Submit the site assessment review?' | t: 'staff.reviewActions.finalSubmit.site.text') }}</p> }
                }
              } @else if (d === 'reject') {
                <div class="form-check ms-3">
                  <input class="form-check-input option-input1 yes checkbox" type="checkbox" id="reviewReject" name="rejectConfirmed"
                    [ngModel]="rejectConfirmed()" (ngModelChange)="rejectConfirmed.set($event)" />
                  <label class="form-check-label" for="reviewReject" style="display: inline"><zed-text key="staff.monitoring.review.reject.checkbox" [inline]="true" /></label>
                </div>
              } @else {
                <div class="mb-2">
                  <label class="form-label" for="reviewSendBack">{{ 'Agency Send Back Remarks' | t: 'staff.reviewActions.sendBack.remarks.label' }}<span class="req">*</span></label>
                  <textarea id="reviewSendBack" name="sendBackRemarks" class="form-control" maxlength="2000" rows="4"
                    [ngModel]="remarks()" (ngModelChange)="remarks.set($event)"></textarea>
                </div>
              }
              @if (error()) { <div class="alert alert-danger mt-2" role="alert">{{ error() }}</div> }
            </div>
            <div class="modal-footer">
              <input type="button" class="btn btn-default" [value]="'Cancel' | t: 'staff.reviewActions.cancelButton'" (click)="close()" />
              <!-- REJECT is the final destructive confirmation: solid red once it can be sent. -->
              <input type="button" class="btn" [class.btn-primary]="canSubmit() && d !== 'reject'" [class.btn-danger]="canSubmit() && d === 'reject'" [class.btn-default]="!canSubmit()"
                [value]="d === 'reject' ? ('Reject' | t: 'staff.reviewActions.dialog.rejectButton') : ('Submit' | t: 'staff.reviewActions.dialog.submitButton')" [disabled]="!canSubmit() || busy()" (click)="submit()" />
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
  `,
  // The buttons side by side in the page's submit bar.
  styles: `:host { display: inline-flex; flex-wrap: wrap; justify-content: center; gap: 8px; }
    .zc-reject-held { flex-basis: 100%; margin: 0; padding: 6px 10px; font-size: 13px; color: #7c2219; background: #fdecea; border: 1px solid #f0b9b2; border-radius: 8px; text-align: center; }`,
})
export class ReviewActionsBar {
  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();
  readonly stage = input.required<'desktop' | 'site'>();
  readonly actions = input.required<ReviewActions>();
  /** Message of the server after an action succeeded; the page reloads its data. */
  readonly done = output<string>();

  private readonly api = inject(ReviewApi);
  protected readonly dialog = signal<Dialog>(null);
  private readonly checklists = inject(SubmissionChecklistApi);
  protected readonly checklist = signal<ChecklistItem[]>([]);
  protected readonly checklistLoading = signal(false);
  protected readonly checklistError = signal('');
  protected readonly ticked = signal<string[]>([]);
  protected readonly rejectConfirmed = signal(false);
  protected readonly remarks = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  /** 2026-12-22: the ZED team's open major / critical observations holding the rejection (server: ReviewActions.RejectHeld). */
  protected readonly rejectHeld = computed(() => this.actions().rejectHeld ?? 0);
  protected readonly rejectHeldLine = computed(() => this.rejectHeld() === 1
    ? t('staff.reviewActions.rejectHeld.one', 'This case has an open major / critical ZED quality observation waiting for the agency\'s reply. It can\'t be rejected until the agency replies or the ZED team closes it.')
    : t('staff.reviewActions.rejectHeld.many', 'This case has {count} open major / critical ZED quality observations waiting for the agency\'s reply. It can\'t be rejected until the agency replies to them or the ZED team closes them.',
        { count: this.rejectHeld() }));

  protected open(d: Exclude<Dialog, null>): void {
    // The pop-ups start unticked every time they open.
    this.ticked.set([]);
    this.rejectConfirmed.set(false);
    this.remarks.set('');
    this.error.set('');
    this.dialog.set(d);
    if (d === 'finalSubmit') void this.loadChecklist();
  }

  private async loadChecklist(): Promise<void> {
    this.checklist.set([]);
    this.checklistError.set('');
    this.checklistLoading.set(true);
    try {
      const r = await firstValueFrom(this.checklists.items('agency-qc', this.stage() === 'desktop' ? 'Desktop' : 'Site'));
      this.checklist.set(r.items);
    } catch (err) {
      this.checklistError.set(apiErrorMessage(err));
    } finally {
      this.checklistLoading.set(false);
    }
  }

  protected close(): void {
    this.dialog.set(null);
  }

  protected canSubmit(): boolean {
    switch (this.dialog()) {
      case 'finalSubmit':
        return !this.checklistLoading() && !this.checklistError() && allTicked(this.checklist(), this.ticked());
      case 'reject':
        return this.rejectConfirmed();
      case 'sendBack':
        return this.remarks().trim().length > 0;
      default:
        return false;
    }
  }

  protected async submit(): Promise<void> {
    const d = this.dialog();
    if (!d || !this.canSubmit()) return;
    const zedId = this.zedId();
    const level = this.certification();
    const call: Observable<{ message: string }> =
      d === 'finalSubmit'
        ? this.api.finalSubmit(zedId, level, this.ticked())
        : d === 'reject'
          ? this.api.reject(zedId, level)
          : this.api.sendBack(zedId, level, this.remarks().trim());
    this.busy.set(true);
    this.error.set('');
    try {
      const res = await firstValueFrom(call);
      this.dialog.set(null);
      this.done.emit(res.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}

/** What the agency is editing: a remark of an assessor finding, or the OFI comments of a parameter (site page). */
export interface RemarksTarget {
  kind: RemarksKind | 'ofi';
  id: unknown;
  remarks: string;
}

/** "Agency Remarks" (desktop) / "Remarks" (site) / "OFI Comments" pop-up of the old review pages. */
@Component({
  selector: 'zed-review-remarks',
  imports: [FormsModule, TextPipe],
  template: `
    @if (target(); as tg) {
      <div class="modal d-block text-start" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="reviewRemarksTitle">
        <div class="modal-dialog modal-popup">
          <div class="modal-content">
            <div class="modal-header justify-content-between">
              <h5 class="modal-title" id="reviewRemarksTitle">{{ tg.kind === 'ofi' ? ('OFI Comments' | t: 'staff.reviewActions.remarks.ofi.title') : stage() === 'site' ? ('Remarks' | t: 'staff.reviewActions.remarks.site.title') : ('Agency Remarks' | t: 'staff.reviewActions.remarks.title') }}</h5>
              <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.reviewActions.closeAria'" (click)="closed.emit()"></button>
            </div>
            <div class="modal-body">
              <label class="form-label" for="reviewRemarksText">{{ tg.kind === 'ofi' ? ('OFI Comments' | t: 'staff.reviewActions.remarks.ofi.label') : stage() === 'site' ? ('Remarks' | t: 'staff.reviewActions.remarks.site.label') : ('Assessment Agency Final Remarks' | t: 'staff.reviewActions.remarks.label') }}<span class="req">*</span></label>
              <textarea id="reviewRemarksText" name="reviewRemarks" class="form-control" maxlength="2000" rows="4"
                [ngModel]="text()" (ngModelChange)="text.set($event)"></textarea>
              @if (error()) { <div class="alert alert-danger mt-2" role="alert">{{ error() }}</div> }
            </div>
            <div class="modal-footer">
              <input type="button" class="btn btn-default" [value]="'Cancel' | t: 'staff.reviewActions.cancelButton'" (click)="closed.emit()" />
              <input type="button" class="btn btn-primary" [value]="'Update' | t: 'staff.reviewActions.remarks.updateButton'" [disabled]="busy()" (click)="save(tg)" />
            </div>
          </div>
        </div>
      </div>
      <div class="modal-backdrop show"></div>
    }
  `,
})
export class ReviewRemarksDialog {
  readonly zedId = input.required<string>();
  readonly certification = input.required<string>();
  readonly target = input<RemarksTarget | null>(null);
  /** The site assessment page titles the pop-up "Remarks" (SaDetails.cshtml #AgencyRemarks); the desktop page "Agency Remarks". */
  readonly stage = input<'desktop' | 'site'>('desktop');
  readonly saved = output<string>();
  readonly closed = output<void>();

  private readonly api = inject(ReviewApi);
  protected readonly text = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  constructor() {
    effect(() => {
      const tg = this.target();
      untracked(() => {
        this.text.set(tg?.remarks ?? '');
        this.error.set('');
      });
    });
  }

  protected async save(tg: RemarksTarget): Promise<void> {
    const value = this.text().trim();
    if (!value) {
      this.error.set(tg.kind === 'ofi' ? t('staff.reviewActions.remarks.ofiRequired.error', 'Please enter OFI comments.')
        : t('staff.reviewActions.remarks.required.error', 'Please enter remarks.'));
      return;
    }
    this.busy.set(true);
    this.error.set('');
    try {
      const res = await firstValueFrom(
        tg.kind === 'ofi'
          ? this.api.ofiComments(this.zedId(), this.certification(), tg.id, value)
          : this.api.remarks(this.zedId(), this.certification(), tg.kind, tg.id, value),
      );
      this.saved.emit(res.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
