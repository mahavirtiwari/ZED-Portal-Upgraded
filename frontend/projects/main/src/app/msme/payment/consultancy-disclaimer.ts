import { Component, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { TextPipe } from '../../content/page-text';
import type { PayRail } from './pay-disclaimer';

/**
 * 2026-12-23 (the user's approved handholding payment design): the disclaimer / instructions card of the handholding payment.
 * As zed-pay-disclaimer (which the surveillance payment keeps), with tinted card heads, the clauses numbered in teal, the consent
 * in a box of its own (amber until ticked, then green) and Back on the left, Accept on the right. No "Key points at a glance"
 * (the user: "Remove the highlighted part. Remove from instructions also.").
 */
@Component({
  selector: 'zed-consultancy-disclaimer',
  imports: [FormsModule, RouterLink, TextPipe],
  host: { class: 'd-block' },
  template: `
    <div class="pd-cols">
      <section class="pd-card" aria-labelledby="pdTitle">
        <header class="pd-head">
          <span class="pd-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M12 3l7 3v5c0 4.5-3 8.3-7 10-4-1.7-7-5.5-7-10V6l7-3z" /><path d="M9 12l2 2 4-4" /></svg></span>
          <h3 id="pdTitle">{{ step() === 'disclaimer' ? ('Disclaimer / declaration' | t: 'msme.payment.disclaimer.title') : ('Instructions' | t: 'msme.payment.disclaimer.instructionsTitle') }}</h3>
        </header>
        <div class="pd-body"><ng-content /></div>
        <div class="pd-bar">
          @if (step() === 'disclaimer') {
            <label class="pd-consent" [class.on]="consent()">
              <input type="checkbox" name="consent" [ngModel]="consent()" (ngModelChange)="consent.set($event)" />
              <span>@if (unitName(); as unit) { {{ 'I have read and understood the disclaimer and accept it on behalf of {unit}.' | t: 'msme.payment.disclaimer.consentText' : { unit } }} } @else { {{ 'I have read and understood the disclaimer and accept it on behalf of my unit.' | t: 'msme.payment.disclaimer.consentNoNameText' }} }
                @if (!consent()) { <small>{{ 'Tick this box to continue.' | t: 'msme.handholdingPayment.disclaimer.tickHint' }}</small> }</span>
            </label>
          }
          <div class="pd-actions">
            <a class="btn pd-back" [routerLink]="backLink()" [queryParams]="backQuery()">← {{ backLabel() }}</a>
            <div class="pd-next">
              <span class="pd-free"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M5 12.5l4.5 4.5L19 7.5" /></svg>{{ 'Nothing is charged at this step.' | t: 'msme.payment.disclaimer.freeNote' }}</span>
              <button type="button" class="btn btn-primary pd-go" [disabled]="busy() || (step() === 'disclaimer' && !consent())" (click)="accept.emit()">{{ 'Accept & proceed →' | t: 'msme.payment.disclaimer.acceptButton' }}</button>
            </div>
          </div>
        </div>
      </section>

      <aside class="pd-rail">
        <section class="pd-card" aria-labelledby="pdPaying">
          <header class="pd-head">
            <span class="pd-ico" aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z" /><path d="M14 3v5h5M9 13h6M9 17h6" /></svg></span>
            <h3 id="pdPaying">{{ 'You are paying for' | t: 'msme.payment.disclaimer.payingTitle' }}</h3>
          </header>
          @let r = rail();
          <div class="pd-level">
            <img [src]="r.logo" alt="" />
            <div><b>{{ r.title }}</b>@if (r.sub) { <small>{{ r.sub }}</small> }</div>
          </div>
          <dl class="pd-facts">
            @for (f of r.facts; track f.label) { <div><dt>{{ f.label }}</dt><dd>{{ f.value }}</dd></div> }
          </dl>
        </section>
      </aside>
    </div>
  `,
  styles: `
    svg { width: 16px; height: 16px; flex: none; fill: none; stroke: currentColor; stroke-width: 2.2; stroke-linejoin: round; stroke-linecap: round; }
    .pd-cols { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 360px); gap: 20px; align-items: start; }
    .pd-card { background: #fff; border: 1px solid #d5e2e3; border-radius: 14px; box-shadow: 0 3px 10px rgba(23, 55, 59, .08); }
    .pd-head { display: flex; align-items: center; gap: 12px; min-height: 56px; padding: 12px 20px; border-bottom: 1px solid #c9dfe1; border-radius: 13px 13px 0 0; background: var(--zt-soft); }
    .pd-head h3 { margin: 0; font-size: 16px; font-weight: 700; color: var(--zt-ink); }
    .pd-ico { flex: none; width: 32px; height: 32px; border-radius: 9px; display: grid; place-items: center; background: var(--zt-dark); color: #fff; }
    .pd-body { padding: 22px 24px 14px; color: #33494c; font-size: 13.5px; font-weight: 500; line-height: 21px; overflow-wrap: anywhere; }
    .pd-body ::ng-deep {
      p { margin: 0 0 14px; font-size: 13.5px; line-height: 21px; color: var(--zt-ink); }
      ol { list-style: none; counter-reset: pd-c; margin: 0; padding: 0; }
      ol + ol, ol + zed-text, zed-text + zed-text { margin-top: 10px; }
      ol[start='2'] { counter-reset: pd-c 1; } ol[start='3'] { counter-reset: pd-c 2; } ol[start='4'] { counter-reset: pd-c 3; }
      ol[start='5'] { counter-reset: pd-c 4; } ol[start='6'] { counter-reset: pd-c 5; } ol[start='7'] { counter-reset: pd-c 6; }
      ol[start='8'] { counter-reset: pd-c 7; } ol[start='9'] { counter-reset: pd-c 8; }
      ol > li { counter-increment: pd-c; position: relative; min-height: 25px; margin: 0 0 12px; padding-left: 40px; }
      ol > li::before { content: counter(pd-c); position: absolute; left: 0; top: -2px; width: 25px; height: 25px; border-radius: 50%;
        display: grid; place-items: center; font-size: 12px; font-weight: 700; color: #fff; background: var(--zt-dark); }
    }
    .pd-bar { padding: 18px 24px 20px; border-top: 1px solid #d5e2e3; background: #f4f8f8; border-radius: 0 0 13px 13px; }
    /* Always in view on a laptop (long Admin texts), unless the window is too low: the text would be hidden behind it. */
    @media (min-width: 992px) and (min-height: 800px) { .pd-bar { position: sticky; bottom: 0; z-index: 2; } }
    .pd-consent { display: flex; gap: 14px; align-items: center; margin: 0 0 16px; padding: 14px 16px; border: 1.5px solid #e0b04a; border-radius: 12px; background: #fff9ea;
      font-size: 14px; font-weight: 600; line-height: 20px; color: var(--zt-ink); cursor: pointer; }
    .pd-consent.on { border-color: #5fb77e; background: #eef8f1; }
    .pd-consent small { display: block; margin-top: 2px; font-size: 12.5px; font-weight: 600; color: #8a5505; }
    .pd-consent input { appearance: none; flex: none; width: 26px; height: 26px; margin: 0; border: 2px solid var(--zt-dark); border-radius: 7px; background: #fff center / 20px no-repeat; cursor: pointer; }
    .pd-consent input:checked { border-color: #1e7a3c; background-color: #1e7a3c;
      background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24' fill='none' stroke='%23fff' stroke-width='3.2' stroke-linecap='round' stroke-linejoin='round'%3E%3Cpath d='M5 12.5l4.5 4.5L19 7.5'/%3E%3C/svg%3E"); }
    .pd-consent input:focus-visible { outline: 2px solid var(--zt-dark); outline-offset: 2px; }
    .pd-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; }
    .pd-back, .pd-go { display: inline-flex; align-items: center; justify-content: center; min-height: 42px; padding: 0 18px; }
    .pd-next { display: flex; align-items: center; gap: 12px; margin-left: auto; }
    .pd-go { min-width: 170px; min-height: 44px; }
    /* Plain grey until the box is ticked: over the applicant skin's disabled teal (an id's weight, styles.scss). */
    .pd-go:not(#zed-x):not(#zed-y):disabled { background-color: #d9e2e3 !important; border-color: #d9e2e3 !important; color: #56696b !important; }
    .pd-free { display: flex; align-items: center; gap: 6px; font-size: 13px; font-weight: 600; color: #1e7a3c; }
    .pd-level { display: flex; align-items: center; gap: 14px; padding: 16px 20px; }
    .pd-level img { width: 56px; height: 56px; object-fit: contain; }
    .pd-level b { display: block; font-size: 16px; font-weight: 700; line-height: 1.35; color: var(--zt-ink); }
    .pd-level small { display: block; margin-top: 2px; color: #56696b; font-size: 12.5px; font-weight: 500; }
    .pd-facts { margin: 0 20px 14px; }
    .pd-facts div { display: flex; justify-content: space-between; gap: 16px; padding: 9px 0; border-top: 1px solid #dde7e8; font-size: 13.5px; }
    .pd-facts dt { font-weight: 500; color: #56696b; }
    .pd-facts dd { margin: 0; text-align: right; font-weight: 600; color: var(--zt-ink); }
    @media (max-width: 991.98px) { .pd-cols { grid-template-columns: minmax(0, 1fr); } }
    @media (max-width: 575.98px) {
      .pd-body { padding: 18px 16px 8px; }
      .pd-bar { padding: 16px 14px; }
      .pd-actions { flex-direction: column; align-items: stretch; }
      .pd-next { display: contents; }
      .pd-free { order: -2; margin: 0 auto; }
      .pd-go { order: -1; }
    }
  `,
})
export class ConsultancyDisclaimer {
  readonly step = input.required<'disclaimer' | 'instructions'>();
  readonly rail = input.required<PayRail>();
  readonly unitName = input<string | null>(null);
  /** A call is running (the instructions' Accept loads the fee summary). */
  readonly busy = input(false);
  readonly backLink = input.required<string | unknown[]>();
  readonly backQuery = input<Record<string, unknown> | null>(null);
  /** The back link's wording (the caller's, through t()). */
  readonly backLabel = input.required<string>();
  readonly accept = output<void>();

  /** The explicit consent to the disclaimer. */
  protected readonly consent = signal(false);
}
