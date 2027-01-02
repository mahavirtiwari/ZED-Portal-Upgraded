import { Component, OnInit, inject, output, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe } from '../../content/page-text';
import { PagerComponent, ServerPager } from '../pager';
import { SideDrawer } from '../side-drawer';
import { DashboardApi, DeactivatedUnit } from './dashboard.api';

/**
 * 2027-01-02 (the user on rule 110: "I found no "bring back" button there": "Yes, please implement this."): the units deactivated on
 * this portal, in the right-hand panel of Registered MSMEs, each with why, by whom and when, and "Bring back" with a reason.
 */
@Component({
  selector: 'zed-deactivated-units',
  imports: [DatePipe, FormsModule, PagerComponent, SideDrawer, TextPipe],
  host: { '(document:keydown.escape)': 'escape()' },
  template: `
    <zed-side-drawer id="deactivated-units" [medium]="true" [title]="'Deactivated units' | t: 'staff.deactivatedUnits.title'"
                     [subtitle]="'Units made inactive on this portal. A unit comes back with its levels, its case and its login as they were.' | t: 'staff.deactivatedUnits.subtitle'"
                     (closed)="closed.emit()">
      <form class="du-search" (ngSubmit)="search()">
        <input class="form-control" name="du-search" maxlength="50" [(ngModel)]="text" [attr.aria-label]="'Search by ZED ID or unit name' | t: 'staff.deactivatedUnits.searchLabel'"
               [placeholder]="'Search by ZED ID or unit name' | t: 'staff.deactivatedUnits.searchLabel'" />
        <button type="submit" class="btn btn-primary" [disabled]="loading()">{{ 'Search' | t: 'staff.deactivatedUnits.searchButton' }}</button>
      </form>
      @if (message()) { <div class="alert alert-success" role="status">{{ message() }}</div> }
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (loading()) { <p class="du-note" role="status">{{ 'Please wait ...' | t: 'staff.deactivatedUnits.loading' }}</p> }
      @for (u of rows(); track u.zedId) {
        <section class="du-card" [attr.data-unit]="u.zedId">
          <div class="du-head">
            <div>
              <strong>{{ u.unitName || u.zedId }}</strong>
              <span>{{ u.zedId }}@if (u.state) { · {{ u.state }} }@if (u.levels) { · {{ u.levels }} }</span>
            </div>
            @if (asking() !== u.zedId) {
              <button type="button" class="btn btn-primary" [disabled]="saving()" (click)="ask(u)">{{ 'Bring back' | t: 'staff.deactivatedUnits.bringBackButton' }}</button>
            }
          </div>
          <dl>
            <dt>{{ 'Reason' | t: 'staff.deactivatedUnits.reasonLabel' }}</dt><dd>{{ u.reason || '—' }}</dd>
            <dt>{{ 'Deactivated' | t: 'staff.deactivatedUnits.onLabel' }}</dt>
            <dd>{{ u.deactivatedOn ? (u.deactivatedOn | date: 'd MMM y, h:mm a') : ('Date not recorded' | t: 'staff.deactivatedUnits.noDate') }}@if (u.deactivatedBy) { · {{ u.deactivatedBy }} }</dd>
          </dl>
          @if (u.otherUnits) {
            <p class="du-warn" data-other-units>{{ 'An active unit has the same Udyam number and address: {units}. Bringing this unit back makes them duplicates.' | t: 'staff.deactivatedUnits.otherUnits' : { units: u.otherUnits } }}</p>
          }
          @if (!u.complete) {
            <p class="du-warn" data-incomplete>{{ 'Deactivated before the portal kept every detail. Some newer details of its case are missing: please check the case after bringing it back.' | t: 'staff.deactivatedUnits.incomplete' }}</p>
          }
          @if (asking() === u.zedId) {
            <div class="du-form">
              <label class="form-label" for="bringBackRemarks">{{ 'Reason for bringing the unit back' | t: 'staff.deactivatedUnits.remarksLabel' }}<span class="req">*</span></label>
              <textarea id="bringBackRemarks" class="form-control" rows="3" maxlength="2000" [(ngModel)]="remarks"></textarea>
              @if (formError()) { <div class="alert alert-danger mt-2" role="alert">{{ formError() }}</div> }
              <div class="du-actions">
                <button type="button" class="btn btn-default" [disabled]="saving()" (click)="asking.set('')">{{ 'Cancel' | t: 'staff.deactivatedUnits.cancelButton' }}</button>
                <button type="button" class="btn btn-primary" [disabled]="!remarks.trim() || saving()" (click)="bringBack(u)">{{ 'Yes, bring back' | t: 'staff.deactivatedUnits.confirmButton' }}</button>
              </div>
            </div>
          }
        </section>
      } @empty {
        @if (!loading() && !error()) { <div class="no-data">{{ 'No deactivated unit found.' | t: 'staff.deactivatedUnits.empty' }}</div> }
      }
      @if (pager.total() > pager.pageSize()) { <zed-pager [pager]="pager" [sizes]="[20, 50, 100]" /> }
    </zed-side-drawer>
  `,
  styles: `
    .du-search { display: flex; gap: 10px; margin-bottom: 16px; }
    .du-search input { flex: 1; min-width: 0; }
    .du-note { color: #5f7477; }
    .du-card { border: 1px solid #dde7e8; border-radius: 12px; padding: 14px 16px; margin-bottom: 12px; background: #fff; }
    .du-head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
    .du-head > div { min-width: 0; }
    .du-head strong, .du-head span { display: block; overflow-wrap: anywhere; }
    .du-head span { margin-top: 2px; font-size: 12.5px; color: #5f7477; }
    .du-head .btn { flex: none; white-space: nowrap; }
    dl { display: grid; grid-template-columns: max-content 1fr; gap: 4px 14px; margin: 12px 0 0; font-size: 13px; }
    dt { font-weight: 600; color: #5f7477; }
    dd { margin: 0; overflow-wrap: anywhere; white-space: pre-line; }
    .du-warn { margin: 12px 0 0; padding: 9px 12px; border-radius: 8px; background: #fff6df; color: #6b4700; font-size: 12.5px; overflow-wrap: anywhere; }
    .du-form { margin-top: 14px; padding-top: 14px; border-top: 1px solid #e6eeee; }
    .du-actions { display: flex; justify-content: flex-end; gap: 10px; margin-top: 12px; }
    @media (max-width: 575.98px) { .du-head { flex-direction: column; } .du-head .btn { width: 100%; } }
  `,
})
export class DeactivatedUnitsPanel implements OnInit {
  private readonly api = inject(DashboardApi);

