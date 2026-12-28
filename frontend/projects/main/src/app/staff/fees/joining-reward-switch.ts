import { formatDate } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MessageResponse, apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ADMIN_PORTALS, AdminPortalService } from '../admin-portal';
import { ConfirmService } from '../confirm-dialog';
import { TextPipe, t } from '../../content/page-text';
import { indianTime } from '../utc-time';
import { FeesApi, JoiningRewardSwitch } from './fees.api';

/**
 * 2026-12-03 (the product owner: "in applicant portal during apply joining reward button is still visible. Please provide the
 * option to switch off the same. Check in mobile app also"): Master → Payments, the joining reward on or off for the portal of
 * the switch above (each portal keeps its own: ZED Certification for the certification payment, Consultancy for handholding,
 * Surveillance for the surveillance fee). Off: the MSME no longer sees or can apply it on the payment pages and in the ZED MSME
 * app (the server leaves the reward row out), and the Joining Reward card of "My Incentives" is hidden. 2026-12-29 (the user):
 * with effective dates, and in every case only within 1 year from the unit's registration (fixed on the server). Styles: the
 * .jr-switch block of styles/_staff-shared.scss (the fee page's own styles are at the 8 kB budget).
 */
@Component({
  selector: 'zed-joining-reward-switch',
  imports: [FormsModule, TextPipe],
  template: `
    <section class="zed-card jr-switch" [class.is-off]="!!state() && state()?.status !== 'on'" [class.is-later]="state()?.status === 'future'" aria-labelledby="jr-switch-title" data-joining-reward>
      <div class="jr-row">
        <div class="jr-text">
          <h5 class="fs-h jr-title" id="jr-switch-title">{{ 'Joining reward' | t: 'staff.feeStructure.reward.title' }}
            @if (state(); as s) {
              <span class="jr-state" [class.is-off]="s.status !== 'on'" [class.is-later]="s.status === 'future'" data-reward-state>
                @switch (s.status) {
                  @case ('future') { {{ 'On, starts later' | t: 'staff.feeStructure.reward.futureChip' }} }
                  @case ('ended') { {{ 'On, but ended' | t: 'staff.feeStructure.reward.endedChip' }} }
                  @case ('off') { {{ 'Off' | t: 'staff.feeStructure.reward.offChip' }} }
                  @default { {{ 'On' | t: 'staff.feeStructure.reward.onChip' }} }
                }
              </span>
            }
          </h5>
          @if (state(); as s) {
            <p class="jr-note">{{ note() }}</p>
            <p class="jr-note jr-year" data-reward-year>{{ 'In every case, a unit can use it only within 1 year from its date of registration. This limit is fixed and cannot be changed here.' | t: 'staff.feeStructure.reward.yearNote' }}</p>
            @if (s.updatedBy) {
              <p class="jr-changed">{{ 'Last changed by {user} on {date}.' | t: 'staff.feeStructure.reward.changed' : { user: s.updatedBy, date: when(s.updatedOn) } }}</p>
            }
          }
        </div>
        @if (state(); as s) {
          @if (s.enabled) {
            <button type="button" class="btn btn-danger" [disabled]="busy()" (click)="change(false)" data-reward-off>{{ 'Switch Off' | t: 'staff.feeStructure.reward.offButton' }}</button>
          } @else {
            <button type="button" class="btn btn-primary" [disabled]="busy()" (click)="change(true)" data-reward-on>{{ 'Switch On' | t: 'staff.feeStructure.reward.onButton' }}</button>
          }
        }
      </div>
      @if (state()) {
        <div class="jr-dates" data-reward-dates>
          <div class="jr-date">
            <label class="form-label" for="jr-from">{{ 'Effective from (optional)' | t: 'staff.feeStructure.reward.from.label' }}</label>
            <input type="date" class="form-control" id="jr-from" min="2020-01-01" max="2100-12-31" [disabled]="busy()" [ngModel]="from()" (ngModelChange)="from.set($event ?? '')" />
          </div>
          <div class="jr-date">
            <label class="form-label" for="jr-to">{{ 'Effective to (optional)' | t: 'staff.feeStructure.reward.to.label' }}</label>
            <input type="date" class="form-control" id="jr-to" min="2020-01-01" max="2100-12-31" [disabled]="busy()" [ngModel]="to()" (ngModelChange)="to.set($event ?? '')" />
          </div>
          <button type="button" class="btn btn-primary" [disabled]="busy() || !datesChanged()" (click)="saveDates()" data-reward-save-dates>{{ 'Save Dates' | t: 'staff.feeStructure.reward.datesButton' }}</button>
          <p class="jr-hint">{{ 'Both days are included. Leave a date blank for no limit. The dates apply only while the joining reward is on.' | t: 'staff.feeStructure.reward.datesHint' }}</p>
        </div>
      }
      @if (error()) { <div class="alert alert-danger jr-alert" role="alert">{{ error() }}</div> }
      @if (success()) { <div class="alert alert-success jr-alert" role="status">{{ success() }}</div> }
    </section>
  `,
})
export class JoiningRewardSwitchComponent {
  private readonly api = inject(FeesApi);
  private readonly confirms = inject(ConfirmService);
  /** The portal whose switch this is (the portal switch on main; the build's own elsewhere). */
  private readonly portalName = (() => {
    const key = inject(AdminPortalService).effective();
    return ADMIN_PORTALS.find((p) => p.key === key)?.name ?? '';
  })();

