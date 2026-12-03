import { Component, computed, inject, signal } from '@angular/core';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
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
 * app (the server leaves the reward row out), and the Joining Reward card of "My Incentives" is hidden. Styles: the
 * .jr-switch block of styles/_staff-shared.scss (the fee page's own styles are at the 8 kB budget).
 */
@Component({
  selector: 'zed-joining-reward-switch',
  imports: [TextPipe],
  template: `
    <section class="zed-card jr-switch" [class.is-off]="state()?.enabled === false" aria-labelledby="jr-switch-title" data-joining-reward>
      <div class="jr-row">
        <div class="jr-text">
          <h5 class="fs-h jr-title" id="jr-switch-title">{{ 'Joining reward' | t: 'staff.feeStructure.reward.title' }}
            @if (state(); as s) {
              <span class="jr-state" [class.is-off]="!s.enabled" data-reward-state>{{ s.enabled ? ('On' | t: 'staff.feeStructure.reward.onChip') : ('Off' | t: 'staff.feeStructure.reward.offChip') }}</span>
            }
          </h5>
          @if (state(); as s) {
            <p class="jr-note">{{ note() }}</p>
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
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly success = signal('');

  protected readonly note = computed(() =>
    this.state()?.enabled === false
      ? t('staff.feeStructure.reward.offNote',
        'Switched off for {portal}: units do not see the joining reward on the payment page or in the ZED MSME app, and cannot apply it. Payments already made keep their reward.',
        { portal: this.portalName })
      : t('staff.feeStructure.reward.onNote',
        'On for {portal}: units that have not used the joining reward can apply it on the payment page and in the ZED MSME app. Switch it off to stop offering it.',
        { portal: this.portalName }));

  constructor() {
    void this.load();
  }

  protected when(utc: string | null): string {
    return indianTime(utc);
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
    this.busy.set(true);
    this.error.set('');
    this.success.set('');
    try {
      const r = await firstValueFrom(this.api.switchJoiningReward(enabled));
      await this.load();
      this.success.set(r.message);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
    } finally {
      this.busy.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      this.state.set(await firstValueFrom(this.api.joiningReward()));
    } catch (err) {
      this.state.set(null);
      this.error.set(apiErrorMessage(err));
    }
  }
}
