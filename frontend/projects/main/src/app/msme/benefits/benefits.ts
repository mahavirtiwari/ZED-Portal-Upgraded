import { formatDate } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { TextPipe, t } from '../../content/page-text';
import { canonicalLevelCode, levelLogo, levelName } from '../shared/levels';
import { BenefitPayment, BenefitReward, BenefitStatus, Benefits } from './benefits.api';

interface Group {
  key: string;
  name: string;
  logo: string | null;
  payments: BenefitPayment[];
  total: number;
}

/**
 * 2026-12-29 (old-versus-new rules, row 10; design 3 approved): every benefit the unit received, in a block per level with all
 * the payments taken at that level: scheme, category, date, reference and the amount really paid (with the approved one when it
 * differs). Apart from them, and not in the total: the claims not paid yet and the joining reward (taken off a fee).
 * Used by the dashboard's "Benefits received" pop-up and, with paymentsOnly, by a scheme's page.
 */
@Component({
  selector: 'zed-benefits',
  imports: [TextPipe],
  host: { class: 'd-block' },
  template: `
    @let d = data();
    @if (d.payments.length) {
      <div class="bn-total">
        <div><small>{{ 'Total received in your bank account' | t: 'msme.dashboard.benefits.total' }}</small><b>{{ rupees(total()) }}</b></div>
        <span>{{ count(d.payments.length) }}</span>
      </div>
      @for (g of groups(); track g.key) {
        <section class="bn-level bn-{{ g.key.toLowerCase() }}" [attr.data-level]="g.key">
          <header>
            @if (g.logo) { <img [src]="g.logo" alt="" /> }
            <h4>{{ g.name }}</h4>
            <span>{{ count(g.payments.length) }}@if (g.payments.length > 1) { · {{ rupees(g.total) }} }</span>
          </header>
          @for (p of g.payments; track p.key) {
            <article class="bn-pay">
              <div class="bn-top">
                <h5>{{ p.scheme }}</h5>
                <div class="bn-amt">
                  <b>{{ p.amount === null ? missing() : rupees(p.amount) }}</b>
                  @if (p.approved !== null) { <small>{{ 'Approved {amount}' | t: 'msme.dashboard.benefits.approved' : { amount: rupees(p.approved) } }}</small> }
                </div>
              </div>
              <dl>
                <div><dt>{{ 'Category' | t: 'msme.dashboard.benefits.category' }}</dt><dd>{{ p.category || missing() }}</dd></div>
                <div><dt>{{ 'Date of payment' | t: 'msme.dashboard.benefits.date' }}</dt><dd>{{ date(p.paidOn) || missing() }}</dd></div>
                <div><dt>{{ 'Reference no. (UTR)' | t: 'msme.dashboard.benefits.reference' }}</dt><dd>{{ p.reference || missing() }}</dd></div>
              </dl>
            </article>
          }
        </section>
      }
      @if (without(); as names) { <p class="bn-without">{{ 'No benefit received at: {levels}' | t: 'msme.dashboard.benefits.without' : { levels: names } }}</p> }
    } @else {
      <div class="bn-none">
        <span aria-hidden="true">₹</span>
        <b>{{ 'No benefit received yet' | t: 'msme.dashboard.benefits.noneTitle' }}</b>
        <p>{{ 'When a benefit is paid to your bank account, its date, amount and payment reference will show here.' | t: 'msme.dashboard.benefits.noneText' }}</p>
      </div>
    }
    @if (!paymentsOnly()) {
      @if (d.running.length) {
        <h4 class="bn-sub">{{ 'In progress, not paid yet' | t: 'msme.dashboard.benefits.runningTitle' }}</h4>
        @for (r of d.running; track r.key) {
          <div class="bn-row">
            <div class="bn-what">
              <span class="bn-chip bn-{{ (r.level || 'other').toLowerCase() }}">{{ name(r.level) }}</span><b>{{ r.scheme }}</b>
              @if (date(r.appliedOn); as on) { <small>{{ 'Applied on {date}' | t: 'msme.dashboard.benefits.appliedOn' : { date: on } }}</small> }
            </div>
            <div class="bn-state">
              <span>{{ status(r.status) }}</span>
              @if (r.amount) {
                <small>@if (r.status === 'approved' || r.status === 'paymentRejected') { {{ 'Approved {amount}' | t: 'msme.dashboard.benefits.approved' : { amount: rupees(r.amount) } }} }
                  @else { {{ 'Eligible amount {amount}' | t: 'msme.dashboard.benefits.eligible' : { amount: rupees(r.amount) } }} }</small>
              }
            </div>
          </div>
        }
      }
      @if (d.rewards.length) {
        <h4 class="bn-sub">{{ 'Taken off your fee' | t: 'msme.dashboard.benefits.rewardTitle' }}</h4>
        @for (r of d.rewards; track $index) {
          <div class="bn-row">
            <div class="bn-what">
              <span class="bn-chip bn-{{ (r.level || 'other').toLowerCase() }}">{{ name(r.level) }}</span><b>{{ 'Joining Reward' | t: 'msme.dashboard.benefits.reward' }}</b>
              <small>{{ fee(r.fee) }}@if (date(r.usedOn); as on) {, {{ on }}}</small>
            </div>
            <div class="bn-state"><b>{{ r.amount === null ? missing() : rupees(r.amount) }}</b><small>{{ 'Not a bank payment' | t: 'msme.dashboard.benefits.notBank' }}</small></div>
          </div>
        }
      }
    }
  `,
  styles: `
    :host { container-type: inline-size; font-size: 14px; color: #232527; }
    h4, h5, p, dl, dd { margin: 0; }
    .bn-total { display: flex; justify-content: space-between; align-items: center; gap: 12px; margin-bottom: 14px; padding: 14px 18px; border-radius: 12px; background: var(--zt-tint-2); }
    .bn-total small { display: block; font-size: 13px; color: #5b7074; }
    .bn-total b { font-size: 26px; font-weight: 700; line-height: 1.25; color: #1e7a3c; }
    .bn-total span { flex: none; font-weight: 600; color: var(--zt-dark); }
    .bn-level { margin-bottom: 12px; border: 1px solid #dde7e8; border-radius: 12px; overflow: hidden; }
    .bn-level > header { display: flex; align-items: center; gap: 10px; min-height: 48px; padding: 8px 16px; font-weight: 700; }
    .bn-level img { flex: none; width: 32px; height: 32px; object-fit: contain; }
    .bn-level h4 { min-width: 0; font-size: 15px; font-weight: 700; color: inherit; }
    .bn-level > header span { margin-left: auto; font-size: 14px; text-align: right; }
    .bn-level > header, .bn-chip { background: var(--zt-tint); color: var(--zt-dark); }
    .bn-bronze > header, .bn-chip.bn-bronze { background: #f6e3d8; color: #8f431e; }
    .bn-silver > header, .bn-chip.bn-silver { background: #e8ecef; color: #4a555c; }
    .bn-gold > header, .bn-chip.bn-gold { background: #fbf0cf; color: #7c5a0c; }
    .bn-pay { padding: 12px 16px; }
    .bn-pay + .bn-pay { border-top: 1px solid #dde7e8; }
    .bn-top { display: flex; justify-content: space-between; gap: 12px; }
    .bn-top h5 { min-width: 0; font-size: 14.5px; font-weight: 700; line-height: 1.5; color: var(--zt-ink); overflow-wrap: anywhere; }
    .bn-amt { flex: none; text-align: right; }
    .bn-amt b { font-size: 17px; font-weight: 700; color: #1e7a3c; }
    .bn-amt small { display: block; font-size: 12px; font-weight: 600; color: #8a5a08; }
    dl { display: grid; grid-template-columns: 1.3fr .8fr 1.2fr; gap: 6px 18px; margin-top: 8px; }
    dt { font-size: 12px; font-weight: 400; color: #5b7074; }
    dd { font-size: 13.5px; font-weight: 600; overflow-wrap: anywhere; }
    .bn-without { margin-top: 12px; color: #5b7074; }
    .bn-sub { margin: 20px 0 10px; font-size: 14px; font-weight: 700; color: var(--zt-ink); }
    .bn-row { display: flex; justify-content: space-between; align-items: center; gap: 14px; margin-bottom: 8px; padding: 10px 16px; border: 1px dashed #b9cccd; border-radius: 12px; }
    .bn-what { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 10px; min-width: 0; }
    .bn-what small, .bn-state small { font-size: 12.5px; color: #5b7074; }
    .bn-chip { padding: 2px 9px; border-radius: 6px; font-size: 12.5px; font-weight: 700; }
    .bn-state { flex: none; max-width: 50%; text-align: right; }
    .bn-state span { display: inline-block; padding: 2px 10px; border-radius: 10px; background: #fdf2dc; color: #8a5606; font-size: 12px; font-weight: 700; }
    .bn-state b { color: #1e7a3c; }
    .bn-state small { display: block; margin-top: 3px; }
    .bn-none { padding: 26px 16px 30px; text-align: center; }
    .bn-none span { display: inline-grid; place-items: center; width: 52px; height: 52px; border-radius: 50%; background: var(--zt-tint); color: var(--zt-dark); font-size: 24px; font-weight: 700; }
    .bn-none b { display: block; margin-top: 10px; font-size: 17px; font-weight: 700; color: var(--zt-ink); }
    .bn-none p { max-width: 400px; margin: 6px auto 0; color: #5b7074; }
    @container (max-width: 560px) {
      dl { grid-template-columns: minmax(0, 1fr); }
      /* A value too long for the rest of the line (a UTR) goes whole to the next one. */
      dl > div { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 0 14px; }
      dt { font-size: 13px; }
      dd { min-width: 0; max-width: 100%; margin-left: auto; text-align: right; }
      .bn-row { align-items: flex-start; }
      .bn-what { flex-direction: column; align-items: flex-start; }
    }
  `,
})
export class BenefitsView {
  readonly data = input.required<Benefits>();
  /** The levels to name in "No benefit received at: …" when nothing was paid at them. */
  readonly levels = input<readonly string[]>([]);
  /** A scheme's page: its payments only (its claim in progress is the page itself). */
  readonly paymentsOnly = input(false);

