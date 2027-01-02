import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { PortalLinksService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { canonicalLevelCode, isV4Level, levelLogo, levelName } from '../msme/shared/levels';
import { TextPipe, t } from '../content/page-text';

/** A suspension or withdrawal, an expiry or an upgrade (GET /api/verify, 2026-12-18). */
export interface VerifyStatus {
  /** ACTIVE, SUSPENDED, WITHDRAWN, EXPIRED, UPGRADED, or the record's own phase. */
  code: string;
  /** The day it took effect (yyyy-MM-dd), when known. */
  since?: string | null;
  /** The reason recorded with a suspension or withdrawal. */
  reason?: string | null;
  /** The surveillance round of a suspension or withdrawal known only from its mail. */
  round?: number | null;
  /** The higher level of an upgraded certificate. */
  upgradedTo?: string | null;
}

/** GET /api/verify/{type}/{code}. */
export interface VerifyResponse {
  /** Pledge, Bronze, Silver, Gold, ZEDX or a level the Admin added (2026-11-08). */
  certification: string;
  details: Record<string, string | null>;
  /** 2026-12-18: the certification day and the certificate's last day (yyyy-MM-dd), as My Documents gives them. */
  certifiedOn?: string | null;
  validUpto?: string | null;
  status?: VerifyStatus | null;
  /** The level's surveillance rounds (its schedule): due day, or the day it was completed. */
  surveillance?: { round: number; due: string; completedOn: string | null }[] | null;
  /** The renewal of a certificate kept while its level is renewed. */
  renewal?: { certified: boolean; certificateNo: string | null; certifiedOn: string | null } | null;
}

/** Route types of the QR codes (Verify/PC|BC|SC|GC/{code}; V4: XC for ZED-X; a level the Admin added: its code). */
const TYPES = ['pc', 'bc', 'sc', 'gc', 'xc'];
const isType = (type: string) => TYPES.includes(type) || isV4Level(canonicalLevelCode(type));

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

/** "2026-12-16" → "16 December 2026"; any other text as it is. */
export function verifyDay(value: string | null | undefined): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(value ?? '');
  return m ? `${Number(m[3])} ${MONTHS[Number(m[2]) - 1]} ${m[1]}` : (value ?? '');
}

/** The badge of a status: its tone and wording. */
type Tone = 'active' | 'suspended' | 'withdrawn' | 'expired' | 'upgraded';

interface Fact {
  label: string;
  value: string | null | undefined;
  /** Shown larger (the unit's name). */
  wide?: boolean;
}

interface Round {
  label: string;
  value: string;
  done: boolean;
}

/**
 * Public certificate verification, opened from the QR code printed on the pledge, Bronze, Silver, Gold and ZED-X certificates
 * (https://loginzed.msme.gov.in/Verify/BC/{code}, now this site's /Verify/BC/{code}). Port of Views/Verify/Pc|Bc|Sc|Gc.cshtml.
 * 2026-12-18 (the user: "improve the design ... show the correct information ... suspension reason, withdrawal reason"): a status
 * badge on top (green Active, amber Suspended, red Withdrawn, grey Expired, teal Upgraded), the reason and day of a suspension or
 * withdrawal, then the unit, the certificate (valid up to its own last day) and each surveillance round of the level's schedule.
 * Made for phones (most people scan the QR code with one). No contact details: this page is public.
 */
