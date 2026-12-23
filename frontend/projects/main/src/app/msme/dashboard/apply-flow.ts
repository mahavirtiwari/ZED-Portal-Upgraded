import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ContentTextComponent } from '../../content/content-text';
import { TextValuesService } from '../../content/text-values';
import { PaymentBilling, PaymentStep } from '../payment/payment-step';
import { PageHead } from '../shared/page-head';
import { StepTracker, TrackerStep } from '../shared/step-tracker';
import { TextPipe, t } from '../../content/page-text';
import { LevelFact } from './level-card';

export type ApplyStep = 'disclaimer' | 'instructions' | 'payment';

/** What the right rail of the disclaimer shows about the level being applied for (the dashboard's data). */
export interface ApplyLevelVm {
  code: string;
  name: string;
  logo: string;
  unitName: string;
  zedId: string;
  /** Your fee, Valid for, Surveillance (Administration → Certification Levels, Master → Payments). */
  facts: LevelFact[];
  /** "Desktop check and site visit" or "Desktop assessment". */
  assessment: string;
  reCertification: boolean;
}

/**
 * 2026-11-17 (the user's apply-and-pay designs): the apply flow of the dashboard. A page head "Apply for <Level> Certification"
 * with "Step n of 4", the four-step tracker (Disclaimer, Fee & tax details, Payment, Confirmation), then:
 * the disclaimer (the Admin's texts as they are, an explicit consent tick before Accept & proceed, the consent bar pinned to
 * the bottom on a laptop; on the right "You are applying for"), the instructions (also step 1),
 * and the fee step (zed-payment-step). The dashboard keeps which step is open.
 * 2026-12-23: the approved design of the three payments (payment/pay-*.scss); no "Key points at a glance".
 * 2026-11-19 (the user: "All page wording"): its wording through the t pipe and t() (msme.apply.*).
 */
@Component({
  selector: 'zed-apply-flow',
  imports: [FormsModule, ContentTextComponent, PageHead, StepTracker, PaymentStep, TextPipe],
  template: `
    @let v = vm();
    <zed-page-head [crumbs]="crumbs()" [title]="'Apply for {level} Certification' | t: 'msme.apply.title' : { level: v.name }" [subtitle]="subtitle()">
      <button type="button" class="btn btn-ph" (click)="go.emit(step() === 'payment' ? 'disclaimer' : 'home')">{{ '← Back' | t: 'msme.apply.backButton' }}</button>
    </zed-page-head>
    <zed-step-tracker class="af-tracker" [steps]="steps()" [current]="step() === 'payment' ? 1 : 0" [label]="'Application steps' | t: 'msme.apply.steps.label'" />

    @if (step() === 'payment') {
      <zed-payment-step [certification]="v.code" [billing]="billing()" (back)="go.emit('home')" (previous)="go.emit('disclaimer')" />
    } @else {
      <div class="pd-cols">
        <section class="pd-card" aria-labelledby="afTitle">
          <header class="pd-head">
            <span class="pd-ico" aria-hidden="true">@if (step() === 'disclaimer') { <svg viewBox="0 0 24 24"><path d="M12 3l7 3v5c0 4.5-3 8.3-7 10-4-1.7-7-5.5-7-10V6l7-3z" /><path d="M9 12l2 2 4-4" /></svg> } @else { <svg viewBox="0 0 24 24"><path d="M9 6h11M9 12h11M9 18h11M4 6h.01M4 12h.01M4 18h.01" /></svg> }</span>
            <h3 id="afTitle">{{ step() === 'disclaimer' ? ('Disclaimer / declaration' | t: 'msme.apply.disclaimer.title') : ('Instructions' | t: 'msme.apply.instructions.title') }}</h3>
          </header>
          <div class="pd-body">
            @if (step() === 'disclaimer') {
              <!-- Points 5–6 are not shown for a re-certification: the last point is then number 5. -->
              <zed-text key="msme.certification.payment.disclaimer" [required]="true" />
              @if (!v.reCertification) {
                <zed-text key="msme.certification.payment.disclaimer.firstCertification" [values]="textValues.common()" />
                <zed-text key="msme.certification.payment.disclaimer.closing" [values]="{ Number: 7 }" />
              } @else {
                <zed-text key="msme.certification.payment.disclaimer.closing" [values]="{ Number: 5 }" />
              }
            } @else {
              <zed-text key="msme.certification.payment.instructions" [required]="true" />
            }
          </div>
          <div class="pd-bar">
            @if (step() === 'disclaimer') {
              <label class="pd-consent" [class.on]="consent()">
                <input type="checkbox" name="consent" [ngModel]="consent()" (ngModelChange)="consent.set($event)" />
                <span>{{ 'I have read and understood the disclaimer and accept it on behalf of {unit}.' | t: 'msme.apply.consent.label' : { unit: v.unitName || ('my unit' | t: 'msme.apply.consent.myUnit') } }}</span>
              </label>
            }
            <div class="pd-actions">
              <button type="button" class="btn pd-back" (click)="go.emit('home')">{{ '← Back to dashboard' | t: 'msme.apply.dashboardButton' }}</button>
              @let toTick = step() === 'disclaimer' && !consent();
              <button type="button" class="btn btn-primary pd-go pay-go" [disabled]="!textsLoaded() || toTick"
                      (click)="go.emit(step() === 'disclaimer' ? 'instructions' : 'payment')">{{ toTick ? ('Tick the box to proceed' | t: 'msme.apply.tickButton') : ('Accept & proceed →' | t: 'msme.apply.acceptButton') }}</button>
              <span class="pd-free"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 11v5M12 8h.01" /></svg>{{ 'Nothing is charged at this step.' | t: 'msme.apply.freeNote' }}</span>
            </div>
          </div>
        </section>

        <aside class="pd-rail pd-card" aria-labelledby="afApplying">
          <div class="pay-top">
            <h3 id="afApplying">{{ 'You are applying for' | t: 'msme.apply.rail.applyingTitle' }}</h3>
            <div class="pay-lv">
              <span><img [src]="v.logo" alt="" /></span>
              <div><b>{{ '{level} Certification' | t: 'msme.apply.rail.level' : { level: v.name } }}</b><small>{{ v.unitName }}{{ v.unitName && v.zedId ? ' · ' : '' }}{{ v.zedId }}</small></div>
            </div>
          </div>
          <div class="pd-fx">
            <dl class="pd-facts">
              @for (f of v.facts; track f.label) { <div><dt>{{ f.label }}</dt><dd>{{ f.value }}@if (f.note) { <small> {{ f.note }}</small> }</dd></div> }
              <div><dt>{{ 'Assessment' | t: 'msme.apply.rail.assessmentLabel' }}</dt><dd>{{ v.assessment }}</dd></div>
            </dl>
          </div>
        </aside>
      </div>
    }
  `,
  styles: '.af-tracker { margin-bottom: 20px; }',
  styleUrls: ['../payment/pay-tracker.scss', '../payment/pay-top.scss', '../payment/pay-disclaimer.scss'],
})
export class ApplyFlow {
  readonly step = input.required<ApplyStep>();
  readonly vm = input.required<ApplyLevelVm>();
  readonly billing = input<PaymentBilling | null>(null);
  /** The Admin's texts have loaded (the disclaimer and instructions must be shown before Accept & proceed). */
  readonly textsLoaded = input(true);
  /** Where to go: another step, or back to the dashboard. */
  readonly go = output<ApplyStep | 'home'>();