  protected readonly total = computed(() => sum(this.data().payments));

  /** A block per level, in the server's order (the Admin's order of the levels). */
  protected readonly groups = computed<Group[]>(() => {
    const out: Group[] = [];
    for (const p of this.data().payments) {
      const code = canonicalLevelCode(p.level);
      const key = code ?? p.level ?? 'other';
      let g = out.find((x) => x.key === key);
      if (!g) out.push((g = { key, name: this.name(p.level), logo: code ? levelLogo(code) : null, payments: [], total: 0 }));
      g.payments.push(p);
    }
    for (const g of out) g.total = sum(g.payments);
    return out;
  });

  protected readonly without = computed(() => {
    const got = new Set(this.groups().map((g) => g.key.toLowerCase()));
    return this.levels().filter((l) => !got.has(l.toLowerCase())).map((l) => levelName(l)).join(', ');
  });

  protected name(level: string | null): string {
    switch (level) {
      case 'Registration': return t('msme.dashboard.benefits.registration', 'After registration');
      case 'Handholding': return t('msme.dashboard.benefits.handholding', 'After handholding');
      case null: return t('msme.dashboard.benefits.other', 'Other benefits');
      default: return levelName(level);
    }
  }

  protected count(n: number): string {
    return n === 1 ? t('msme.dashboard.benefits.payment', '1 payment') : t('msme.dashboard.benefits.payments', '{n} payments', { n });
  }