@Component({
  selector: 'zed-verify',
  imports: [TextPipe],
  host: { class: 'd-block verify-page' },
  template: `
    <header class="verify-header">
      @if (links.url('ministry'); as u) {
        <a [href]="u" target="_blank" rel="noopener"><img class="ministry" src="/Images/header/ministry.png" [alt]="'Ministry of MSME' | t: 'public.verify.ministryLogoAlt'" /></a>
      } @else {
        <img class="ministry" src="/Images/header/ministry.png" [alt]="'Ministry of MSME' | t: 'public.verify.ministryLogoAlt'" />
      }
      <img class="zed" src="/Images/header/zed-logo.png" [alt]="'ZED' | t: 'public.verify.zedLogoAlt'" />
    </header>

    <main class="verify-main">
      <p class="eyebrow">{{ 'Certificate verification' | t: 'public.verify.eyebrow' }}</p>
      @if (error()) {
        <section class="verify-card notice" role="alert">
          <h1 class="notice-title">{{ 'This certificate could not be verified' | t: 'public.verify.errorTitle' }}</h1>
          <p class="mb-0">{{ error() }}</p>
        </section>
      }
      @if (result(); as r) {
        <section class="verify-card" [attr.aria-label]="title()">
          <div class="card-top">
            @if (!isPledge()) {
              <img class="level-logo" [src]="logo()" alt="" />
            }
            <div class="top-text">
              <h1 class="cert-title">{{ title() }}</h1>
              <p class="cert-sub">{{ 'Zero Defect Zero Effect (ZED) Certification, Ministry of MSME' | t: 'public.verify.scheme' }}</p>
            </div>
          </div>

          @if (tone(); as tn) {
            <div [class]="'status status-' + tn">
              <span [class]="'badge-pill pill-' + tn"><span class="dot" aria-hidden="true"></span>{{ badge() }}</span>
              <p class="status-line">{{ statusLine() }}</p>
            </div>
          }

          @if (reasonBox(); as b) {
            <div [class]="'reason reason-' + tone()">
              <h2 class="reason-title">{{ b.title }}</h2>
              <p class="reason-text">{{ b.text }}</p>
              @if (b.on) {
                <p class="reason-on">{{ b.on }}</p>
              }
            </div>
          }

          @if (note(); as n) {
            <p class="info-note">{{ n }}</p>
          }

          <h2 class="section-title">{{ 'Unit' | t: 'public.verify.unitSection' }}</h2>
          <dl class="facts">
            @for (f of unitFacts(); track f.label) {
              <div class="fact" [class.fact-wide]="f.wide"><dt>{{ f.label }}</dt><dd>{{ f.value || '—' }}</dd></div>
            }
          </dl>

          @if (isPledge()) {
            <h2 class="section-title">{{ 'Pledge' | t: 'public.verify.pledgeSection' }}</h2>
          } @else {
            <h2 class="section-title">{{ 'Certificate' | t: 'public.verify.certificateSection' }}</h2>
          }
          <dl class="facts">
            @for (f of certificateFacts(); track f.label) {
              <div class="fact"><dt>{{ f.label }}</dt><dd>{{ f.value || '—' }}</dd></div>
            }
          </dl>

          @if (rounds().length) {
            <h2 class="section-title">{{ 'Surveillance' | t: 'public.verify.surveillanceSection' }}</h2>
            <ul class="rounds">
              @for (s of rounds(); track s.label) {
                <li class="round">
                  <span class="round-name">{{ s.label }}</span>
                  <span class="round-chip" [class.round-done]="s.done">{{ s.value }}</span>
                </li>
              }
            </ul>
          }

          <div class="card-foot">
            <p class="checked">{{ 'Checked on {date} against the records of the ZED portal.' | t: 'public.verify.checkedOn' : { date: today } }}</p>
            <button type="button" class="btn btn-dark btn-sm" (click)="print()">{{ 'Print' | t: 'public.verify.printButton' }}</button>
          </div>
        </section>
      }
    </main>
    @if (loading()) {
      <div class="loadingdiv" style="display: block" role="status" aria-live="polite">
        <div class="loadingimage"><div class="loader"></div></div>
      </div>
    }
  `,
  styles: `
    :host { min-height: 100vh; background: var(--zt-pale, #f7fbfb); color: #1f2a2b; font-size: 15px; }
    .verify-header { display: flex; justify-content: space-between; align-items: center; gap: 12px; padding: 10px 16px; background: #fff; border-bottom: 1px solid #dfe7e8; }
    .verify-header .ministry { width: 200px; max-width: 52vw; height: auto; }
    .verify-header .zed { width: 84px; max-width: 22vw; height: auto; }
    .verify-main { max-width: 760px; margin: 0 auto; padding: 16px 12px 32px; }
    .eyebrow { margin: 4px 4px 10px; font-size: 12px; font-weight: 600; letter-spacing: .06em; text-transform: uppercase; color: var(--zt-dark, #24666b); }
    .verify-card { background: #fff; border: 1px solid #d6e2e3; border-radius: 14px; padding: 18px; overflow-wrap: anywhere; }
    .notice-title { font-size: 18px; margin: 0 0 6px; color: #8a1c13; }
    .card-top { display: flex; align-items: center; gap: 14px; padding: 4px 0 14px; border-bottom: 1px solid #e6eeef; }
    .level-logo { width: 64px; height: 64px; object-fit: contain; flex: none; }
    .top-text { min-width: 0; }
    .cert-title { font-size: 22px; line-height: 1.25; margin: 0; color: var(--zt-ink, #174a4e); font-weight: 700; }
    .cert-sub { margin: 4px 0 0; font-size: 13px; color: #55696b; }
    .status { display: flex; flex-wrap: wrap; align-items: center; gap: 8px 12px; margin: 16px 0 0; padding: 12px 14px; border-radius: 10px; border: 1px solid; }
    .status-active { background: #ecf7ef; border-color: #b9e0c4; }
    .status-suspended { background: #fff7e3; border-color: #f0d48f; }
    .status-withdrawn { background: #fdeeec; border-color: #f2bdb6; }
    .status-expired { background: #f1f3f4; border-color: #d3d8da; }
    .status-upgraded { background: var(--zt-tint-2, #eef6f6); border-color: var(--zt-soft-2, #c5e5e8); }
    .badge-pill { display: inline-flex; align-items: center; gap: 7px; padding: 5px 12px; border-radius: 999px; font-size: 14px; font-weight: 700; letter-spacing: .03em; text-transform: uppercase; color: #fff; }
    .badge-pill .dot { width: 8px; height: 8px; border-radius: 50%; background: #fff; }
    .pill-active { background: #1f7a3a; }
    .pill-suspended { background: #a86200; }
    .pill-withdrawn { background: #b42318; }
    .pill-expired { background: #5b6568; }
    .pill-upgraded { background: var(--zt-dark, #24666b); }
    .status-line { margin: 0; font-size: 15px; font-weight: 600; flex: 1 1 220px; }
    .reason { margin: 12px 0 0; padding: 12px 14px; border-radius: 10px; border: 1px solid; }
    .reason-suspended { background: #fffbf0; border-color: #f0d48f; }
    .reason-withdrawn { background: #fff7f6; border-color: #f2bdb6; }
    .reason-title { margin: 0 0 4px; font-size: 13px; font-weight: 700; text-transform: uppercase; letter-spacing: .04em; color: #5a4310; }
    .reason-withdrawn .reason-title { color: #7a1d14; }
    .reason-text { margin: 0; font-size: 15px; line-height: 1.45; }
    .reason-on { margin: 6px 0 0; font-size: 13px; color: #55696b; }
    .info-note { margin: 12px 0 0; padding: 10px 14px; border-radius: 10px; background: var(--zt-tint-2, #eef6f6); border: 1px solid var(--zt-soft-2, #c5e5e8); font-size: 14px; }
    .section-title { margin: 20px 0 8px; font-size: 13px; font-weight: 700; text-transform: uppercase; letter-spacing: .05em; color: var(--zt-dark, #24666b); }
    .facts { display: grid; grid-template-columns: 1fr 1fr; gap: 0; margin: 0; border: 1px solid #e3eced; border-radius: 10px; overflow: hidden; }
    .fact { padding: 10px 14px; border-bottom: 1px solid #e3eced; min-width: 0; }
    .fact:nth-child(odd):not(.fact-wide) { border-right: 1px solid #e3eced; }
    .fact-wide { grid-column: 1 / -1; }
    .fact:last-child, .fact:nth-last-child(2):nth-child(odd):not(.fact-wide) { border-bottom: 0; }
    .facts dt { font-size: 12px; font-weight: 600; color: #5f7375; margin: 0 0 2px; }
    .facts dd { margin: 0; font-size: 15px; font-weight: 600; color: #1f2a2b; }
    .fact-wide dd { font-size: 17px; }
    .rounds { list-style: none; margin: 0; padding: 0; border: 1px solid #e3eced; border-radius: 10px; }
    .round { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 6px 12px; padding: 10px 14px; border-bottom: 1px solid #e3eced; }
    .round:last-child { border-bottom: 0; }
    .round-name { font-weight: 600; }
    .round-chip { font-size: 13px; padding: 3px 10px; border-radius: 999px; background: #f1f3f4; color: #3f4a4c; border: 1px solid #d3d8da; }
    .round-done { background: #ecf7ef; color: #1f6b34; border-color: #b9e0c4; }
    .card-foot { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 10px; margin-top: 18px; padding-top: 14px; border-top: 1px solid #e6eeef; }
    .checked { margin: 0; font-size: 12px; color: #5f7375; flex: 1 1 240px; }
    @media (max-width: 575.98px) {
      .verify-card { padding: 14px; border-radius: 12px; }
      .cert-title { font-size: 19px; }
      .level-logo { width: 52px; height: 52px; }
      .facts { grid-template-columns: 1fr; }
      .fact:nth-child(odd):not(.fact-wide) { border-right: 0; }
      .fact:nth-last-child(2):nth-child(odd):not(.fact-wide) { border-bottom: 1px solid #e3eced; }
    }
    @media print {
      :host { background: #fff; }
      .card-foot button { display: none; }
      .verify-card { border-color: #bbb; }
    }
  `,
})
export class VerifyPage {
  /** Links to pages outside the portal, as the Admin set them (Admin → Links). */
  protected readonly links = inject(PortalLinksService);
  /** Route parameters. */
  readonly type = input<string>('');
  readonly code = input<string>('');

