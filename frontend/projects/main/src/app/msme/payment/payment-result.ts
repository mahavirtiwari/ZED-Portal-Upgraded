import { DatePipe } from '@angular/common';
import { InrPipe } from '../../inr-number';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PortalLinksService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { ContentTextComponent } from '../../content/content-text';
import { TextPipe, t } from '../../content/page-text';
import { levelLogo, levelName } from '../shared/levels';
import { BOLD, boldParts } from '../shared/bold-parts';
import { PageHead } from '../shared/page-head';
import { StepTracker, TrackerStep } from '../shared/step-tracker';
import { PaymentApi, PaymentConfirmation, PaymentKind } from './payment.api';

/**
 * Where the browser lands after the payment gateway (or a zero-amount payment).
 * Port of Views/Pay/success.cshtml and failure.cshtml, and of the SurveillancePay ones (kind=surveillance).
 * 2026-11-17 (the user's "Payment confirmation" design): the four-step tracker closes the apply flow; a success header with the
 * amount, transaction and order IDs, when and how it was paid (api/msme/payments/{level}/confirmation), Download receipt,
 * Download tax invoice (disabled until the ERP has sent it) and E-mail a copy; "What happens next" (the app, basic information,
 * desktop verification, the site visit for a site level); the "Application created" card; and pending / failed states with
 * one action each (Check status / Try again) and Contact helpdesk.
 * 2026-12-23: the approved design of the three payments: a green, amber or red band with the amount on its right, dark buttons.
 */