  protected readonly state = signal<JoiningRewardSwitch | null>(null);
  /** The date fields (yyyy-MM-dd; blank: no limit). */
  protected readonly from = signal('');
  protected readonly to = signal('');
  protected readonly datesChanged = computed(() => this.from() !== (this.state()?.from ?? '') || this.to() !== (this.state()?.to ?? ''));
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');

  protected readonly note = computed(() => {
    const s = this.state();
    if (s?.status === 'future') {
      return t('staff.feeStructure.reward.futureNote',
        'Switched on for {portal}, but it starts on {date}. Until then units do not see the joining reward and cannot apply it.',
        { portal: this.portalName, date: this.day(s.from) });
    }
    if (s?.status === 'ended') {
      return t('staff.feeStructure.reward.endedNote',
        'Switched on for {portal}, but it ended on {date}: units no longer see the joining reward and cannot apply it. Payments already made keep their reward.',
        { portal: this.portalName, date: this.day(s.to) });
    }
    return s?.status === 'off'
      ? t('staff.feeStructure.reward.offNote',
        'Switched off for {portal}: units do not see the joining reward on the payment page or in the ZED MSME app, and cannot apply it. Payments already made keep their reward.',
        { portal: this.portalName })
      : t('staff.feeStructure.reward.onNote',
        'On for {portal}: units that have not used the joining reward can apply it on the payment page and in the ZED MSME app. Switch it off to stop offering it.',
        { portal: this.portalName });
  });

  constructor() {
    void this.load();
  }

  protected when(utc: string | null): string {
    return indianTime(utc);
  }

  private day(iso: string | null): string {
    return iso ? formatDate(iso, 'dd MMM yyyy', 'en-US') : '';
  }

  /** The dates only; the switch stays as it is. */
  protected async saveDates(): Promise<void> {
    this.error.set('');
    this.success.set('');
    if (this.from() && this.to() && this.to() < this.from()) {
      this.error.set(t('staff.feeStructure.reward.dateOrderError', 'The end date cannot be before the start date.'));
      return;
    }
    await this.save(this.api.saveJoiningRewardDates(this.from() || null, this.to() || null), true);
  }

  protected async change(enabled: boolean): Promise<void> {
    const ok = await this.confirms.ask(enabled
      ? {
        title: t('staff.feeStructure.reward.confirmOn.title', 'Switch the Joining Reward On?'),
        message: t('staff.feeStructure.reward.confirmOn.message', 'Units of {portal} that have not used it can apply it again on the payment page and in the ZED MSME app.', { portal: this.portalName }),
        confirmLabel: t('staff.feeStructure.reward.confirmOn.button', 'Switch On'),
      }
      : {
        title: t('staff.feeStructure.reward.confirmOff.title', 'Switch the Joining Reward Off?'),
        message: t('staff.feeStructure.reward.confirmOff.message', 'Units of {portal} will no longer see it or be able to apply it, on the web and in the ZED MSME app. Payments already made keep their reward. You can switch it on again at any time.', { portal: this.portalName }),
        confirmLabel: t('staff.feeStructure.reward.confirmOff.button', 'Switch Off'),
        danger: true,
      });
    if (!ok) return;
    this.error.set('');
    this.success.set('');
    await this.save(this.api.switchJoiningReward(enabled), !this.datesChanged());
  }

  /** Saves and reads the rule again; dates typed but not saved are kept unless <refreshDates>. */
  private async save(call: Observable<MessageResponse>, refreshDates: boolean): Promise<void> {
    this.busy.set(true);
    try {
      const r = await firstValueFrom(call);
      await this.load(refreshDates);
      this.success.set(r.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(refreshDates = true): Promise<void> {
    try {
      const s = await firstValueFrom(this.api.joiningReward());
      this.state.set(s);
      if (refreshDates) {
        this.from.set(s.from ?? '');
        this.to.set(s.to ?? '');
      }
    } catch (err) {
      this.state.set(null);
      this.error.set(apiErrorMessage(err));
    }
  }
}