  /** The explicit consent to the disclaimer. */
  protected readonly consent = signal(false);
  /** 2026-12-18: {{RewardAmount}} of the disclaimer (the dashboard loads the unit's values). */
  protected readonly textValues = inject(TextValuesService);

  protected readonly crumbs = computed(() => [{ label: t('msme.apply.crumb.home', 'Home') }, { label: t('msme.apply.crumb.certifications', 'Certifications') },
    { label: this.vm().name }, { label: t('msme.apply.crumb.apply', 'Apply') }]);

  protected readonly subtitle = computed(() =>
    this.step() === 'payment' ? t('msme.apply.sub.payment', 'Step 2 of 4: confirm tax details and the amount before you pay.')
      // 2026-12-17 (certification e2e: "Step 1 of 4" again after the disclaimer): the instructions are the second part of step 1.
      : this.step() === 'instructions' ? t('msme.apply.sub.instructionsPart', 'Step 1 of 4 (continued): read the instructions before payment.')
        : t('msme.apply.sub.disclaimer', 'Step 1 of 4: read and accept the disclaimer before payment.'));

  protected readonly steps = computed<TrackerStep[]>(() => {
    const atFee = this.step() === 'payment';
    const here = t('msme.apply.steps.here', 'You are here');
    return [
      { label: t('msme.apply.steps.disclaimer', 'Disclaimer'), note: atFee ? t('msme.apply.steps.disclaimerNote', 'Read and accept') : here },
      { label: t('msme.apply.steps.fee', 'Fee & tax details'), note: atFee ? here : t('msme.apply.steps.feeNote', 'GSTIN, TDS, coupon') },
      { label: t('msme.apply.steps.payment', 'Payment'), note: t('msme.apply.steps.paymentNote', 'Secure gateway') },
      { label: t('msme.apply.steps.confirmation', 'Confirmation'), note: t('msme.apply.steps.confirmationNote', 'Receipt and next steps') },
    ];
  });
}