@Component({
  selector: 'zed-payment-result',
  imports: [RouterLink, ContentTextComponent, PageHead, StepTracker, InrPipe, DatePipe, TextPipe],
  template: `
    <div class="container form-page result-page">
      <zed-page-head [crumbs]="crumbs()" [title]="title()" [subtitle]="subtitle()">
        <a class="btn btn-ph" routerLink="/msme/dashboard">{{ '← Back to dashboard' | t: 'msme.paymentResult.backButton' }}</a>
      </zed-page-head>
      <zed-step-tracker class="pr-tracker" [class.failed]="state() === 'failure'" [steps]="steps()" [current]="state() === 'success' ? 4 : 2" [label]="'Application steps' | t: 'msme.paymentResult.stepsAria'" />

      <div class="pr-cols">
        <div class="pr-main">
          @switch (state()) {
            @case ('success') {
              <section class="pr-card zed-payment-success">
                <div class="pr-hero">
                  <span class="pr-mark" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M5 12.5l4.5 4.5L19 7.5" /></svg></span>
                  <div class="pr-text">
                    @if (nothingPaid()) {
                      <h2>{{ 'Application confirmed' | t: 'msme.paymentResult.confirmed.title' }}</h2>
                      <p>{{ 'Nothing was due for {item}: your application is confirmed.' | t: 'msme.paymentResult.confirmed.text' : { item: label() } }}</p>
                    } @else {
                    <h2>{{ 'Payment successful' | t: 'msme.paymentResult.success.title' }}</h2>
                    <p>@if (conf()?.amount != null) { {{ '₹ {amount} received for {item}.' | t: 'msme.paymentResult.success.amountText' : { amount: (conf()!.amount | inr), item: label() } }} }
                      @else if (surveillance()) { {{ 'Your payment towards ZED Surveillance has been successful.' | t: 'msme.paymentResult.success.surveillanceText' }} }
                      @else { {{ 'Your payment towards ZED Certification has been successful.' | t: 'msme.paymentResult.success.certificationText' }} }</p>
                    }
                  </div>
                  @if (conf()?.amount != null && !nothingPaid()) { <strong class="pr-amt">₹ {{ conf()!.amount | inr }}</strong> }
                </div>
                @if (conf(); as c) {
                  @if (c.transactionId || c.orderId || c.paidOn || c.method) {
                    <dl class="pr-facts">
                      @if (c.transactionId) { <div><dt>{{ 'Transaction ID' | t: 'msme.paymentResult.transactionLabel' }}</dt><dd>{{ c.transactionId }}</dd></div> }
                      @if (c.orderId) { <div><dt>{{ 'Order ID' | t: 'msme.paymentResult.orderLabel' }}</dt><dd>{{ c.orderId }}</dd></div> }
                      @if (c.paidOn) { <div><dt>@if (nothingPaid()) { {{ 'Confirmed on' | t: 'msme.paymentResult.confirmedOnLabel' }} } @else { {{ 'Paid on' | t: 'msme.paymentResult.paidOnLabel' }} }</dt><dd>{{ c.paidOn | date: 'd MMM y, hh:mm a' }}</dd></div> }
                      @if (c.method) { <div><dt>{{ 'Method' | t: 'msme.paymentResult.methodLabel' }}</dt><dd>{{ c.method }}</dd></div> }
                    </dl>
                  }
                  <div class="pr-actions">
                    @if (c.receiptUrl) { <a class="btn btn-primary pr-solid" [href]="c.receiptUrl" target="_blank" rel="noopener"><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'Download receipt' | t: 'msme.paymentResult.receiptButton' }}</a> }
                    <!-- 2026-12-17 (certification e2e, nothing due): no tax invoice when nothing was due. -->
                    @if (nothingPaid()) {
                    } @else if (c.invoiceUrl) {
                      <a class="btn btn-primary pr-solid" [href]="c.invoiceUrl" target="_blank" rel="noopener" data-invoice><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'Download tax invoice' | t: 'msme.paymentResult.invoiceButton' }}</a>
                    } @else {
                      <button type="button" class="btn btn-primary pr-solid" disabled data-invoice aria-describedby="invoiceNote"><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'Download tax invoice' | t: 'msme.paymentResult.invoiceButton' }}</button>
                    }
                    @if (c.email) {
                      <button type="button" class="btn pr-line" [disabled]="sending()" (click)="emailCopy()"><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M3 7l9 6 9-6" /></svg> {{ 'E-mail a copy' | t: 'msme.paymentResult.emailButton' }}</button>
                    }
                  </div>
                  @if (!c.invoiceUrl && !nothingPaid()) { <p class="pr-note" id="invoiceNote">{{ 'The tax invoice is issued shortly; it will be in My Documents.' | t: 'msme.paymentResult.invoiceNote' }}</p> }
                  @if (sentTo()) { <p class="pr-note pr-sent" role="status">{{ 'Sent to {email}' | t: 'msme.paymentResult.sentMessage' : { email: sentTo() } }}</p> }
                  @if (mailError()) { <p class="pr-note pr-err" role="alert">{{ mailError() }}</p> }
                  @if (c.email && !sentTo()) { <p class="pr-note">{{ 'A confirmation has been sent to your registered e-mail.' | t: 'msme.paymentResult.emailNote' }}</p> }
                }
              </section>

              @if (!surveillance()) {
                <section class="pr-card" aria-labelledby="nextTitle">
                  <header class="pr-head">
                    <span class="pr-ico" aria-hidden="true"><svg class="pr-i" viewBox="0 0 24 24"><path d="M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01" /></svg></span>
                    <h3 id="nextTitle">{{ 'What happens next' | t: 'msme.paymentResult.next.title' }}</h3>
                  </header>
                  <ol class="pr-next">
                    <li class="now">
                      @let line = appLine();
                      <div><b>{{ 'Download the ZED MSME mobile app' | t: 'msme.paymentResult.next.appHeading' }}</b> <i class="you">{{ 'YOU' | t: 'msme.paymentResult.next.youChip' }}</i>
                        <p>{{ line.before }}<strong>{{ line.bold }}</strong>{{ line.after }}</p></div>
                      <div class="pr-apps">
                        @if (links.url('appStore'); as u) { <a class="btn pr-dark" [href]="u" target="_blank" rel="noopener"><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'iOS app' | t: 'msme.paymentResult.next.iosButton' }}</a> }
                        @if (links.url('playStore'); as u) { <a class="btn pr-dark" [href]="u" target="_blank" rel="noopener"><svg class="pr-i" viewBox="0 0 24 24" aria-hidden="true"><path d="M12 4v11M7 10l5 5 5-5M5 20h14" /></svg> {{ 'Android app' | t: 'msme.paymentResult.next.androidButton' }}</a> }
                        <img src="/api/public/links/playStore/qr" width="64" height="64" [alt]="'QR code for the ZED MSME app' | t: 'msme.paymentResult.next.qrAlt'" />
                      </div>
                    </li>
                    <li><div><b>{{ 'Fill Basic Information and upload documents' | t: 'msme.paymentResult.next.basicHeading' }}</b> <i class="you">{{ 'YOU' | t: 'msme.paymentResult.next.youChip' }}</i><p>{{ 'Your application moves to verification once you submit.' | t: 'msme.paymentResult.next.basicText' }}</p></div></li>
                    <li><div><b>{{ 'Desktop verification' | t: 'msme.paymentResult.next.desktopHeading' }}</b> <i>{{ 'ZED' | t: 'msme.paymentResult.next.zedChip' }}</i><p>{{ 'An assessor reviews your documents. Non-conformances, if any, are raised to you.' | t: 'msme.paymentResult.next.desktopText' }}</p></div></li>
                    @if (siteVisit()) {
                      <li><div><b>{{ 'Site visit and certification' | t: 'msme.paymentResult.next.siteHeading' }}</b> <i>{{ 'ZED' | t: 'msme.paymentResult.next.zedChip' }}</i><p>{{ 'After the on-site assessment, your certificate and report are generated.' | t: 'msme.paymentResult.next.siteText' }}</p></div></li>
                    } @else {
                      <li><div><b>{{ 'Certification' | t: 'msme.paymentResult.next.certHeading' }}</b> <i>{{ 'ZED' | t: 'msme.paymentResult.next.zedChip' }}</i><p>{{ 'Once the assessment is complete, your certificate and report are generated.' | t: 'msme.paymentResult.next.certText' }}</p></div></li>
                    }
                  </ol>
                </section>
              }
            }
            @case ('pending') {
              <section class="pr-card pr-state warn" role="status">
                <div class="pr-hero">
                  <span class="pr-mark" aria-hidden="true"><svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></svg></span>
                  <div class="pr-text">
                    <h2>{{ 'Payment pending' | t: 'msme.paymentResult.pending.heading' }}</h2>
                    <p>{{ 'We are confirming with your bank. This can take a few minutes. Please do not pay again.' | t: 'msme.paymentResult.pending.text' }}</p>
                  </div>
                </div>
                @if (message()) { <p class="pr-msg">{{ message() }}</p> }
                @if (checkNote()) { <p class="pr-msg">{{ checkNote() }}</p> }
                <div class="pr-actions">
                  <button type="button" class="btn btn-primary pr-solid" [disabled]="checking()" (click)="checkStatus()">{{ 'Check status' | t: 'msme.paymentResult.pending.checkButton' }}</button>
                  <a class="btn pr-line" routerLink="/msme/contact">{{ 'Contact helpdesk' | t: 'msme.paymentResult.helpdeskLink' }}</a>
                </div>
              </section>
            }
            @default {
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
                  <a class="btn btn-primary pr-solid" [routerLink]="retryLink()" [queryParams]="retryQuery()">{{ 'Try again' | t: 'msme.paymentResult.failed.retryButton' }}</a>
                  <a class="btn pr-line" routerLink="/msme/contact">{{ 'Contact helpdesk' | t: 'msme.paymentResult.helpdeskLink' }}</a>
                </div>
              </section>
            }
          }
        </div>

        @if (state() === 'success' && certification()) {
          <aside class="pr-card pr-rail" aria-labelledby="createdTitle">
            <header class="pr-head"><span class="pr-ico" aria-hidden="true"><svg class="pr-i" viewBox="0 0 24 24"><rect x="3" y="5" width="18" height="14" rx="2" /><path d="M3 10h18" /></svg></span><h3 id="createdTitle">{{ surveillance() ? ('Surveillance paid' | t: 'msme.paymentResult.rail.surveillanceTitle') : ('Application created' | t: 'msme.paymentResult.rail.title') }}</h3></header>
            <div class="pr-level">
              <img [src]="logo()" alt="" />
              <div><b>{{ label() }}</b><span class="pr-chip">✓ {{ surveillance() ? ('PAYMENT RECEIVED' | t: 'msme.paymentResult.rail.paymentChip') : ('APPLICATION RECEIVED' | t: 'msme.paymentResult.rail.applicationChip') }}</span></div>
            </div>
            @if (conf()?.amount != null && !nothingPaid()) { <p class="pr-paid"><span>{{ 'Fee paid' | t: 'msme.paymentResult.rail.feeLabel' }}</span><b>₹ {{ conf()!.amount | inr }}</b></p> }
            <a class="btn btn-primary pr-solid pr-go" [routerLink]="['/msme/certification', certification() + (surveillance() ? 'Surveillance' : '')]">
              {{ surveillance() ? ('Go to my {level} surveillance →' | t: 'msme.paymentResult.rail.surveillanceButton' : { level: name() }) : ('Go to my {level} application →' | t: 'msme.paymentResult.rail.applicationButton' : { level: name() }) }}</a>
          </aside>
        }
      </div>
    </div>
  `,
  styleUrls: ['./pay-tracker.scss', './payment-result.scss', './payment-next.scss'],
})
export class PaymentResultPage {
  /** Links to pages outside the portal, as the Admin set them (Admin → Links). */
  protected readonly links = inject(PortalLinksService);
  private readonly api = inject(PaymentApi);
  private readonly http = inject(HttpClient);
  // Query parameters, bound by the router.
  readonly status = input<string>('');
  readonly certification = input<string>('');
  readonly message = input<string>('');
  /** "surveillance" after a surveillance assessment payment (SurveillancePay success/failure views). */
  readonly kind = input<string>('');
  /** 2026-12-17: "none" when the checkout had nothing to pay (100% subsidy or reward), so no gateway was used. */
  readonly due = input<string>('');

