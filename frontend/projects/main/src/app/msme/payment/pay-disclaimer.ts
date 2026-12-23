import { Component, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TextPipe } from '../../content/page-text';
import type { PaymentBilling } from './payment-step';

/** One line of the right rail's facts ("Milestone", "Milestone 2"). */
export interface PayFact {
  label: string;
  value: string;
}

/** What the right rail shows about what is being paid for. */
export interface PayRail {
  logo: string;
  title: string;
  /** "<unit> · <ZED ID>" under the title; hidden when empty. */
  sub: string | null;
  facts: PayFact[];
  /** Handholding: which of its three milestones is being paid (the bar over the facts). */
  milestone?: number | null;
}

/**
 * 2026-11-17 (the user's apply-and-pay designs, as the certification apply flow): the disclaimer / instructions card of the
 * surveillance and handholding payment pages. The Admin's text is projected as it is; on the disclaimer an explicit consent tick
 * comes before Accept &amp; proceed, and the consent bar is pinned to the bottom on a laptop. On the right "You are paying for".
 * 2026-12-23 (the user's approved design, also the certification's in dashboard/apply-flow.ts): no "Key points at a glance"; the
 * consent box is amber, then green once ticked, and only then does the button turn green.
 */
@Component({
  selector: 'zed-pay-disclaimer',
  imports: [FormsModule, RouterLink, TextPipe],
  host: { class: 'd-block' },
  template: `
    <div class="pd-cols">
      <section class="pd-card" aria-labelledby="pdTitle">
        <header class="pd-head">
          <span class="pd-ico" aria-hidden="true">@if (step() === 'disclaimer') { <svg viewBox="0 0 24 24"><path d="M12 3l7 3v5c0 4.5-3 8.3-7 10-4-1.7-7-5.5-7-10V6l7-3z" /><path d="M9 12l2 2 4-4" /></svg> } @else { <svg viewBox="0 0 24 24"><path d="M9 6h11M9 12h11M9 18h11M4 6h.01M4 12h.01M4 18h.01" /></svg> }</span>
          <h3 id="pdTitle">{{ step() === 'disclaimer' ? ('Disclaimer / declaration' | t: 'msme.payment.disclaimer.title') : ('Instructions' | t: 'msme.payment.disclaimer.instructionsTitle') }}</h3>
        </header>
        <div class="pd-body"><ng-content /></div>
        <div class="pd-bar">
          @if (step() === 'disclaimer') {
            <label class="pd-consent" [class.on]="consent()">
              <input type="checkbox" name="consent" [ngModel]="consent()" (ngModelChange)="consent.set($event)" />
              <span>@if (unitName(); as unit) { {{ 'I have read and understood the disclaimer and accept it on behalf of {unit}.' | t: 'msme.payment.disclaimer.consentText' : { unit } }} } @else { {{ 'I have read and understood the disclaimer and accept it on behalf of my unit.' | t: 'msme.payment.disclaimer.consentNoNameText' }} }</span>
            </label>
          }
          <div class="pd-actions">
            <a class="btn pd-back" [routerLink]="backLink()" [queryParams]="backQuery()">← {{ backLabel() ?? ('Back to dashboard' | t: 'msme.payment.disclaimer.backButton') }}</a>
            @let toTick = step() === 'disclaimer' && !consent();
            <button type="button" class="btn btn-primary pd-go pay-go" [disabled]="busy() || toTick" (click)="accept.emit()">{{ toTick ? ('Tick the box to proceed' | t: 'msme.payment.disclaimer.tickButton') : ('Accept & proceed →' | t: 'msme.payment.disclaimer.acceptButton') }}</button>
            <span class="pd-free"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9" /><path d="M12 11v5M12 8h.01" /></svg>{{ 'Nothing is charged at this step.' | t: 'msme.payment.disclaimer.freeNote' }}</span>
          </div>
        </div>
      </section>

      <aside class="pd-rail pd-card" aria-labelledby="pdPaying">
        @let r = rail();
        <div class="pay-top">
          <h3 id="pdPaying">{{ 'You are paying for' | t: 'msme.payment.disclaimer.payingTitle' }}</h3>
          <div class="pay-lv">
            <span><img [src]="r.logo" alt="" /></span>
            <div><b>{{ r.title }}</b>@if (r.sub) { <small>{{ r.sub }}</small> }</div>
          </div>
        </div>
        <div class="pd-fx">
          @if (r.milestone; as m) {
            <div class="pd-ms"><b>{{ 'Milestone {milestone}' | t: 'msme.handholdingPayment.rail.milestoneText' : { milestone: m } }}</b><span>{{ 'of 3' | t: 'msme.handholdingPayment.rail.ofText' }}</span></div>
            <div class="pd-parts" aria-hidden="true">@for (i of [1, 2, 3]; track i) { <i [class.now]="i === m"></i> }</div>
          }
          <dl class="pd-facts">
            @for (f of r.facts; track f.label) { <div><dt>{{ f.label }}</dt><dd>{{ f.value }}</dd></div> }
          </dl>
        </div>
      </aside>
    </div>
  `,
  styleUrls: ['./pay-top.scss', './pay-disclaimer.scss'],
})
export class PayDisclaimer {
  readonly step = input.required<'disclaimer' | 'instructions'>();
  readonly rail = input.required<PayRail>();
  readonly unitName = input<string | null>(null);
  /** A call is running (the instructions' Accept loads the fee summary). */
  readonly busy = input(false);
  readonly backLink = input<string | unknown[]>('/msme/dashboard');
  readonly backQuery = input<Record<string, unknown> | null>(null);
  /** The back link's wording (the caller's, through t()); "Back to dashboard" when not given. */
  readonly backLabel = input<string | null>(null);
  readonly accept = output<void>();

  /** The explicit consent to the disclaimer. */
  protected readonly consent = signal(false);
}

/** The billing details card of the fee step and the "<unit> · <ZED ID>" line, from the unit's registration (api/msme/profile). */
export function billingOf(row: Record<string, string | number | null> | null | undefined): PaymentBilling | null {
  if (!row) return null;
  const v = (k: string) => String(row[k] ?? '').trim();
  const address = [v('PUnitName'), v('PAddress'), v('PDistrictName'), [v('PStateName'), v('PPin')].filter(Boolean).join(' ')].filter(Boolean).join(', ');
  const b: PaymentBilling = { name: v('EnterpriseName') || null, address: address || null, zedId: v('ZedId') || null,
    unit: [v('PUnitName') || v('EnterpriseName'), v('ZedId')].filter(Boolean).join(' · ') || null };
  return b.name || b.address || b.zedId ? b : null;
}