  private readonly http = inject(HttpClient);
  private request = 0;

  protected readonly result = signal<VerifyResponse | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal('');
  protected readonly today = verifyDay(new Date(Date.now() - new Date().getTimezoneOffset() * 60000).toISOString());

  protected readonly isPledge = computed(() => this.result()?.certification === 'Pledge');
  protected readonly logo = computed(() => levelLogo(this.result()?.certification ?? ''));
  protected readonly title = computed(() => {
    const r = this.result();
    if (!r) return '';
    return r.certification === 'Pledge'
      ? t('public.verify.pledgeTitle', 'ZED Pledge')
      : t('public.verify.certificateTitle', '{level} Certificate', { level: levelName(r.certification) });
  });

  /** The status of a certificate (none for the pledge); an older API without it: the procedure's phase. */
  private readonly status = computed<VerifyStatus | null>(() => {
    const r = this.result();
    if (!r || r.certification === 'Pledge') return null;
    if (r.status) return r.status;
    const phase = (r.details['CertificationPhase'] ?? '').trim().toUpperCase();
    return { code: phase === '' || phase === 'CERTIFIED' ? 'ACTIVE' : phase };
  });

  protected readonly tone = computed<Tone | null>(() => {
    const code = this.status()?.code;
    if (!code) return null;
    return code === 'ACTIVE' ? 'active' : code === 'SUSPENDED' ? 'suspended' : code === 'WITHDRAWN' ? 'withdrawn'
      : code === 'UPGRADED' ? 'upgraded' : code === 'SHIFTED' ? 'withdrawn' : 'expired';
  });