  /** A pending payment confirmed by "Check status". */
  private readonly confirmed = signal(false);
  protected readonly state = computed<'success' | 'pending' | 'failure'>(() =>
    this.status() === 'success' || this.confirmed() ? 'success' : this.status() === 'pending' ? 'pending' : 'failure');
  protected readonly surveillance = computed(() => this.kind() === 'surveillance');
  private readonly paymentKind = computed<PaymentKind>(() => (this.surveillance() ? 'surveillance' : 'certification'));
  protected readonly name = computed(() => (this.certification() ? levelName(this.certification()) : 'ZED'));
  protected readonly logo = computed(() => levelLogo(this.certification()));
  protected readonly label = computed(() => this.surveillance()
    ? t('msme.paymentResult.surveillanceLabel', '{level} Surveillance', { level: this.name() })
    : t('msme.paymentResult.certificationLabel', '{level} Certification', { level: this.name() }));
  protected readonly crumbs = computed(() => [
    { label: t('msme.paymentResult.crumb.home', 'Home'), link: '/msme/dashboard' },
    { label: t('msme.paymentResult.crumb.certifications', 'Certifications'), link: '/msme/dashboard' },
    { label: this.label() },
    { label: t('msme.paymentResult.crumb.payment', 'Payment') },
  ]);
  /**
   * 2026-12-17 (certification e2e: "Payment successful" with ₹0 to pay): nothing was paid (the checkout said so, or the confirmation's
   * amount is 0), so the page confirms the application instead of a payment.
   */
  protected readonly nothingPaid = computed(() => this.state() === 'success' && !this.surveillance()
    && (this.due() === 'none' || (this.conf()?.amount != null && this.conf()!.amount! <= 0)));
  protected readonly title = computed(() => this.nothingPaid() ? t('msme.paymentResult.confirmedTitle', 'Application confirmation')
    : this.state() === 'success' ? t('msme.paymentResult.title', 'Payment confirmation')
    : this.state() === 'pending' ? t('msme.paymentResult.pendingTitle', 'Payment pending') : t('msme.paymentResult.failedTitle', 'Payment failed'));
  protected readonly subtitle = computed(() => {
    if (this.state() === 'pending') return t('msme.paymentResult.pending.sub', 'Step 3 of 4: we are confirming your payment with the bank.');
    if (this.state() === 'failure') return t('msme.paymentResult.failed.sub', 'Step 3 of 4: the payment did not go through.');
    return this.surveillance() ? t('msme.paymentResult.surveillance.sub', 'Step 4 of 4: your {level} surveillance payment is complete.', { level: this.name() })
      : t('msme.paymentResult.sub', 'Step 4 of 4: your {level} application has been created.', { level: this.name() });
  });
  protected readonly steps = computed<TrackerStep[]>(() => {
    const done = this.state() === 'success';
    const doneNote = t('msme.paymentResult.tracker.doneNote', 'Done');
    return [
      { label: t('msme.payment.tracker.disclaimerLabel', 'Disclaimer'), note: doneNote },
      { label: t('msme.payment.tracker.feeLabel', 'Fee & tax details'), note: doneNote },
      { label: t('msme.payment.tracker.paymentLabel', 'Payment'), note: this.nothingPaid() ? t('msme.paymentResult.tracker.nothingDueNote', 'Nothing to pay') : done ? doneNote : this.state() === 'pending'
        ? t('msme.paymentResult.tracker.awaitingNote', 'Awaiting the bank') : t('msme.paymentResult.tracker.notCompletedNote', 'Not completed') },
      { label: t('msme.payment.tracker.confirmationLabel', 'Confirmation'), note: done ? doneNote : t('msme.payment.tracker.confirmationNote', 'Receipt and next steps') },
    ];
  });
  /** "You can now start the <strong>{level} Certification</strong> from the app…": the sentence around its bold value. */
  protected readonly appLine = computed(() => {
    const bold = t('msme.paymentResult.next.appCertification', '{level} Certification', { level: this.name() });
    return boldParts(t('msme.paymentResult.next.appText',
      'You can now start the {certification} from the ZED MSME Mobile Application: basic information and documents are submitted in the app.',
      { certification: BOLD }), bold);
  });

