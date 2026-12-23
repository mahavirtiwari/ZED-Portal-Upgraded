import { DatePipe } from '@angular/common';
import { InrPipe } from '../../inr-number';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe, t } from '../../content/page-text';
import { BOLD, boldParts } from '../shared/bold-parts';
import { handholdingLevel, handholdingLevelName } from '../handholding/handholding.api';
import { levelLogo } from '../shared/levels';
import { PageHead } from '../shared/page-head';
import { StepTracker, TrackerStep } from '../shared/step-tracker';
import { ConsultancyConfirmation, ConsultancyPaymentApi, milestoneTitle } from './consultancy-payment.api';

/**
 * Where the browser lands after a handholding milestone payment (gateway or zero amount).
 * Port of Frontend/ConsultancyPay/success.cshtml and failure.cshtml.
 * 2026-11-17 (the user's "Payment confirmation" design, as the certification result): the four-step tracker closes the payment;
 * a success header with the amount, transaction and order IDs, when and how it was paid
 * (api/msme/consultancy-payments/{level}/confirmation), Download receipt, Download tax invoice (disabled until the ERP has sent
 * it) and E-mail a copy; "Milestone paid" on the right; the failed state with Try again and Contact helpdesk.
 * 2026-12-23 (the user's approved handholding payment design): the teal step bar (consultancy-tracker.scss), the result in a green or
 * red band with the amount on its right, dark buttons. The certification result keeps its own look.
 */