  protected readonly badge = computed(() => {
    const s = this.status();
    switch (s?.code) {
      case 'ACTIVE': return t('public.verify.status.active', 'Active');
      case 'SUSPENDED': return t('public.verify.status.suspended', 'Suspended');
      case 'WITHDRAWN': return t('public.verify.status.withdrawn', 'Withdrawn');
      case 'EXPIRED': return t('public.verify.status.expired', 'Expired');
      case 'UPGRADED': return t('public.verify.status.upgraded', 'Upgraded');
      case 'SHIFTED': return t('public.verify.status.shifted', 'Unit shifted');
      default: return s?.code ?? '';
    }
  });

  protected readonly statusLine = computed(() => {
    const s = this.status();
    const r = this.result();
    const valid = verifyDay(r?.validUpto ?? r?.details['DateOfExpiry']);
    switch (s?.code) {
      case 'ACTIVE':
        return valid ? t('public.verify.line.active', 'This certificate is valid up to {date}.', { date: valid }) : t('public.verify.line.activeNoDate', 'This certificate is valid.');
      case 'SUSPENDED': return t('public.verify.line.suspended', 'This certificate is suspended and is not valid until the suspension is lifted.');
      case 'WITHDRAWN': return t('public.verify.line.withdrawn', 'This certificate has been withdrawn and is no longer valid.');
      case 'EXPIRED':
        return s.since || valid ? t('public.verify.line.expired', 'This certificate expired on {date}.', { date: verifyDay(s.since) || valid })
          : t('public.verify.line.expiredNoDate', 'This certificate has expired.');
      case 'UPGRADED':
        return s.upgradedTo
          ? t('public.verify.line.upgraded', 'The unit has moved up to {level} certification; this certificate was replaced.', { level: levelName(s.upgradedTo) })
          : t('public.verify.line.upgradedNoLevel', 'The unit has moved up to a higher level; this certificate was replaced.');
      // 2027-01-02 (the user on rules 103 / 110): a certificate belongs to the place that was assessed.
      case 'SHIFTED': return t('public.verify.line.shifted', 'The unit has shifted to a new location. This certificate is not valid at this address.');
      default: return t('public.verify.line.other', 'Status recorded on the portal: {status}.', { status: s?.code ?? '' });
    }
  });