  protected readonly conf = signal<PaymentConfirmation | null>(null);
  protected readonly sending = signal(false);
  protected readonly sentTo = signal('');
  protected readonly mailError = signal('');
  protected readonly checking = signal(false);
  protected readonly checkNote = signal('');
  /** A level with a site visit (every level by its assessment mode in Admin → Certification Levels). */
  protected readonly siteVisit = signal(true);

  constructor() {
    effect(() => {
      const cert = this.certification();
      if (this.state() !== 'success' || !cert) return;
      untracked(() => {
        if (!this.conf()) void this.loadConfirmation(); // "Check status" has it already
      });
    });
    effect(() => {
      const cert = this.certification();
      if (!cert || this.surveillance()) return;
      untracked(() => {
        // 2026-12-18 (Admin review): every level by its flow in Admin (Bronze may have a visit), not by its name. Paid
        // now, the case takes its flow at the documents' final submit: the level's flow is the one it will get.
        firstValueFrom(this.http.get<{ code: string; assessmentMode: string; assessmentFlow?: string | null }[]>('/api/public/levels'))
          .then((l) => {
            const level = l.find((x) => x.code === cert);
            if (level) this.siteVisit.set((level.assessmentFlow || level.assessmentMode) !== 'Desktop');
          }).catch(() => undefined);
      });
    });
  }