@Component({
  selector: 'zed-consultancy-result',
  imports: [RouterLink, ContentTextComponent, PageHead, StepTracker, InrPipe, DatePipe, TextPipe],
  template: `
    <div class="container form-page result-page">
      <zed-page-head [crumbs]="crumbs()" [title]="succeeded() ? ('Payment confirmation' | t: 'msme.paymentResult.title') : ('Payment failed' | t: 'msme.paymentResult.failedTitle')" [subtitle]="subtitle()">
        <a class="btn btn-ph" routerLink="/msme/handholding" [queryParams]="levelQuery()">{{ '← Back to Handholding support' | t: 'msme.handholdingResult.backButton' }}</a>
      </zed-page-head>
      <zed-step-tracker class="pr-tracker" [class.failed]="!succeeded()" [steps]="steps()" [current]="succeeded() ? 4 : 2" [label]="'Payment steps' | t: 'msme.payment.stepsAria'" />

      <div class="pr-cols">
        <div class="pr-main">
          @if (succeeded()) {
            <section class="pr-card zed-payment-success">
              <div class="pr-hero">
                <span class="pr-mark" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5" /></svg></span>
                <div class="pr-text">
                  <h2>{{ 'Payment successful' | t: 'msme.paymentResult.success.title' }}</h2>
                  @if (paidLine(); as p) { <p>{{ p.before }}<strong>{{ p.bold }}</strong>{{ p.after }}</p> }
                  @else { <p>{{ 'Your payment is successful.' | t: 'msme.handholdingResult.success.text' }}</p> }
                </div>
                @if (conf()?.amount != null) { <strong class="pr-amt">₹ {{ conf()!.amount | inr }}</strong> }
              </div>
              @if (conf(); as c) {
                @if (c.transactionId || c.orderId || c.paidOn || c.method) {
                  <dl class="pr-facts">
                    @if (c.transactionId) { <div><dt>{{ 'Transaction ID' | t: 'msme.paymentResult.transactionLabel' }}</dt><dd>{{ c.transactionId }}</dd></div> }
                    @if (c.orderId) { <div><dt>{{ 'Order ID' | t: 'msme.paymentResult.orderLabel' }}</dt><dd>{{ c.orderId }}</dd></div> }
                    @if (c.paidOn) { <div><dt>{{ 'Paid on' | t: 'msme.paymentResult.paidOnLabel' }}</dt><dd>{{ c.paidOn | date: 'd MMM y, hh:mm a' }}</dd></div> }
                    @if (c.method) { <div><dt>{{ 'Method' | t: 'msme.paymentResult.methodLabel' }}</dt><dd>{{ c.method }}</dd></div> }
                  </dl>
                }
                <div class="pr-actions">
                  @if (c.receiptUrl) { <a class="btn btn-primary pr-solid" [href]="c.receiptUrl" target="_blank" rel="noopener" data-receipt><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'Download receipt' | t: 'msme.paymentResult.receiptButton' }}</a> }
                  @if (c.invoiceUrl) {
                    <a class="btn btn-primary pr-solid" [href]="c.invoiceUrl" target="_blank" rel="noopener" data-invoice><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'Download tax invoice' | t: 'msme.paymentResult.invoiceButton' }}</a>
                  } @else {
                    <button type="button" class="btn btn-primary pr-solid" disabled data-invoice aria-describedby="invoiceNote"><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'Download tax invoice' | t: 'msme.paymentResult.invoiceButton' }}</button>
                  }
                  @if (c.email) {
                    <button type="button" class="btn pr-line" [disabled]="sending()" (click)="emailCopy()"><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M3 7l9 6 9-6" /></svg> {{ 'E-mail a copy' | t: 'msme.paymentResult.emailButton' }}</button>
                  }
                </div>
                @if (!c.invoiceUrl) { <p class="pr-note" id="invoiceNote">{{ 'The tax invoice is issued shortly; it will be in My Documents.' | t: 'msme.paymentResult.invoiceNote' }}</p> }
                @if (sentTo()) { <p class="pr-note pr-sent" role="status">{{ 'Sent to {email}' | t: 'msme.paymentResult.sentMessage' : { email: sentTo() } }}</p> }
                @if (mailError()) { <p class="pr-note pr-err" role="alert">{{ mailError() }}</p> }
                @if (c.email && !sentTo()) { <p class="pr-note">{{ 'A confirmation has been sent to your registered e-mail.' | t: 'msme.paymentResult.emailNote' }}</p> }
              }
            </section>
          } @else {
            <section class="pr-card pr-state" role="alert">
              <div class="pr-hero">
                <span class="pr-mark" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M18 6 6 18M6 6l12 12" /></svg></span>
                <div class="pr-text">
                  <h2>{{ 'Payment failed' | t: 'msme.paymentResult.failed.heading' }}</h2>
                  <p>{{ 'No amount was collected. If money left your account, your bank reverses it automatically.' | t: 'msme.paymentResult.failed.text' }}</p>
                </div>
              </div>
              <zed-text class="pr-help" key="msme.payment.failed"><p>There seems to be a problem with the payment, please try again and if this issue repeats, contact us at zed.support&#64;qcin.org</p></zed-text>
              @if (message()) { <p class="pr-msg"><b>{{ 'Error Message' | t: 'msme.paymentResult.failed.errorLabel' }}</b>: <span>{{ message() }}</span></p> }
              <div class="pr-actions">
                @if (level(); as l) { <a class="btn btn-primary pr-solid" [routerLink]="['/msme/handholding', l, 'payment']">{{ 'Try again' | t: 'msme.paymentResult.failed.retryButton' }}</a> }
                <a class="btn pr-line" routerLink="/msme/dashboard">{{ 'Back to dashboard' | t: 'msme.handholdingResult.dashboardButton' }}</a>
                <a class="btn pr-line" routerLink="/msme/contact">{{ 'Contact helpdesk' | t: 'msme.paymentResult.helpdeskLink' }}</a>
              </div>
            </section>
          }
        </div>

        @if (succeeded() && level()) {
          <aside class="pr-card pr-rail" aria-labelledby="paidTitle">
            <header class="pr-head"><span class="pr-ico" aria-hidden="true"><svg class="pr-i" viewBox="0 0 24 24"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M3 10h18" /></svg></span><h3 id="paidTitle">{{ 'Milestone paid' | t: 'msme.handholdingResult.rail.title' }}</h3></header>
            <div class="pr-level">
              <img [src]="logo()" alt="" />
              <div><b>{{ label() }}</b>@if (milestoneTitle(); as mt) { <small>{{ mt }}</small> }<span class="pr-chip">✓ {{ 'Payment received' | t: 'msme.handholdingResult.rail.paymentChip' }}</span></div>
            </div>
            <a class="btn btn-primary pr-solid pr-go" routerLink="/msme/handholding" [queryParams]="levelQuery()">{{ 'Go to Handholding support →' | t: 'msme.handholdingResult.rail.goButton' }}</a>
          </aside>
        }
      </div>
    </div>
  `,
  styleUrls: ['./consultancy-tracker.scss', './consultancy-result.scss'],
})
export class ConsultancyResultPage {
  private readonly api = inject(ConsultancyPaymentApi);
  // Query parameters, bound by the router.
  readonly status = input<string>('');
  readonly certification = input<string>('');
  readonly milestone = input<string>('');
  readonly message = input<string>('');