  protected status(s: BenefitStatus): string {
    switch (s) {
      case 'verification': return t('msme.dashboard.benefits.status.verification', 'Under verification');
      case 'correction': return t('msme.dashboard.benefits.status.correction', 'Correction needed');
      case 'qc': return t('msme.dashboard.benefits.status.qc', 'Quality check');
      case 'approved': return t('msme.dashboard.benefits.status.approved', 'Approved, payment awaited');
      case 'onhold': return t('msme.dashboard.benefits.status.onHold', 'On hold');
      case 'paymentRejected': return t('msme.dashboard.benefits.status.paymentRejected', 'Payment rejected');
      default: return t('msme.dashboard.benefits.status.submitted', 'Submitted');
    }
  }

  protected fee(f: BenefitReward['fee']): string {
    switch (f) {
      case 'handholding': return t('msme.dashboard.benefits.handholdingFee', 'Handholding fee');
      case 'surveillance': return t('msme.dashboard.benefits.surveillanceFee', 'Surveillance fee');
      default: return t('msme.dashboard.benefits.certificationFee', 'Certification fee');
    }
  }

  /** An old record without the fact. */
  protected missing(): string {
    return t('msme.dashboard.benefits.missing', 'Not recorded');
  }

  /** ₹ 45,000 (paise only when there are any); the sign never parts from the number. */
  protected rupees(n: number): string {
    return '₹\u00a0' + n.toLocaleString('en-IN', { minimumFractionDigits: Number.isInteger(n) ? 0 : 2, maximumFractionDigits: 2 });
  }

  /** 18 Dec 2026, never broken over two lines. */
  protected date(iso: string | null): string {
    return iso ? formatDate(iso, 'd MMM y', 'en-US').replaceAll(' ', '\u00a0') : '';
  }
}

function sum(payments: readonly BenefitPayment[]): number {
  return Math.round(payments.reduce((n, p) => n + (p.amount ?? 0), 0) * 100) / 100;
}
