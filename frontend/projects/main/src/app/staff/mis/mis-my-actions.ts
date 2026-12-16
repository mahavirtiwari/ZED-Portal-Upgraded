import { HttpClient } from '@angular/common/http';
import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe } from '../../content/page-text';
import { SideDrawer } from '../side-drawer';
import { MIS_MY_API, MisActionStatus, MisMyAction, actionStatusText, dayText } from './mis.api';

interface AtrForm { actionId: number; agenda: string; action: string; atr: string; status: MisActionStatus }

/**
 * 2026-12-05 (MoM / ATR, migration 0141): the owner's action items of the review meetings on My Targets (open ones first, then by
 * deadline; an open item past its deadline is overdue, red); the owner writes each item's Action Taken Report and status in the right
 * panel. The same is offered to an owner without a login through the monthly e-mail link.
 */
@Component({
  selector: 'zed-mis-my-actions',
  imports: [TextPipe, FormsModule, SideDrawer],
  template: `
    <section class="ma-box" aria-labelledby="ma-h">
      <h3 id="ma-h">{{ 'My action items' | t: 'staff.mis.my.actionsHeading' }}</h3>
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
      <table class="table table-zed ma-table">
        <thead><tr>
          <th>{{ 'Meeting' | t: 'staff.mis.mom.column.meeting' }}</th>
          <th>{{ 'Agenda' | t: 'staff.mis.mom.column.agenda' }}</th>
          <th>{{ 'Action' | t: 'staff.mis.mom.column.action' }}</th>
          <th>{{ 'Deadline' | t: 'staff.mis.mom.column.deadline' }}</th>
          <th>{{ 'ATR' | t: 'staff.mis.mom.column.atr' }}</th>
          <th>{{ 'Status' | t: 'staff.mis.mom.column.status' }}</th>
          <th></th>
        </tr></thead>
        <tbody>
          @for (a of items(); track a.item.actionId) {
            <tr [attr.data-action]="a.item.actionId" [class.overdue]="a.item.overdue">
              <td>{{ day(a.meetingDate) }}<small class="sub">{{ a.meetingTitle }}</small></td>
              <td>{{ a.item.agenda }}</td>
              <td>{{ a.item.action }}</td>
              <td [class.late]="a.item.overdue">{{ day(a.item.deadline) }}@if (a.item.overdue) { <small class="sub late">{{ 'Overdue' | t: 'staff.mis.mom.status.overdue' }}</small> }</td>
              <td>{{ a.item.atr || '–' }}</td>
              <td><span [class]="'chip ' + a.item.status">{{ statusText(a.item.status) }}</span></td>
              <td><button type="button" class="btn btn-primary ma-btn" (click)="open(a)">{{ 'Update ATR' | t: 'staff.mis.my.atrButton' }}</button></td>
            </tr>
          } @empty {
            <tr><td colspan="7"><div class="no-data">{{ 'No action items are given to you' | t: 'staff.mis.my.noActions' }}</div></td></tr>
          }
        </tbody>
      </table>
    </section>
    @if (editing(); as f) {
      <zed-side-drawer id="mis-atr" [title]="'Action Taken Report' | t: 'staff.mis.my.atrTitle'" [subtitle]="f.agenda" (closed)="editing.set(null)">
        @if (formError()) { <div class="alert alert-danger" role="alert">{{ formError() }}</div> }
        <p class="ma-action">{{ f.action }}</p>
        <label class="form-label" for="ma-atr">{{ 'Action Taken Report (ATR)' | t: 'staff.mis.mom.form.atr' }}</label>
        <textarea id="ma-atr" class="form-control" rows="6" maxlength="4000" [(ngModel)]="f.atr"></textarea>
        <label class="form-label" for="ma-status">{{ 'Status' | t: 'staff.mis.mom.column.status' }}</label>
        <select id="ma-status" class="form-select" [(ngModel)]="f.status">
          @for (s of statuses; track s) { <option [value]="s">{{ statusText(s) }}</option> }
        </select>
        <div drawer-foot class="ma-foot">
          <button type="button" class="btn btn-outline-secondary" (click)="editing.set(null)">{{ 'Cancel' | t: 'staff.mis.mom.cancelButton' }}</button>
          <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="save(f)">{{ busy() ? ('Saving…' | t: 'staff.mis.mom.saving') : ('Save' | t: 'staff.mis.mom.saveButton') }}</button>
        </div>
      </zed-side-drawer>
    }
  `,
  styles: `
    .ma-box { background: #fff; border: 1px solid #dde7e8; border-radius: 14px; box-shadow: 0 3px 10px rgba(16, 61, 64, .06); padding: 12px 18px; margin-bottom: 16px; }
    .ma-box h3 { margin: 0 0 10px; font-size: 15.5px; font-weight: 700; color: var(--zt-ink); }
    .ma-table { margin: 0; font-size: 12.5px; width: 100%; }
    .ma-table td, .ma-table th { padding: 7px 8px; vertical-align: top; overflow-wrap: anywhere; }
    .ma-table tr.overdue td { background: #fdf3f2; }
    .late { color: #c0392b; font-weight: 700; }
    .sub { display: block; font-size: 11px; font-weight: 400; color: #6f8487; }
    .sub.late { color: #c0392b; font-weight: 700; }
    .chip { display: inline-block; padding: 2px 9px; border-radius: 12px; font-size: 11.5px; font-weight: 700; white-space: nowrap; background: #edf1f1; color: #4b6064; }
    .chip.InProgress { background: #fcf1dc; color: #94600f; }
    .chip.Closed { background: #e3f3e9; color: #2e7d4f; }
    .ma-btn { font-size: 12.5px; padding: 4px 12px; text-transform: none; }
    .ma-action { font-size: 13px; color: var(--zt-ink); overflow-wrap: anywhere; }
    .form-label { display: block; margin: 10px 0 4px; font-size: 11.5px; font-weight: 600; color: #6f8487; }
    .form-select, .form-control { font-size: 13px; }
    .ma-foot { width: 100%; display: flex; justify-content: flex-end; gap: 10px; }
  `,
})
export class MisMyActions {
  private readonly http = inject(HttpClient);

  /** The API of the owner's items (My Targets). */
  readonly api = input(MIS_MY_API);

  protected readonly items = signal<MisMyAction[]>([]);
  protected readonly editing = signal<AtrForm | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected readonly formError = signal('');
  protected readonly day = dayText;
  protected readonly statusText = actionStatusText;
  protected readonly statuses: MisActionStatus[] = ['Open', 'InProgress', 'Closed'];

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      this.items.set(await firstValueFrom(this.http.get<MisMyAction[]>(`${this.api()}/actions`)));
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected open(a: MisMyAction): void {
    this.formError.set('');
    this.editing.set({ actionId: a.item.actionId, agenda: a.item.agenda, action: a.item.action, atr: a.item.atr ?? '', status: a.item.status });
  }

  protected async save(f: AtrForm): Promise<void> {
    this.busy.set(true);
    this.formError.set('');
    try {
      const r = await firstValueFrom(this.http.put<MessageResponse>(`${this.api()}/actions/${f.actionId}`, { atr: f.atr, status: f.status }));
      this.editing.set(null);
      this.success.set(r.message);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