  protected readonly succeeded = computed(() => this.status() === 'success');
  protected readonly milestoneNumber = computed(() => {
    const n = Number(this.milestone());
    return n >= 1 && n <= 3 ? n : 0;
  });
  /** Silver, Gold or ZEDX (any case in the address); null for anything else. */
  protected readonly level = computed(() => handholdingLevel(this.certification()));
  protected readonly logo = computed(() => levelLogo(this.level() ?? 'Silver'));
  protected readonly levelQuery = computed(() => (this.level() ? { level: this.level() } : {}));
  /** The milestone paid: the address's, else the one the confirmation names. */
  private readonly paidMilestone = computed(() => this.milestoneNumber() || this.conf()?.milestone || 0);
  protected readonly milestoneTitle = computed(() => milestoneTitle(this.paidMilestone()));
  protected readonly label = computed(() => {
    const l = this.level();
    const level = l ? handholdingLevelName(l) : '';
    const milestone = this.paidMilestone();
    if (l && milestone) return t('msme.handholdingResult.levelMilestoneLabel', '{level} Handholding support, Milestone {milestone}', { level, milestone });
    if (l) return t('msme.handholdingResult.levelLabel', '{level} Handholding support', { level });
    if (milestone) return t('msme.handholdingResult.milestoneLabel', 'Handholding support, Milestone {milestone}', { milestone });
    return t('msme.handholdingResult.label', 'Handholding support');
  });
  protected readonly crumbs = computed(() => [
    { label: t('msme.handholdingResult.crumb.home', 'Home'), link: '/msme/dashboard' },
    { label: t('msme.handholdingResult.crumb.incentives', 'Incentives'), link: '/msme/dashboard', fragment: 'incentives' },
    { label: t('msme.handholdingResult.crumb.handholding', 'Handholding support'), link: '/msme/handholding' },
    { label: t('msme.handholdingResult.crumb.payment', 'Payment') },
  ]);
  /** "Your payment towards <strong>Milestone 2 : …</strong> is successful." (null for an unknown milestone). */
  protected readonly paidLine = computed(() => {
    const n = this.milestoneNumber();
    const name = milestoneTitle(n);
    // 2026-12-16: the milestone's one name for every level (handholdingMilestoneName), as the handholding and payment pages.
    const bold = name === null ? null : t('msme.handholdingResult.success.milestoneLabel', 'Milestone {number}: {name}', { number: n, name });
    return bold === null ? null
      : boldParts(t('msme.handholdingResult.success.milestoneText', 'Your payment towards {milestone} is successful.', { milestone: BOLD }), bold);
  });
  protected readonly subtitle = computed(() => this.succeeded()
    ? t('msme.handholdingResult.sub', 'Step 4 of 4: your handholding milestone payment is complete.')
    : t('msme.paymentResult.failed.sub', 'Step 3 of 4: the payment did not go through.'));
  protected readonly steps = computed<TrackerStep[]>(() => {
    const done = this.succeeded();
    const doneNote = t('msme.paymentResult.tracker.doneNote', 'Done');
    return [
      { label: t('msme.payment.tracker.disclaimerLabel', 'Disclaimer'), note: doneNote },
      { label: t('msme.payment.tracker.feeLabel', 'Fee & tax details'), note: doneNote },
      { label: t('msme.payment.tracker.paymentLabel', 'Payment'), note: done ? doneNote : t('msme.paymentResult.tracker.notCompletedNote', 'Not completed') },
      { label: t('msme.payment.tracker.confirmationLabel', 'Confirmation'), note: done ? doneNote : t('msme.payment.tracker.confirmationNote', 'Receipt and next steps') },
    ];
  });

  protected readonly conf = signal<ConsultancyConfirmation | null>(null);
  protected readonly sending = signal(false);
  protected readonly sentTo = signal('');
  protected readonly mailError = signal('');

  constructor() {
    effect(() => {
      const level = this.level();
      const milestone = this.milestoneNumber();
      if (!this.succeeded() || !level) return;
      untracked(() => {
        firstValueFrom(this.api.confirmation(level, milestone || null))
          .then((c) => this.conf.set(c))
          .catch(() => undefined); // the page still shows the success; the details are left out
      });
    });
  }

  protected async emailCopy(): Promise<void> {
    const level = this.level();
    if (!level) return;
    this.sending.set(true);
    this.mailError.set('');
    try {
      const r = await firstValueFrom(this.api.emailCopy(level, this.milestoneNumber() || null));
      this.sentTo.set(r.sentTo);
    } catch (err) {
      this.mailError.set(apiErrorMessage(err));
    } finally {
      this.sending.set(false);
    }
  }
}