  readonly closed = output<void>();
  /** A unit is active again (its ZED ID): the list behind reads its rows again. */
  readonly broughtBack = output<string>();

  protected text = '';
  protected readonly pager = new ServerPager(20, () => void this.load());
  protected readonly rows = signal<DeactivatedUnit[]>([]);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly message = signal('');
  protected readonly asking = signal('');
  protected remarks = '';
  protected readonly saving = signal(false);
  protected readonly formError = signal('');

  ngOnInit(): void {
    void this.load();
  }

  protected search(): void {
    this.message.set('');
    this.pager.reset();
    void this.load();
  }

  protected escape(): void {
    if (this.saving()) return;
    if (this.asking()) this.asking.set('');
    else this.closed.emit();
  }

  protected ask(u: DeactivatedUnit): void {
    this.remarks = '';
    this.formError.set('');
    this.message.set('');
    this.asking.set(u.zedId);
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    this.asking.set('');
    try {
      const r = await firstValueFrom(this.api.deactivated(this.text.trim(), this.pager.pageNo(), this.pager.pageSize()));
      this.rows.set(r.rows ?? []);
      this.pager.total.set(r.totalCounts ?? 0);
    } catch (err) {
      this.rows.set([]);
      this.error.set(apiErrorMessage(err));
    } finally {
      this.loading.set(false);
    }
  }

  protected async bringBack(u: DeactivatedUnit): Promise<void> {
    if (!this.remarks.trim() || this.saving()) return;
    this.saving.set(true);
    this.formError.set('');
    try {
      const r = await firstValueFrom(this.api.bringBack(u.zedId, this.remarks.trim()));
      this.message.set(`${u.zedId}: ${r.message}`);
      this.broughtBack.emit(u.zedId);
      await this.load();
    } catch (err) {
      this.formError.set(apiErrorMessage(err));
    } finally {
      this.saving.set(false);
    }
  }
}
