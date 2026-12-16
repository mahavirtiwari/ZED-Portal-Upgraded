import { Component, OnInit, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { Observable, firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe, t } from '../../content/page-text';
import { PageHead } from '../shared/page-head';
import { HandholdingApi, MilestoneAction, MilestoneView, handholdingLevel } from './handholding.api';

/**
 * Accept or reject a handholding milestone with an OTP (2026-12-16, the user: "At present, each milestone is being accepted by
 * applicant. There is no rejection option. Please keep the same. For the acceptance and rejection, click will route to the new
 * screen where applicant have to enter OTP. OTP will be delivered to the registered contact person email ID. After entering the OTP,
 * only acceptance will be considered and rejection also. Applicant reject the case, it will go to consultant organization in quality
 * check with his remark. Please provide multiple checkbox for the rejection regions."). Silver, Gold and ZED-X alike. The OTP goes
 * to the contact person's e-mail (shown in full: a signed-in screen); a rejection needs one or more of the Admin's reasons and a
 * remark, and sends the milestone back to the Consultant Organisation's quality check.
 */
@Component({
  selector: 'zed-milestone-decision',
  imports: [FormsModule, RouterLink, ContentTextComponent, PageHead, TextPipe],
  templateUrl: './milestone-decision.html',
  styleUrl: './milestone-decision.scss',
})
export class MilestoneDecisionPage implements OnInit {
  private readonly api = inject(HandholdingApi);
  private readonly router = inject(Router);

  /** Route parameters: the level (any case), the milestone (1-3) and accept / reject. */
  readonly certification = input<string>('');
  readonly milestone = input<string>('');
  readonly action = input<string>('');

  protected readonly level = computed(() => handholdingLevel(this.certification()));
  protected readonly number = computed(() => { const n = Number(this.milestone()); return Number.isInteger(n) && n >= 1 && n <= 3 ? n : 0; });
  protected readonly mode = computed<MilestoneAction | null>(() => {
    const a = (this.action() ?? '').toLowerCase();
    return a === 'accept' || a === 'reject' ? a : null;
  });
  protected readonly isReject = computed(() => this.mode() === 'reject');

  protected readonly view = signal<MilestoneView | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly sentTo = signal('');
  /** The outcome once the milestone is accepted or rejected. */
  protected readonly done = signal('');
  protected readonly tried = signal(false);

  protected confirmed = false;
  protected otp = '';
  protected remarks = '';
  protected readonly ticked = signal<ReadonlySet<string>>(new Set());

  protected readonly crumbs = computed(() => [
    { label: t('msme.milestoneDecision.crumb.home', 'Home'), link: '/msme/dashboard' },
    { label: t('msme.milestoneDecision.crumb.handholding', 'Handholding support'), link: '/msme/handholding' },
    { label: this.isReject() ? t('msme.milestoneDecision.crumb.reject', 'Reject milestone') : t('msme.milestoneDecision.crumb.accept', 'Accept milestone') },
  ]);

  protected readonly title = computed(() => this.isReject()
    ? t('msme.milestoneDecision.rejectTitle', 'Reject milestone {number}', { number: this.number() })
    : t('msme.milestoneDecision.acceptTitle', 'Accept milestone {number}', { number: this.number() }));

  protected readonly subtitle = computed(() => {
    const v = this.view();
    return v ? t('msme.milestoneDecision.sub', '{level} Handholding Support · Milestone {number}: {name}', { level: v.levelName, number: v.milestone, name: v.milestoneName }) : null;
  });

  async ngOnInit(): Promise<void> {
    const level = this.level();
    if (!level || !this.number() || !this.mode()) {
      this.error.set(t('msme.milestoneDecision.invalid', 'This milestone cannot be opened.'));
      return;
    }
    this.view.set(await this.call(this.api.milestone(level, this.number())));
  }

  protected isTicked(id: string): boolean {
    return this.ticked().has(id);
  }

  protected tick(id: string, on: boolean): void {
    const next = new Set(this.ticked());
    if (on) next.add(id); else next.delete(id);
    this.ticked.set(next);
  }

  /** What still stops the action (shown once the unit tried), else null. */
  protected problem(): string | null {
    if (this.isReject()) {
      if (this.ticked().size === 0) return t('msme.milestoneDecision.error.noReason', 'Please tick at least one reason.');
      if (!this.remarks.trim()) return t('msme.milestoneDecision.error.noRemark', 'Please enter your remark.');
    } else if (!this.confirmed) {
      return t('msme.milestoneDecision.error.notConfirmed', 'Please tick the declaration to accept the milestone.');
    }
    if (!this.sentTo()) return t('msme.milestoneDecision.error.noOtpSent', 'Please send the OTP to your e-mail first.');
    if (!/^[0-9]{6}$/.test(this.otp.trim())) return t('msme.milestoneDecision.error.otp', 'Please enter the 6-digit OTP from the e-mail.');
    return null;
  }

  protected async sendOtp(): Promise<void> {
    const level = this.level();
    const mode = this.mode();
    if (!level || !mode) return;
    const r = await this.call(this.api.sendOtp(level, this.number(), mode));
    if (r) {
      this.sentTo.set(r.sentTo);
      this.otp = '';
    }
  }

  protected async submit(): Promise<void> {
    this.tried.set(true);
    const level = this.level();
    if (!level || this.problem()) return;
    if (this.isReject()) {
      const ids = (this.view()?.reasons ?? []).filter((r) => this.ticked().has(r.id)).map((r) => r.id);
      const r = await this.call(this.api.rejectMilestone(level, this.number(), ids, this.remarks.trim(), this.otp.trim()));
      if (r) this.done.set(r.message);
      return;
    }
    const r = await this.call(this.api.acceptMilestone(level, this.number(), this.otp.trim()));
    if (!r) return;
    // 2026-11-21 (the user): each milestone paid: Accept leads to the next milestone's payment.
    if (r.next === 'Pay' && r.nextMilestone) {
      void this.router.navigate(['/msme/handholding', level, 'payment']);
      return;
    }
    this.done.set(r.message);
  }

  private async call<T>(req: Observable<T>): Promise<T | null> {
    this.busy.set(true);
    this.error.set('');
    try {
      return await firstValueFrom(req);
    } catch (err) {
      this.error.set(apiErrorMessage(err));
      return null;
    } finally {
      this.busy.set(false);
    }
  }
}
