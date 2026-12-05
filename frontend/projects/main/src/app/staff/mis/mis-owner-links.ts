import { DatePipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { TextPipe, t } from '../../content/page-text';
import { ConfirmService } from '../confirm-dialog';
import { MIS_TARGETS_API, monthLabel } from './mis.api';

/** GET api/staff/mis-targets/owner-links (MisOwnerLinksController.LinksResponse). */
export interface MisOwnerLinksResponse {
  settings: { enabled: boolean; day: number; days: number };
  canChangeSettings: boolean;
  currentMonth: string;
  links: { linkId: number; ownerId: number; ownerName: string; monthStart: string; email: string; sentOn: string; sentBy: string; expiresOn: string; usedOn: string | null; expired: boolean }[];
  owners: { ownerId: number; name: string; email: string | null; sentThisMonth: boolean }[];
}

const API = `${MIS_TARGETS_API}/owner-links`;

/**
 * 2026-12-05 (owner e-mail links, migration 0140): MIS Targets → Monthly snapshot and mail → Owner links. Each month, from the
 * Admin's day, the owners without a portal login get a secure link by e-mail (template in Email Templates → MIS) to enter their own
 * values, notes and ATRs without a sign-in or PIN; the link works for the Admin's number of days. "Send now" sends this month's link
 * again; the list shows what was sent and when a link was last used.
 */
@Component({
  selector: 'zed-mis-owner-links',
  imports: [TextPipe, FormsModule, DatePipe],
  template: `
    <section class="ol-box">
      <div class="ol-head">
        <h3>{{ 'Owner links' | t: 'staff.mis.links.heading' }}</h3>
        <button type="button" class="btn btn-primary" [disabled]="busy() || !data()?.owners?.length" (click)="send(null)">{{ "Send this month's links now" | t: 'staff.mis.links.sendAll' }}</button>
      </div>
      <p class="ol-muted">{{ 'The owners without a portal login get a secure link by e-mail each month to enter their own values, notes and Action Taken Reports. No sign-in or PIN is needed; the link stops working after the set days. The mail is in Email Templates → MIS.' | t: 'staff.mis.links.hint' }}</p>
      @if (error()) { <div class="alert alert-danger" role="alert">{{ error() }}</div> }
      @if (success()) { <div class="alert alert-success" role="status">{{ success() }}</div> }
      @if (data(); as d) {
        <div class="ol-settings">
          <label class="ol-check"><input type="checkbox" [(ngModel)]="form.enabled" [disabled]="!d.canChangeSettings" /> <span>{{ 'Send the links every month' | t: 'staff.mis.links.enabled' }}</span></label>
          <div>
            <label class="form-label" for="ol-day">{{ 'From day of the month' | t: 'staff.mis.links.day' }}</label>
            <input id="ol-day" type="number" class="form-control ol-num" min="1" max="28" [(ngModel)]="form.day" [disabled]="!d.canChangeSettings" />
          </div>
          <div>
            <label class="form-label" for="ol-days">{{ 'Link works for (days)' | t: 'staff.mis.links.days' }}</label>
            <input id="ol-days" type="number" class="form-control ol-num" min="1" max="60" [(ngModel)]="form.days" [disabled]="!d.canChangeSettings" />
          </div>
          @if (d.canChangeSettings) {
            <button type="button" class="btn btn-outline-primary" [disabled]="busy()" (click)="saveSettings()">{{ 'Save settings' | t: 'staff.mis.links.saveSettings' }}</button>
          }
        </div>
        <h4>{{ 'Owners who get a link' | t: 'staff.mis.links.owners' }}</h4>
        <table class="table table-zed ol-table">
          <thead><tr>
            <th>{{ 'Owner' | t: 'staff.mis.column.owner' }}</th>
            <th>{{ 'E-mail' | t: 'staff.mis.links.email' }}</th>
            <th>{{ 'This month ({month})' | t: 'staff.mis.links.thisMonth' : { month: month(d.currentMonth) } }}</th>
            <th></th>
          </tr></thead>
          <tbody>
            @for (o of d.owners; track o.ownerId) {
              <tr [attr.data-owner]="o.ownerId">
                <td>{{ o.name }}</td>
                <td>{{ o.email }}</td>
                <td>{{ o.sentThisMonth ? ('Sent' | t: 'staff.mis.links.sent') : ('Not sent yet' | t: 'staff.mis.links.notSent') }}</td>
                <td><button type="button" class="ol-link" [disabled]="busy()" (click)="send(o.ownerId, o.name)">{{ o.sentThisMonth ? ('Send again' | t: 'staff.mis.links.sendAgain') : ('Send now' | t: 'staff.mis.links.sendOne') }}</button></td>
              </tr>
            } @empty {
              <tr><td colspan="4"><div class="no-data">{{ 'No owner without a login has an indicator to enter or an open action item' | t: 'staff.mis.links.noOwners' }}</div></td></tr>
            }
          </tbody>
        </table>
        <h4>{{ 'Links sent' | t: 'staff.mis.links.sentHeading' }}</h4>
        <table class="table table-zed ol-table">
          <thead><tr>
            <th>{{ 'Month' | t: 'staff.mis.column.month' }}</th>
            <th>{{ 'Owner' | t: 'staff.mis.column.owner' }}</th>
            <th>{{ 'Sent on' | t: 'staff.mis.links.sentOn' }}</th>
            <th>{{ 'Works until' | t: 'staff.mis.links.expiresOn' }}</th>
            <th>{{ 'Last used' | t: 'staff.mis.links.usedOn' }}</th>
          </tr></thead>
          <tbody>
            @for (l of d.links; track l.linkId) {
              <tr [attr.data-link]="l.linkId">
                <td>{{ month(l.monthStart) }}</td>
                <td>{{ l.ownerName }}<small class="sub">{{ l.email }}</small></td>
                <td>{{ l.sentOn | date: 'dd-MM-yyyy, h:mm a' }}<small class="sub">{{ l.sentBy }}</small></td>
                <td [class.ol-late]="l.expired">{{ l.expiresOn | date: 'dd-MM-yyyy' }}@if (l.expired) { <small class="sub">{{ 'expired' | t: 'staff.mis.links.expired' }}</small> }</td>
                <td>{{ l.usedOn ? (l.usedOn | date: 'dd-MM-yyyy, h:mm a') : ('Not used' | t: 'staff.mis.links.notUsed') }}</td>
              </tr>
            } @empty {
              <tr><td colspan="5"><div class="no-data">{{ 'No link sent yet' | t: 'staff.mis.links.none' }}</div></td></tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: `
    .ol-box { display: block; background: #fff; border: 1px solid #dde7e8; border-radius: 14px; box-shadow: 0 3px 10px rgba(16, 61, 64, .06); padding: 12px 18px 16px; margin-bottom: 18px; }
    .ol-head { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 8px; }
    .ol-head h3 { margin: 0; font-size: 15.5px; font-weight: 700; color: #17373b; }
    h4 { margin: 16px 0 8px; font-size: 13.5px; font-weight: 700; color: #17373b; }
    .ol-muted { margin: 6px 0 10px; font-size: 12.5px; color: #6f8487; }
    .ol-settings { display: flex; flex-wrap: wrap; gap: 10px 18px; align-items: flex-end; }
    .ol-check { display: flex; gap: 8px; align-items: center; font-size: 13px; color: #17373b; }
    .form-label { display: block; margin: 0 0 4px; font-size: 11.5px; font-weight: 600; color: #6f8487; }
    .ol-num { width: 120px; font-size: 13px; }
    .ol-table { margin: 0; font-size: 12.5px; width: 100%; }
    .ol-table td, .ol-table th { padding: 6px 8px; vertical-align: top; overflow-wrap: anywhere; }
    .sub { display: block; font-size: 11px; color: #6f8487; }
    .ol-late { color: #c0392b; }
    .ol-link { border: 0; background: none; padding: 0; font-weight: 700; color: #24666b; }
  `,
})
export class MisOwnerLinks {
  private readonly http = inject(HttpClient);
  private readonly confirms = inject(ConfirmService);

  protected readonly data = signal<MisOwnerLinksResponse | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');
  protected form = { enabled: false, day: 25, days: 14 };
  protected readonly month = monthLabel;

  constructor() {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<MisOwnerLinksResponse>(API));
      this.data.set(d);
      this.form = { ...d.settings };
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    }
  }

  protected async saveSettings(): Promise<void> {
    await this.run(() => firstValueFrom(this.http.put<MessageResponse>(`${API}/settings`, this.form)));
  }

  protected async send(ownerId: number | null, name = ''): Promise<void> {
    if (!(await this.confirms.ask({
      title: ownerId === null ? t('staff.mis.links.sendAllTitle', "Send this month's links now?") : t('staff.mis.links.sendOneTitle', 'Send the link to {name}?', { name }),
      message: t('staff.mis.links.sendMessage', 'A new link is mailed; a link sent before keeps working until its own date.'),
      confirmLabel: t('staff.mis.links.sendButton', 'Send'),
    }))) return;
    await this.run(() => firstValueFrom(this.http.post<MessageResponse>(`${API}/send`, { ownerId })));
  }

  private async run(call: () => Promise<MessageResponse>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      this.success.set((await call()).message);
      await this.load();
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
