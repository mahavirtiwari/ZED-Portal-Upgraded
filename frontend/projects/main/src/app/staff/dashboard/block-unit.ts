import { Component, computed, inject, input, output, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { text } from './dashboard-filters';
import { DashboardApi, NewUnit, Row } from './dashboard.api';
import { RunningCasesBox } from './running-cases';

/** Why a unit was blocked, as the list and the dialog name it. */
export function blockReason(code: string): string {
  switch (code) {
    case 'SHIFTED': return t('staff.blockUnit.reason.shifted', 'Shifted to new location');
    case 'CLOSED': return t('staff.blockUnit.reason.closed', 'Unit closed');
    case 'COMPLAINT': return t('staff.blockUnit.reason.complaint', 'Complaint');
    default: return t('staff.blockUnit.reason.other', 'Other reason');
  }
}

/**
 * 2027-01-02 (the user on rules 103 / 110: "Should we have a block?", "Yes, please go ahead."): block an applicant, or unblock one that is
 * blocked. The login closes; certificates, payments, reports and the dashboard numbers stay. Shifted: with the new ZED ID, looked up first.
 */
@Component({
  selector: 'zed-block-unit',
  imports: [DatePipe, FormsModule, RunningCasesBox, TextPipe],
  host: { '(document:keydown.escape)': 'escape()' },
  template: `
    <div class="modal d-block" tabindex="-1" role="dialog" aria-modal="true" aria-labelledby="block-title">
      <div class="modal-dialog modal-dialog-scrollable">
        <div class="modal-content">
          <div class="modal-header">
            <div class="modal-title w-100 d-flex justify-content-between">
              <strong id="block-title">{{ blocked() ? ('Unblock unit' | t: 'staff.blockUnit.unblockTitle') : ('Block unit' | t: 'staff.blockUnit.title') }}</strong>
              <button type="button" class="btn-close" [attr.aria-label]="'Close' | t: 'staff.blockUnit.closeAria'" (click)="closed.emit()"></button>
            </div>
          </div>
          <div class="modal-body">
            <div class="label-highlight mb-3">
              <div><strong>{{ 'ZED ID:' | t: 'staff.blockUnit.zedIdLabel' }}</strong> {{ unit()['ZedId'] }}</div>
              <div><strong>{{ 'Unit name:' | t: 'staff.blockUnit.unitNameLabel' }}</strong> {{ unit()['PUnitName'] }}</div>
            </div>
            @if (blocked()) {
              <dl>
                <dt>{{ 'Blocked for' | t: 'staff.blockUnit.blockedFor' }}</dt><dd>{{ reasonOf() }}</dd>
                @if (unit()['ShiftedToZedId']) { <dt>{{ 'New ZED ID' | t: 'staff.blockUnit.newZedIdLabel' }}</dt><dd>{{ unit()['ShiftedToZedId'] }}</dd> }
                <dt>{{ 'Remarks' | t: 'staff.blockUnit.remarksLabel' }}</dt><dd>{{ unit()['BlockRemarks'] || '—' }}</dd>
                <dt>{{ 'Blocked on' | t: 'staff.blockUnit.blockedOn' }}</dt><dd>{{ $any(unit()['BlockedOn']) | date: 'd MMM y, h:mm a' }}@if (unit()['BlockedBy']) { · {{ unit()['BlockedBy'] }} }</dd>
              </dl>
              <p class="bu-note">{{ 'After you unblock it, the unit can sign in again and its reminders and surveillance continue.' | t: 'staff.blockUnit.unblockNote' }}</p>
            } @else {
              <p class="bu-note">{{ 'The unit can no longer sign in. Its certificates, payments, reports and the dashboard numbers stay. Reminders and surveillance stop until you unblock it.' | t: 'staff.blockUnit.note' }}</p>
              <zed-running-cases [zedId]="zedId()" [(answer)]="running"
                [effect]="'After you block it, the unit cannot sign in and cannot go on with this work.' | t: 'staff.blockUnit.effect'" />
              <label class="form-label" for="blockReason">{{ 'Reason' | t: 'staff.blockUnit.reasonLabel' }}<span class="req">*</span></label>
              <select id="blockReason" class="form-select mb-3" [ngModel]="reason()" (ngModelChange)="reason.set($event)">
                <option value="">{{ 'Select' | t: 'staff.blockUnit.selectReason' }}</option>
                @for (r of reasons; track r) { <option [value]="r">{{ nameOf(r) }}</option> }
              </select>
              @if (reason() === 'SHIFTED') {
                <label class="form-label" for="newZedId">{{ 'New ZED ID of the unit' | t: 'staff.blockUnit.newZedIdField' }}<span class="req">*</span></label>
                <div class="bu-find">
                  <input id="newZedId" class="form-control" maxlength="30" autocomplete="off" [ngModel]="newZedId()" (ngModelChange)="typed($event)" />
                  <button type="button" class="btn btn-primary" [disabled]="!newZedId().trim() || finding()" (click)="find()">{{ 'Check' | t: 'staff.blockUnit.checkButton' }}</button>
                </div>
                @if (newUnit(); as n) {
                  <div class="bu-found" data-new-unit><strong>{{ n.unitName || n.zedId }}</strong><span>{{ n.address }}@if (n.state) { , {{ n.state }} }</span></div>
                } @else if (findError()) {
                  <div class="alert alert-danger" role="alert" data-find-error>{{ findError() }}</div>
                } @else {
                  <p class="bu-note">{{ 'The unit registers at the new address first. Enter that ZED ID and press Check.' | t: 'staff.blockUnit.newZedIdNote' }}</p>
                }
                <p class="bu-note">{{ 'The QR code of its old certificate will show: Unit shifted, not valid at this address.' | t: 'staff.blockUnit.qrNote' }}</p>
              }
            }
            <label class="form-label" for="blockRemarks">{{ blocked() ? ('Reason for unblocking' | t: 'staff.blockUnit.unblockRemarks') : ('Remarks' | t: 'staff.blockUnit.remarksLabel') }}<span class="req">*</span></label>
            <textarea id="blockRemarks" class="form-control" rows="3" maxlength="2000" [ngModel]="remarks()" (ngModelChange)="remarks.set($event)"></textarea>
            @if (error()) { <div class="alert alert-danger mt-2" role="alert">{{ error() }}</div> }
          </div>
          <div class="modal-footer">
            <button type="button" class="btn btn-default" [disabled]="saving()" (click)="closed.emit()">{{ 'Cancel' | t: 'staff.blockUnit.cancelButton' }}</button>
            <button type="button" class="btn btn-primary" id="blockSubmit" [disabled]="!ready()" (click)="submit()">{{ blocked() ? ('Unblock' | t: 'staff.blockUnit.unblockButton') : ('Block' | t: 'staff.blockUnit.blockButton') }}</button>
          </div>
        </div>
      </div>
    </div>
    <div class="modal-backdrop fade show"></div>
  `,
  styles: `
    .bu-note { margin: 0 0 14px; font-size: 13px; color: #5f7477; }
    .bu-find { display: flex; gap: 10px; margin-bottom: 10px; }
    .bu-find input { flex: 1; min-width: 0; }
    .bu-found { margin-bottom: 12px; padding: 10px 12px; border: 1px solid #bfe0cd; border-radius: 8px; background: #effaf3; font-size: 13px; }
    .bu-found strong, .bu-found span { display: block; overflow-wrap: anywhere; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 4px 14px; margin: 0 0 14px; font-size: 13px; }
    dt { font-weight: 600; color: #5f7477; }
    dd { margin: 0; overflow-wrap: anywhere; white-space: pre-line; }
  `,
})
export class BlockUnitDialog {
  private readonly api = inject(DashboardApi);

  readonly unit = input.required<Row>();
  readonly closed = output<void>();
  /** Blocked or unblocked: the message for the page. */
  readonly done = output<string>();

  protected readonly reasons = ['SHIFTED', 'CLOSED', 'COMPLAINT', 'OTHER'] as const;
  protected readonly nameOf = blockReason;
  protected readonly zedId = computed(() => text(this.unit(), 'ZedId'));
  protected readonly blocked = computed(() => !!this.unit()['BlockedOn']);
  protected readonly reasonOf = computed(() => blockReason(text(this.unit(), 'BlockReason')));

  protected readonly running = signal<boolean | null>(null);
  protected readonly reason = signal('');
  protected readonly newZedId = signal('');
  protected readonly newUnit = signal<NewUnit | null>(null);
  protected readonly findError = signal('');
  protected readonly finding = signal(false);
  protected readonly remarks = signal('');
  protected readonly error = signal('');
  protected readonly saving = signal(false);

  protected readonly ready = computed(() => !this.saving() && !!this.remarks().trim()
    && (this.blocked() || (this.running() !== null && !!this.reason() && (this.reason() !== 'SHIFTED' || !!this.newUnit()))));

  protected escape(): void {
    if (!this.saving()) this.closed.emit();
  }

  protected typed(value: string): void {
    this.newZedId.set(value);
    this.newUnit.set(null);
    this.findError.set('');
  }

  protected async find(): Promise<void> {
    const asked = this.newZedId();
    this.finding.set(true);
    this.findError.set('');
    try {
      const unit = await firstValueFrom(this.api.newUnit(this.zedId(), asked.trim()));
      if (this.newZedId() === asked) this.newUnit.set(unit);
    } catch (err) {
      if (this.newZedId() === asked) this.findError.set(apiErrorMessage(err));
    } finally {
      this.finding.set(false);
    }
  }

  protected async submit(): Promise<void> {
    if (!this.ready()) return;
    this.saving.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.blocked()
        ? this.api.unblock(this.zedId(), this.remarks().trim())
        : this.api.block(this.zedId(), {
            reason: this.reason(), remarks: this.remarks().trim(), newZedId: this.reason() === 'SHIFTED' ? this.newUnit()!.zedId : null, confirmRunning: this.running() === true,
          }));
      this.done.emit(`${this.zedId()}: ${r.message}`);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }
}
