import { HttpClient } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ClientPager, PagerComponent } from '../pager';

export interface UnsentInvoice {
  module: 'ZED' | 'CONSULTANCY' | 'SURVEILLANCE';
  paymentId: number;
  zedId: string;
  unitName: string | null;
  certification: string;
  milestone: number | null;
  invoiceNo: string;
  paidOn: string;
  missing: 'both' | 'invoice' | 'receipt';
  /** "waiting": the portal sends it itself within minutes; "failed": refused, the Admin sends it again. */
  status: 'waiting' | 'failed';
  problem: string | null;
}

/**
 * 2026-12-29 (the user, rule 8): the payments with an invoice number that the finance system (QCI ERP) has not accepted, with the
 * reason and Send again. Part of Payment Gateway and Invoices, shown while invoices are on.
 */
@Component({
  selector: 'zed-unsent-invoices',
  imports: [DatePipe, PagerComponent, TextPipe],
  template: `
    <section class="zed-card" aria-labelledby="ui-title">
      <div class="head">
        <h5 class="card-title m-0" id="ui-title">{{ 'Not yet in the finance system' | t: 'staff.unsentInvoices.title' }}</h5>
        <button type="button" class="btn btn-outline-primary btn-sm" [disabled]="busy()" (click)="load()">{{ 'Refresh' | t: 'staff.unsentInvoices.refreshButton' }}</button>
      </div>
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
      @if (loaded()) {
        @if (rows.all().length) {
          <div class="list-card phone-cards">
          <div class="table-responsive">
            <table class="table table-zed">
              <thead>
                <tr><th>{{ 'Unit' | t: 'staff.unsentInvoices.column.unit' }}</th><th>{{ 'Payment' | t: 'staff.unsentInvoices.column.payment' }}</th><th>{{ 'Invoice number' | t: 'staff.unsentInvoices.column.invoice' }}</th><th>{{ 'Status' | t: 'staff.unsentInvoices.column.status' }}</th><th>{{ 'Action' | t: 'staff.unsentInvoices.column.action' }}</th></tr>
              </thead>
              <tbody>
                @for (r of rows.page(); track r.module + r.paymentId) {
                  <tr>
                    <td class="pc-unit" [attr.data-label]="'Unit' | t: 'staff.unsentInvoices.column.unit'"><span><strong>{{ r.unitName || r.zedId }}</strong><small class="d-block">{{ r.zedId }}</small></span></td>
                    <td class="pc-half" [attr.data-label]="'Payment' | t: 'staff.unsentInvoices.column.payment'"><span>{{ payment(r) }}<small class="d-block">{{ r.paidOn | date: 'dd MMM yyyy, HH:mm' }}</small></span></td>
                    <td class="pc-half" [attr.data-label]="'Invoice number' | t: 'staff.unsentInvoices.column.invoice'">{{ r.invoiceNo }}</td>
                    <td [attr.data-label]="'Status' | t: 'staff.unsentInvoices.column.status'"><span>
                      @if (r.status === 'failed') { <strong class="text-danger">{{ 'Not accepted' | t: 'staff.unsentInvoices.failedStatus' }}</strong><small class="d-block">{{ r.problem }}</small> }
                      @else { {{ 'Waiting: sent automatically' | t: 'staff.unsentInvoices.waitingStatus' }} }
                      @if (r.missing === 'receipt') { <small class="d-block">{{ 'The invoice is accepted; the receipt is not.' | t: 'staff.unsentInvoices.receiptNote' }}</small> }
                    </span></td>
                    <td class="pc-actions" [attr.data-label]="'Action' | t: 'staff.unsentInvoices.column.action'"><button type="button" class="btn btn-primary btn-sm" [disabled]="busy()" [attr.aria-label]="'Send invoice {no} again' | t: 'staff.unsentInvoices.sendAria' : { no: r.invoiceNo }" (click)="send(r)">{{ 'Send again' | t: 'staff.unsentInvoices.sendButton' }}</button></td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
          </div>
          <zed-pager [pager]="rows" />
        } @else {
          <p class="m-0">{{ 'Nothing is waiting: every payment with an invoice number has been sent.' | t: 'staff.unsentInvoices.empty' }}</p>
        }
      }
    </section>
  `,
  styles: `
    :host { display: block; margin-top: 16px; }
    .zed-card { margin: 0; }
    .head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; margin-bottom: 12px; }
    td { vertical-align: middle; overflow-wrap: anywhere; }
    small { font-size: 12.5px; color: #5f6f70; }
    td .btn { white-space: nowrap; }
  `,
})
export class UnsentInvoices {
  private readonly http = inject(HttpClient);
  private static readonly url = '/api/staff/settings/payment-gateway/invoices';

  protected readonly rows = new ClientPager<UnsentInvoice>(10);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');

  constructor() {
    void this.load();
  }

  protected payment(r: UnsentInvoice): string {
    if (r.module === 'SURVEILLANCE') return t('staff.unsentInvoices.surveillanceText', '{level} surveillance', { level: r.certification });
    if (r.module === 'CONSULTANCY') return t('staff.unsentInvoices.handholdingText', '{level} handholding, milestone {no}', { level: r.certification, no: r.milestone ?? '' });
    return t('staff.unsentInvoices.certificationText', '{level} certification', { level: r.certification });
  }

  protected async load(): Promise<void> {
    this.error.set('');
    this.success.set('');
    await this.work(() => this.fetch());
  }

  protected async send(r: UnsentInvoice): Promise<void> {
    this.error.set('');
    this.success.set('');
    await this.work(async () => {
      try {
        this.success.set((await firstValueFrom(this.http.post<MessageResponse>(`${UnsentInvoices.url}/send-again`, { module: r.module, paymentId: r.paymentId }))).message);
      } catch (err) {
        this.error.set(apiErrorMessage(err));
      }
      await this.fetch();
    });
  }

  private async fetch(): Promise<void> {
    this.rows.refresh(await firstValueFrom(this.http.get<UnsentInvoice[]>(`${UnsentInvoices.url}/unsent`)));
    this.loaded.set(true);
  }

  private async work(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    try {
      await action();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
