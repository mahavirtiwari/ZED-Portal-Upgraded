import { HttpClient } from '@angular/common/http';
import { Component, OnInit, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ToastService } from '../toast';
import { TextPipe, t } from '../../content/page-text';

/** Under the TAT route: the portal switch sends it to the chosen portal (TatOverdueMailController). */
export const OVERDUE_MAIL_API = '/api/staff/settings/tat/overdue-mail';
/** The incentive applications' digest (main portal, IncentiveOverdueMailController). */
export const INCENTIVE_OVERDUE_MAIL_API = '/api/staff/incentives-tat/overdue-mail';

/** GET …/overdue-mail. */
export interface OverdueMailSettings {
  on: boolean;
  /** "HH:mm". */
  at: string;
  defaultAt: string;
  /** yyyy-MM-dd of the last digest; null = never. */
  lastDay: string | null;
  overdueCases: number | null;
  owners: number | null;
  noEmail: number | null;
}

/**
 * 2026-12-05 (daily overdue mail): Administration → TAT (and Incentive TAT), the card "Daily overdue mail" — the switch and the time of
 * the day the portal mails each agency, assessor, consulting organisation, consultant, incentive agency or verification officer the
 * cases they hold past the TAT (one digest each; nothing on a day with nothing overdue; never to a unit). Off until the Admin turns it on.
 */
@Component({
  selector: 'zed-tat-overdue-mail',
  imports: [FormsModule, DatePipe, TextPipe],
  template: `
    @if (data(); as d) {
      <div class="zed-card to-card" data-overdue-mail>
        <h3 class="to-h">{{ 'Daily overdue mail' | t: 'staff.tat.overdueMail.heading' }}</h3>
        <p class="to-note">
          @if (incentives()) {
            {{ 'Once a day, each incentive agency and verification officer gets one mail listing the applications they hold past the TAT: ZED ID, unit, scheme, current status, days late and a link. Nothing is sent on a day with nothing overdue, and never to a unit.' | t: 'staff.tat.overdueMail.noteIncentives' }}
          } @else {
            {{ 'Once a day, each agency, assessor, consulting organisation and consultant gets one mail listing the cases they hold past the TAT: ZED ID, unit, level, current status, days late and a link. Nothing is sent on a day with nothing overdue, and never to a unit.' | t: 'staff.tat.overdueMail.note' }}
          }
        </p>
        <div class="to-row">
          <label class="form-check to-switch">
            <input type="checkbox" class="form-check-input" [ngModel]="on()" (ngModelChange)="on.set($event); dirty.set(true)" data-overdue-on />
            <span class="form-check-label">{{ 'Send the daily overdue mail' | t: 'staff.tat.overdueMail.on' }}</span>
          </label>
          <label class="to-time">
            <span class="form-label">{{ 'Send at' | t: 'staff.tat.overdueMail.at' }}</span>
            <input type="time" class="form-control" [ngModel]="at()" (ngModelChange)="at.set($event); dirty.set(true)" data-overdue-at />
          </label>
        </div>
        <p class="to-now" data-overdue-now>
          @if (d.overdueCases === null) {
            {{ 'The cases could not be read just now.' | t: 'staff.tat.overdueMail.unreadable' }}
          } @else if (d.overdueCases === 0) {
            {{ 'Nothing is past the TAT right now: no mail would go out today.' | t: 'staff.tat.overdueMail.nothing' }}
          } @else {
            {{ 'Past the TAT right now: {cases}. Holders who would get a mail today: {owners}.' | t: 'staff.tat.overdueMail.now' : { cases: d.overdueCases, owners: d.owners ?? 0 } }}
            @if (d.noEmail) { <span class="to-warn">{{ 'Holders without an e-mail on their login (no mail for them): {count}.' | t: 'staff.tat.overdueMail.noEmail' : { count: d.noEmail } }}</span> }
          }
        </p>
        <div class="to-foot">
          <small class="text-muted">
            @if (d.lastDay) { {{ 'Last sent on {date}.' | t: 'staff.tat.overdueMail.last' : { date: (d.lastDay | date: 'd MMM y') ?? d.lastDay } }} }
            @else { {{ 'Not sent yet.' | t: 'staff.tat.overdueMail.never' }} }
            {{ 'The wording is in Administration → Email Templates.' | t: 'staff.tat.overdueMail.template' }}
          </small>
          <button type="button" class="btn btn-primary" [disabled]="!dirty() || busy()" (click)="save()" data-save-overdue>{{ 'Save overdue mail' | t: 'staff.tat.overdueMail.saveButton' }}</button>
        </div>
      </div>
    }
  `,
  styles: `
    .to-card { padding: 16px 18px; margin-bottom: 18px; }
    .to-h { margin: 0 0 6px; font-size: 17px; font-weight: 700; color: var(--zt-ink, #173f44); }
    .to-note { margin: 0 0 12px; color: #4f6669; font-size: 13px; }
    .to-row { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 12px 28px; }
    .to-switch { display: flex; align-items: center; gap: 8px; margin: 0 0 8px; font-size: 13px; }
    .to-time { display: block; margin: 0; }
    .to-time .form-label { display: block; margin-bottom: 5px; font-size: 12px; font-weight: 600; color: #4f6669; }
    .to-time input { width: 150px; }
    .to-now { margin: 12px 0 0; font-size: 13px; color: var(--zt-ink, #173f44); }
    .to-warn { display: block; color: #b54708; }
    .to-foot { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 10px; margin-top: 12px; }
  `,
})
export class TatOverdueMailCard implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly toast = inject(ToastService);

  /** The incentive applications' digest (Incentive TAT) instead of the portal's module. */
  readonly incentives = input(false);

  protected readonly data = signal<OverdueMailSettings | null>(null);
  protected readonly on = signal(false);
  protected readonly at = signal('09:00');
  protected readonly dirty = signal(false);
  protected readonly busy = signal(false);

  private api(): string {
    return this.incentives() ? INCENTIVE_OVERDUE_MAIL_API : OVERDUE_MAIL_API;
  }

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    try {
      const d = await firstValueFrom(this.http.get<OverdueMailSettings>(this.api()));
      this.data.set(d);
      this.on.set(d.on);
      this.at.set(d.at || d.defaultAt);
      this.dirty.set(false);
    } catch {
      // An older portal without the endpoint: no card.
      this.data.set(null);
    }
  }

  protected async save(): Promise<void> {
    const title = t('staff.tat.overdueMail.toast.title', 'Daily overdue mail');
    if (!/^([01]\d|2[0-3]):[0-5]\d$/.test(this.at() ?? '')) {
      this.toast.error(title, t('staff.tat.overdueMail.toast.time', 'Enter the time of day to send it, for example 09:00.'));
      return;
    }
    this.busy.set(true);
    try {
      const res = await firstValueFrom(this.http.put<MessageResponse>(this.api(), { on: this.on(), at: this.at() }));
      this.toast.success(title, res.message);
      await this.load();
    } catch (err) {
      this.toast.error(title, apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }
}
