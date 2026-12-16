import { HttpClient } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { PortalLinksService, apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { canonicalLevelCode, isV4Level, levelName } from '../msme/shared/levels';
import { TextPipe, t } from '../content/page-text';

/** GET /api/verify/{type}/{code}. */
export interface VerifyResponse {
  /** Pledge, Bronze, Silver, Gold, ZEDX or a level the Admin added (2026-11-08). */
  certification: string;
  details: Record<string, string | null>;
}

/** Route types of the QR codes (Verify/PC|BC|SC|GC/{code}; V4: XC for ZED-X; a level the Admin added: its code). */
const TYPES = ['pc', 'bc', 'sc', 'gc', 'xc'];
const isType = (type: string) => TYPES.includes(type) || isV4Level(canonicalLevelCode(type));

interface Line {
  label: string;
  value: string | null;
}

/**
 * Public certificate verification, opened from the QR code printed on the pledge, Bronze, Silver and Gold
 * certificates (https://loginzed.msme.gov.in/Verify/BC/{code}). Port of Views/Verify/Pc|Bc|Sc|Gc.cshtml.
 */
@Component({
  selector: 'zed-verify',
  imports: [TextPipe],
  host: { class: 'd-block' },
  template: `
    <header class="verify-header">
      @if (links.url('ministry'); as u) {<a [href]="u" target="_blank" rel="noopener"><img src="/Images/header/ministry.png" [alt]="'Ministry of MSME' | t: 'public.verify.ministryLogoAlt'" width="200" /></a>} @else {<img src="/Images/header/ministry.png" [alt]="'Ministry of MSME' | t: 'public.verify.ministryLogoAlt'" width="200" />}
      <img src="/Images/header/zed-logo.png" [alt]="'ZED' | t: 'public.verify.zedLogoAlt'" width="100" />
    </header>
    <div class="container form-page">
      <div class="row justify-content-center">
        <div class="col-md-8">
          @if (error()) {
            <div class="alert alert-danger mt-4" role="alert">{{ error() }}</div>
          }
          @if (result(); as r) {
            <table class="table table-bordered table-striped mt-4">
              <thead>
                <tr>
                  <th class="text-center">
                    <h3 style="color: #fff">{{ '{level} Certification Details' | t: 'public.verify.title' : { level: levelName(r.certification) } }}</h3>
                    <small>{{ r.certification === 'Pledge' ? r.details['DateOfPledge'] : r.details['DateOfCertification'] }}</small>
                  </th>
                </tr>
              </thead>
              <tbody>
                @for (l of lines(); track l.label) {
                  <tr><td><strong>{{ l.label }}: </strong><br class="d-sm-none" />{{ l.value }}</td></tr>
                }
              </tbody>
            </table>
          }
        </div>
      </div>
    </div>
    @if (loading()) {
      <div class="loadingdiv" style="display: block" role="status" aria-live="polite">
        <div class="loadingimage"><div class="loader"></div></div>
      </div>
    }
  `,
  styles: `
    .verify-header { display: flex; justify-content: space-between; align-items: center; padding: 12px 24px; border-bottom: 1px solid #ddd; }
    thead th { background: var(--zt-mid); color: #fff; }
  `,
})
export class VerifyPage {
  protected readonly levelName = levelName;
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

  protected readonly lines = computed<Line[]>(() => {
    const r = this.result();
    if (!r) return [];
    const d = r.details;
    const common: Line[] = [
      { label: t('public.verify.unitNameLabel', 'Unit Name'), value: d['EnterpriseName'] },
      { label: t('public.verify.udyamLabel', 'Udyam Registration No.'), value: d['UdyogAadharNo'] },
      { label: t('public.verify.addressLabel', 'Address'), value: d['Address'] },
    ];
    if (r.certification === 'Pledge') {
      return [...common, { label: t('public.verify.pledgeDateLabel', 'Date of Pledge'), value: d['DateOfPledge'] }, { label: t('public.verify.certificateNoLabel', 'Certificate No.'), value: d['CertificateNo'] }];
    }
    const lines: Line[] = [
      ...common,
      { label: t('public.verify.certificationDateLabel', 'Date of Certification'), value: d['DateOfCertification'] },
      { label: t('public.verify.validUptoLabel', 'Certificate Valid upto'), value: d['DateOfExpiry'] },
      { label: t('public.verify.certificateNoLabel', 'Certificate No.'), value: d['CertificateNo'] },
      { label: t('public.verify.statusLabel', 'Certification Status'), value: d['CertificationPhase'] },
    ];
    const completed = d['SurveillanceCompletionDate'];
    if (r.certification === 'Bronze') {
      lines.push(completed
        ? { label: t('public.verify.surveillanceDoneLabel', 'Surveillance completed on'), value: completed }
        : { label: t('public.verify.surveillanceDueLabel', 'Surveillance Due Date'), value: d['FirstSurveDueDate'] });
    } else if (d['OldSurveillanceDate']) {
      lines.push({ label: t('public.verify.surveillance1DoneLabel', 'Surveillance 1 completed on'), value: d['OldSurveillanceDate'] });
      lines.push({ label: t('public.verify.surveillance2DoneLabel', 'Surveillance 2 completed on'), value: completed });
    } else {
      lines.push(completed
        ? { label: t('public.verify.surveillance1DoneLabel', 'Surveillance 1 completed on'), value: completed }
        : { label: t('public.verify.surveillance1DueLabel', 'Surveillance 1 Due Date'), value: d['FirstSurveDueDate'] });
      // V4 (migration 0050): the second due date from the level's settings, once surveillance 1 is completed.
      if (completed && d['SecondSurveDueDate']) lines.push({ label: t('public.verify.surveillance2DueLabel', 'Surveillance 2 Due Date'), value: d['SecondSurveDueDate'] });
    }
    return lines;
  });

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