  /** Why and since when a certificate is suspended or withdrawn. */
  protected readonly reasonBox = computed<{ title: string; text: string; on: string } | null>(() => {
    const s = this.status();
    if (!s || (s.code !== 'SUSPENDED' && s.code !== 'WITHDRAWN')) return null;
    const suspended = s.code === 'SUSPENDED';
    const title = suspended ? t('public.verify.reason.suspendedTitle', 'Reason for suspension') : t('public.verify.reason.withdrawnTitle', 'Reason for withdrawal');
    const text = s.reason?.trim()
      || (s.round
        ? suspended
          ? t('public.verify.reason.suspendedRound', 'Surveillance {round} was not applied for by its due date.', { round: s.round })
          : t('public.verify.reason.withdrawnRound', 'Surveillance {round} was not completed after the suspension.', { round: s.round })
        : t('public.verify.reason.notRecorded', 'The reason is not recorded on the portal. Please contact the ZED team.'));
    const on = s.since
      ? suspended
        ? t('public.verify.reason.suspendedOn', 'Suspended on {date}', { date: verifyDay(s.since) })
        : t('public.verify.reason.withdrawnOn', 'Withdrawn on {date}', { date: verifyDay(s.since) })
      : '';
    return { title, text, on };
  });

  /** An upgrade's day, or the renewal of a kept certificate. */
  protected readonly note = computed(() => {
    const r = this.result();
    const s = this.status();
    if (s?.code === 'UPGRADED' && s.upgradedTo && s.since)
      return t('public.verify.note.upgradedOn', '{level} certified on {date}.', { level: levelName(s.upgradedTo), date: verifyDay(s.since) });
    const n = r?.renewal;
    if (!n) return '';
    return n.certified
      ? t('public.verify.note.renewed', 'Renewed: certificate No. {number} was issued on {date}.', { number: n.certificateNo ?? '', date: verifyDay(n.certifiedOn) })
      : t('public.verify.note.renewing', 'The renewal of this certificate is in progress.');
  });