  /** Try again: the apply flow of the level (dashboard ?apply=), or the surveillance payment page. */
  protected readonly retryLink = computed(() => (this.surveillance() && this.certification() ? ['/msme/surveillance-payment', this.certification()] : ['/msme/dashboard']));
  protected readonly retryQuery = computed(() => (!this.surveillance() && this.certification() ? { apply: this.certification() } : {}));

  private async loadConfirmation(): Promise<PaymentConfirmation | null> {
    try {
      const c = await firstValueFrom(this.api.confirmation(this.certification(), this.paymentKind()));
      this.conf.set(c);
      return c;
    } catch {
      return null; // the page still shows the success; the details are left out
    }
  }

  /** "Check status" of a pending payment: shown as paid once the payment is recorded. */
  protected async checkStatus(): Promise<void> {
    this.checking.set(true);
    this.checkNote.set('');
    try {
      const c = await firstValueFrom(this.api.confirmation(this.certification(), this.paymentKind()));
      this.conf.set(c);
      this.confirmed.set(true);
    } catch (err) {
      this.checkNote.set(err instanceof HttpErrorResponse && err.status === 404
        ? t('msme.paymentResult.pending.notConfirmedMessage', 'Not confirmed yet. Please check again in a few minutes.') : apiErrorMessage(err));
    } finally {
      this.checking.set(false);
    }
  }

  protected async emailCopy(): Promise<void> {
    this.sending.set(true);
    this.mailError.set('');
    try {
      const r = await firstValueFrom(this.api.emailCopy(this.certification(), this.paymentKind()));
      this.sentTo.set(r.sentTo);
    } catch (err) {
      this.mailError.set(apiErrorMessage(err));
    } finally {
      this.sending.set(false);
    }
  }
}