  protected readonly unitFacts = computed<Fact[]>(() => {
    const d = this.result()?.details ?? {};
    return [
      { label: t('public.verify.unitNameLabel', 'Unit Name'), value: d['EnterpriseName'], wide: true },
      { label: t('public.verify.udyamLabel', 'Udyam Registration No.'), value: d['UdyogAadharNo'], wide: true },
      { label: t('public.verify.addressLabel', 'Address'), value: d['Address'], wide: true },
    ];
  });

  protected readonly certificateFacts = computed<Fact[]>(() => {
    const r = this.result();
    if (!r) return [];
    const d = r.details;
    if (r.certification === 'Pledge')
      return [
        { label: t('public.verify.certificateNoLabel', 'Certificate No.'), value: d['CertificateNo'] },
        { label: t('public.verify.pledgeDateLabel', 'Date of Pledge'), value: d['DateOfPledge'] },
      ];
    return [
      { label: t('public.verify.certificateNoLabel', 'Certificate No.'), value: d['CertificateNo'] },
      { label: t('public.verify.levelLabel', 'Level'), value: levelName(r.certification) },
      { label: t('public.verify.certificationDateLabel', 'Date of Certification'), value: verifyDay(r.certifiedOn) || d['DateOfCertification'] },
      { label: t('public.verify.validUptoLabel', 'Valid up to'), value: verifyDay(r.validUpto) || d['DateOfExpiry'] },
    ];
  });

  /**
   * The surveillance rounds: each completed one with its day; the ones still to come with their due day while the certificate
   * is active or suspended (an expired, withdrawn or upgraded certificate has none to come).
   */
  protected readonly rounds = computed<Round[]>(() => {
    const r = this.result();
    if (!r || r.certification === 'Pledge') return [];
    const open = ['ACTIVE', 'SUSPENDED'].includes(this.status()?.code ?? '');
    const list = r.surveillance ?? this.legacyRounds(r);
    return list
      .filter((s) => s.completedOn || open)
      .map((s) => ({
        label: t('public.verify.surveillanceRound', 'Surveillance {round}', { round: s.round }),
        value: s.completedOn
          ? t('public.verify.surveillanceDone', 'Completed on {date}', { date: verifyDay(s.completedOn) })
          : t('public.verify.surveillanceDue', 'Due by {date}', { date: verifyDay(s.due) }),
        done: !!s.completedOn,
      }));
  });

  /** An older API (the procedure's row only): its due and completion days as they are. */
  protected print(): void {
    window.print();
  }

  private legacyRounds(r: VerifyResponse): { round: number; due: string; completedOn: string | null }[] {
    const d = r.details;
    const done = [d['OldSurveillanceDate'], d['SurveillanceCompletionDate']].filter((x): x is string => !!x);
    const due = [d['FirstSurveDueDate'], d['SecondSurveDueDate']];
    const count = r.certification === 'Bronze' ? 1 : 2;
    return Array.from({ length: count }, (_, i) => ({ round: i + 1, due: due[i] ?? '', completedOn: done[i] ?? null }))
      .filter((s) => s.completedOn || s.due);
  }

  constructor() {
    effect(() => {
      const type = this.type().toLowerCase();
      const code = this.code();
      untracked(() => void this.load(type, code));
    });
  }

  private async load(type: string, code: string): Promise<void> {
    const request = ++this.request;
    this.result.set(null);
    this.error.set('');
    if (!isType(type) || !/^[A-Za-z0-9]{1,50}$/.test(code)) {
      this.error.set(t('public.verify.invalidError', 'Invalid verification link.'));
      return;
    }
    this.loading.set(true);
    try {
      const r = await firstValueFrom(this.http.get<VerifyResponse>(`/api/verify/${type}/${encodeURIComponent(code)}`));
      if (request === this.request) this.result.set(r);
    } catch (err) {
      if (request === this.request) this.error.set(apiErrorMessage(err));
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }
}
