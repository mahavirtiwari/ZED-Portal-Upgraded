import { DOCUMENT, NgTemplateOutlet, UpperCasePipe } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, InjectionToken, OnDestroy, OnInit, computed, inject, input, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { withApiBase } from '../api-base';
import {
  REPORT_KINDS, ReportBasic, ReportCheckpoint, ReportJourneyStep, ReportKind, ReportPage, ReportRequirement, ReportRow, ReportSection, ReportStepName,
  ReportTarget, reportApiUrl, reportLinkApiUrl,
} from './report.api';
import { TextPipe, t } from '../content/page-text';
import { linkTokenHeaders, takeLinkToken } from '../public/link-token';
import { MilestoneReport, milestoneParametersTitle } from '../milestone-report/milestone-report';
import { handholdingMilestoneName } from '../msme/handholding/handholding.api';

/** The <style> of the printed report's running header and footer (v3). */
const PRINT_STYLE_ID = 'zed-report-print';

/** Opens the browser's print dialog (replaced in tests). */
export const PRINT_PAGE = new InjectionToken<() => void>('PRINT_PAGE', { providedIn: 'root', factory: () => () => window.print() });

interface Chip { id: string; label: string }

/**
 * A ZED report as a page (2026-11-15, docs/designs/reports-html.html): the assessment, surveillance or handholding milestone
 * report, built by the server from the live data each time it is opened (nothing is stored), shown as A4 sheets with a toolbar.
 * Print and Download PDF both open the browser's print dialog: Download PDF names the file and the reader chooses "Save as PDF"
 * (no PDF library; @media print in styles/_report.scss gives clean A4 pages and hides the toolbar).
 * <ul>
 * <li>/msme/report/{kind}/{level}[?record=…|?milestone=n]: the signed-in MSME's own report.</li>
 * <li>/staff/report/{kind}/{level}/{zedId}[?milestone=n]: a record staff may see (also a DRAFT before the final submit).</li>
 * <li>/report/link?t=…: a signed link from the ZED MSME, assessor or consultant app (no web sign-in), valid for 10 minutes.</li>
 * </ul>
 * The styles are global (styles/_report.scss, scoped under .zed-report): the component style budget is 8 kB.
 */
/** A route input as text: '' when the address does not carry it. */
const orEmpty = (value: string | number | null | undefined): string => (value == null ? '' : String(value));

/** "ZED Silver", and "ZED-X" itself (never "ZED ZED-X"). */
export const zedTitle = (name: string | null | undefined): string => {
  const n = (name ?? '').trim();
  return /^zed/i.test(n) ? n : `ZED ${n}`;
};

@Component({
  selector: 'zed-report-page',
  imports: [NgTemplateOutlet, UpperCasePipe, TextPipe, MilestoneReport],
  templateUrl: './report-page.html',
})
export class ReportPageView implements OnInit, OnDestroy {
  /**
   * Route parameters and query parameters (component input binding). The router sets an input the address does not carry
   * to undefined (not to the default), so each one is read as '' then.
   */
  readonly kind = input('', { transform: orEmpty });
  readonly level = input('', { transform: orEmpty });
  readonly zedId = input('', { transform: orEmpty });
  readonly record = input('', { transform: orEmpty });
  readonly milestone = input('', { transform: orEmpty });
  /** 2026-12-17: an earlier handholding round of the level (Gold taken at Bronze, then again at Silver). */
  readonly round = input('', { transform: orEmpty });
  /** /report/link?t=… (the query parameter t). */
  readonly token = input('', { alias: 't', transform: orEmpty });

  private readonly http = inject(HttpClient);
  private readonly title = inject(Title);
  private readonly document = inject(DOCUMENT);
  private readonly print = inject(PRINT_PAGE);

  protected readonly report = signal<ReportPage | null>(null);
  protected readonly zedTitle = zedTitle;
  protected readonly loading = signal(true);
  protected readonly error = signal('');

  protected readonly toolbarTitle = computed(() => {
    const r = this.report();
    if (!r) return t('common.report.title', 'ZED Report');
    if (r.kind === 'milestone') {
      const n = r.milestone?.number ?? 0;
      // 2026-12-16: the milestone's one name for every level (Silver, Gold, ZED-X), as on the handholding page.
      const name = handholdingMilestoneName(n);
      return name
        ? t('common.report.milestoneNamedTitle', 'Handholding Report · Milestone {no} ({name})', { no: n, name })
        : t('common.report.milestoneTitle', 'Handholding Report · Milestone {no}', { no: n });
    }
    const level = zedTitle(r.levelName);
    return r.kind === 'surveillance'
      ? t('common.report.surveillanceTitle', 'Surveillance Report · {level}', { level })
      : t('common.report.assessmentTitle', 'Assessment Report · {level}', { level });
  });

  /** The section chips of the toolbar; each scrolls to its sheet. */
  protected readonly chips = computed<Chip[]>(() => {
    const r = this.report();
    if (!r || r.storedPdf) return [];
    if (r.kind === 'milestone') {
      const m = r.milestone;
      const d = m?.detail;
      if (!m || !d) return [];
      return [
        { id: 'ms-cover', label: t('common.report.chip.cover', 'Cover') },
        { id: 'ms-disclaimer', label: t('common.report.ms.disclaimer.title', 'Disclaimer') },
        { id: 'ms-unit', label: t('common.report.ms.unit.title', 'Unit overview') },
        ...(d.team.length || d.events.length ? [{ id: 'ms-visit', label: t('common.report.ms.visit.titleMeetings', 'Visit and meetings') }] : []),
        ...(d.parameters.some((p) => p.requirements.length) ? [{ id: 'ms-results', label: t('common.caseStudy.results.title', 'Results at a glance') }] : []),
        ...(d.figures.length ? [{ id: 'ms-figures', label: t('common.report.ms.chip.figures', 'Figures') }] : []),
        ...(d.parameters.length ? [{ id: 'ms-parameters', label: milestoneParametersTitle(m.number) }] : []),
        { id: 'ms-way', label: t('common.report.ms.way.title', 'Way forward') },
      ];
    }
    return [
      { id: 'rv-cover', label: t('common.report.chip.cover', 'Cover') },
      { id: 'rv-about', label: t('common.report.chip.about', 'About') },
      { id: 'rv-unit', label: t('common.report.chip.unit', 'Unit details') },
      { id: 'rv-summary', label: t('common.report.chip.summary', 'Summary') },
      { id: 'rv-basic', label: t('common.report.chip.basic', 'Basic information') },
      ...(r.findings.length ? [{ id: 'rv-findings', label: t('common.report.chip.findings', 'Findings') }] : []),
      ...(r.ncRounds.length ? [{ id: 'rv-nc', label: t('common.report.chip.nc', 'Non-conformances') }] : []),
      { id: 'rv-way', label: t('common.report.chip.way', 'Way forward') },
    ];
  });

  ngOnInit(): void {
    void this.load();
  }

  ngOnDestroy(): void {
    this.document.getElementById(PRINT_STYLE_ID)?.remove();
  }

  // ------------------------------------------------------------------ v3 (2026-12-01): laid out by the case's own flow

  /** The assessments the case had (Desktop, Remote, Onsite); an older server without them: one answer column. */
  protected stepsOf(r: ReportPage): (ReportStepName | 'Answer')[] {
    return r.flow?.steps?.length ? r.flow.steps : ['Answer'];
  }

  /** The remote or onsite step, when the case had one. */
  protected visitStep(r: ReportPage): ReportStepName | null {
    return r.flow?.steps?.find((s) => s !== 'Desktop') ?? null;
  }

  /** The step the case closed at (its answers are the requirement's result). */
  protected closingStep(r: ReportPage): ReportStepName | 'Answer' {
    const steps = this.stepsOf(r);
    return steps[steps.length - 1];
  }

  protected stepLabel(step: string): string {
    switch (step) {
      case 'Desktop': return t('common.report.v3.step.desktop', 'Desktop');
      case 'Remote': return t('common.report.v3.step.remote', 'Remote');
      case 'Onsite': return t('common.report.v3.step.onsite', 'Onsite');
      default: return t('common.report.v3.step.answer', 'Answer');
    }
  }

  protected stepsText(r: ReportPage): string {
    return this.stepsOf(r).map((s) => this.stepLabel(s)).join(' · ');
  }

  /** "Desktop + Onsite assessment", "Remote assessment only" (surveillance: "… surveillance"). */
  protected flowLabel(r: ReportPage): string {
    const steps = r.flow?.steps ?? [];
    if (!steps.length) return r.kind === 'surveillance' ? t('common.report.v3.flow.surveillance', 'Surveillance') : t('common.report.v3.flow.assessment', 'Assessment');
    const names = steps.map((s) => this.stepLabel(s)).join(' + ');
    if (r.kind === 'surveillance') {
      return steps.length === 1
        ? t('common.report.v3.flow.surveillanceOnly', '{steps} surveillance only', { steps: names })
        : t('common.report.v3.flow.surveillanceSteps', '{steps} surveillance', { steps: names });
    }
    return steps.length === 1
      ? t('common.report.v3.flow.only', '{steps} assessment only', { steps: names })
      : t('common.report.v3.flow.steps', '{steps} assessment', { steps: names });
  }

  /** The assessment team; the cover leaves out the surveillance due date. */
  protected teamOf(r: ReportPage, withDue: boolean): ReportRow[] {
    return (r.team ?? []).filter((m) => m.value && (withDue || m.label !== 'surveillanceDue'));
  }

  protected teamLabel(role: string): string {
    switch (role) {
      case 'agency': return t('common.report.v3.team.agency', 'Assessment agency');
      case 'Desktop': return t('common.report.v3.team.desktop', 'Desktop assessor');
      case 'Remote': return t('common.report.v3.team.remote', 'Remote assessor (lead)');
      case 'Onsite': return t('common.report.v3.team.onsite', 'Onsite assessor (lead)');
      case 'co': return t('common.report.v3.team.co', 'Co-assessor');
      case 'surveillanceDue': return t('common.report.v3.team.surveillanceDue', 'Next surveillance due');
      default: return role;
    }
  }

  protected activityLabel(activity: string): string {
    if (activity === 'Manufacturing') return t('common.report.v3.manufacturing', 'Manufacturing');
    if (activity === 'Service') return t('common.report.v3.service', 'Service');
    return activity;
  }

  protected nicLabel(digits: string): string {
    switch (digits) {
      case '2-digit': return t('common.report.v3.nic2', 'Division · 2-digit');
      case '4-digit': return t('common.report.v3.nic4', 'Class · 4-digit');
      case '5-digit': return t('common.report.v3.nic5', 'Sub-class · 5-digit');
      default: return digits;
    }
  }

  protected journeyTitle(j: ReportJourneyStep): string {
    switch (j.kind) {
      case 'submitted': return t('common.report.v3.j.submitted', 'Application submitted');
      case 'Desktop': return t('common.report.v3.j.desktop', 'Desktop assessment');
      case 'Remote': return t('common.report.v3.j.remote', 'Remote assessment');
      case 'Onsite': return t('common.report.v3.j.onsite', 'Onsite assessment');
      case 'nc': return t('common.report.v3.j.nc', 'NC round {no}', { no: j.round });
      case 'certified': return t('common.report.v3.j.certified', 'Certified');
      case 'partial': return t('common.report.v3.j.partial', 'Partially rejected');
      case 'rejected': return t('common.report.v3.j.rejected', 'Rejected');
      case 'surveillance': return t('common.report.v3.j.surveillance', 'Surveillance completed');
      case 'draft': return t('common.report.v3.j.draft', 'Final submit (pending)');
      default: return j.kind;
    }
  }

  /** 2026-12-17 (e2e): why a rejected case was rejected, in the summary card; [] when not known. */
  protected rejectionReasons(r: ReportPage): string[] {
    const x = r.rejection;
    if (!r.rejected || !x) return [];
    const out: string[] = [];
    if (x.cause === 'notAnswered') {
      out.push(x.answerBy
        ? t('common.report.v3.rej.notAnsweredBy', 'The unit did not answer NC round {round} by {date}.', { round: x.round, date: x.answerBy })
        : t('common.report.v3.rej.notAnswered', 'The unit did not answer NC round {round} in time.', { round: x.round }));
    } else if (x.cause === 'stillOpen') {
      out.push(t('common.report.v3.rej.stillOpen', 'Non-conformances were still open after NC round {round}, the last round allowed.', { round: x.round }));
    }
    if (x.decision === 'system') {
      out.push(x.reviewDays > 0
        ? t('common.report.v3.rej.notReviewedDays', 'The assessment agency did not review the partial rejection within {days} days, so the application was rejected.', { days: x.reviewDays })
        : t('common.report.v3.rej.notReviewed', 'The assessment agency did not review the partial rejection in time, so the application was rejected.'));
    } else if (x.decision === 'agency') {
      out.push(t('common.report.v3.rej.agency', 'The assessment agency confirmed the rejection.'));
    } else if (x.decision === 'masterAdmin') {
      out.push(t('common.report.v3.rej.masterAdmin', 'The ZED team confirmed the rejection.'));
    }
    return out;
  }

  /** Share of the assessed requirements that conformed (the summary's ring). */
  protected score(r: ReportPage): number {
    const total = r.sectionResults.filter((s) => !s.exempted).reduce((a, s) => a + s.total, 0);
    const ok = r.sectionResults.filter((s) => !s.exempted).reduce((a, s) => a + s.conformed, 0);
    return total > 0 ? Math.round((ok / total) * 100) : 0;
  }

  protected dash(pct: number): string {
    const c = 2 * Math.PI * 15.9;
    return `${((pct / 100) * c).toFixed(2)} ${c.toFixed(2)}`;
  }

  protected conformedIn(s: ReportSection): number {
    return s.requirements.filter((q) => q.tone === 'y').length;
  }

  protected same(b: ReportBasic): boolean {
    const norm = (v: string | null) => (v ?? '').split(',').map((x) => x.trim().toLowerCase()).filter(Boolean).sort().join(',');
    return norm(b.unit) === norm(b.assessor);
  }

  /** A checkpoint's answer at a step (an older server: the one answer). */
  protected answerOf(r: ReportPage, c: ReportCheckpoint, step: string): string | null {
    const closing = this.closingStep(r) === step;
    if (step === 'Desktop') return c.desktop ?? (closing ? c.answer : null);
    if (step === 'Remote' || step === 'Onsite') return c.visit ?? (closing ? c.answer : null);
    return c.answer;
  }

  protected toneOf(answer: string): string {
    const a = answer.trim().toLowerCase();
    return a === 'yes' ? 'y' : a === 'no' ? 'n' : a === 'partial' ? 'p' : 'x';
  }

  protected answerLabel(answer: string): string {
    switch (answer.trim().toLowerCase()) {
      case 'yes': return t('common.report.v3.yes', 'Yes');
      case 'no': return t('common.report.v3.no', 'No');
      case 'partial': return t('common.report.v3.partial', 'Partial');
      default: return answer;
    }
  }

  /** The points of an assessor's remark (one per line; a typed "•" or "-" in front is dropped). */
  protected points(text: string | null | undefined): string[] {
    return (text ?? '').replace(/\r\n?/g, '\n').split('\n').map((l) => l.trim().replace(/^[•\-*]\s*/, '').trim()).filter(Boolean);
  }

  /** A requirement's remarks by step (an older server: its one remark, of the closing step). */
  protected remarksOf(r: ReportPage, q: ReportRequirement): { step: string; text: string }[] {
    if (q.desktopRemarks === undefined && q.visitRemarks === undefined) return q.remarks ? [{ step: this.closingStep(r), text: q.remarks }] : [];
    return this.stepsOf(r)
      .map((st) => ({ step: st as string, text: (st === 'Desktop' ? q.desktopRemarks : q.visitRemarks) ?? '' }))
      .filter((x) => x.text.trim().length > 0);
  }

  /**
   * The remark that raised an NC in a round. Round 1: the requirement's remark at the step the case closed at, else the
   * desktop's. A later round (2026-12-17): the assessor's review of the round before ("Still open"), so a round never
   * repeats round 1's finding.
   */
  protected ncFinding(r: ReportPage, round: number, code: string): string {
    if (round > 1) {
      const before = r.ncRounds.filter((n) => n.round < round).at(-1)?.items.find((i) => i.code === code);
      if (before?.remarks?.trim()) return before.remarks;
    }
    const q = r.findings.flatMap((s) => s.requirements).find((x) => x.code === code);
    if (!q) return '';
    return (this.visitStep(r) ? q.visitRemarks : q.desktopRemarks) || q.desktopRemarks || q.remarks || '';
  }

  /**
   * The printed pages' running header and footer (@page margin boxes; CSS cannot read the page, so the texts are set here).
   * Margin boxes with content also keep the browser's own date / title / address lines off the PDF.
   */
  private setPrintStyle(r: ReportPage): void {
    if (r.kind === 'milestone' || r.storedPdf) return;
    const css = (v: string) => `"${v.replace(/\\/g, '\\\\').replace(/"/g, '\\"').replace(/[\r\n]+/g, ' ')}"`;
    const title = r.kind === 'surveillance' ? t('common.report.v3.coverSurveillance', 'Surveillance Report') : t('common.report.v3.coverAssessment', 'Assessment Report');
    let style = this.document.getElementById(PRINT_STYLE_ID);
    if (!style) {
      style = this.document.createElement('style');
      style.id = PRINT_STYLE_ID;
      this.document.head.appendChild(style);
    }
    style.textContent =
      `@page rv{@top-left{content:${css(`${r.zedId}  ·  ${title}  ·  ${zedTitle(r.levelName)}`)}}` +
      `@top-right{content:${css(t('common.report.v3.scheme', 'MSME Sustainable (ZED) Certification Scheme'))}}` +
      `@bottom-left{content:${css(r.unit?.name ?? '')}}` +
      `@bottom-right{content:counter(page) " / " counter(pages)}}`;
  }

  /** CSS class of a level's medal (Bronze, Silver, Gold); other levels show their badge or a neutral medal. */
  protected medal(level: string): string {
    const code = level.toLowerCase();
    return code === 'bronze' || code === 'silver' || code === 'gold' ? `rp-medal rp-m-${code}` : 'rp-medal rp-m-other';
  }

  protected width(part: number, total: number): number {
    return total > 0 ? Math.round((part / total) * 1000) / 10 : 0;
  }

  protected mapLink(r: ReportPage): string {
    const lat = Number(r.unit?.latitude);
    const lng = Number(r.unit?.longitude);
    return r.unit?.latitude && r.unit?.longitude && Number.isFinite(lat) && Number.isFinite(lng) ? `https://www.google.com/maps?q=${lat},${lng}` : '';
  }

  /** Photo and file addresses of the API: under /Consultancy or /surveillance on those portals. */
  protected api(url: string | null | undefined): string {
    return url ? withApiBase(url) : '';
  }

  protected scrollTo(id: string): void {
    this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected doPrint(): void {
    this.print();
  }

  /** The browser's print dialog, with the report's file name as the suggested name ("Save as PDF"). */
  protected downloadPdf(): void {
    const r = this.report();
    const before = this.title.getTitle();
    if (r?.fileName) this.title.setTitle(r.fileName);
    try {
      this.print();
    } finally {
      this.title.setTitle(before);
    }
  }

  private target(): ReportTarget | null {
    const kind = this.kind() as ReportKind;
    // Any level of Administration → Certification Levels; the server knows them all (and answers 400/404 otherwise).
    const level = this.level().trim();
    if (!REPORT_KINDS.includes(kind) || !/^[A-Za-z][A-Za-z0-9]{1,19}$/.test(level)) return null;
    const milestone = Number(this.milestone() || 0);
    if (kind === 'milestone' && !(milestone >= 1 && milestone <= 3)) return null;
    const zedId = this.zedId().trim();
    const record = this.record().trim();
    if ((zedId && !/^[A-Za-z0-9_]{1,50}$/.test(zedId)) || (record && !/^[A-Za-z0-9_]{1,50}$/.test(record))) return null;
    const round = Number(this.round() || 0);
    if (this.round() && !(Number.isInteger(round) && round >= 1 && round <= 99)) return null;
    return {
      kind,
      level,
      zedId: zedId || undefined,
      record: record || undefined,
      milestone: kind === 'milestone' ? milestone : undefined,
      round: kind === 'milestone' && round ? round : undefined,
    };
  }

  private async load(): Promise<void> {
    // 2026-12-19 (security audit L-10): /report/link#t=… (new app links) or ?t=…, taken out of the address bar (takeLinkToken).
    const token = (this.token().trim() || location.pathname.endsWith('/report/link')) ? takeLinkToken(this.token()) : '';
    const target = token ? null : this.target();
    if (!token && !target) {
      this.loading.set(false);
      this.error.set(t('common.report.addressError', 'This report address is not valid.'));
      return;
    }
    try {
      const r = await firstValueFrom(
        token ? this.http.get<ReportPage>(reportLinkApiUrl(), { headers: linkTokenHeaders(token) }) : this.http.get<ReportPage>(reportApiUrl(target!)),
      );
      this.report.set(r);
      this.title.setTitle(`ZED | ${r.title}`);
      this.setPrintStyle(r);
    } catch (err) {
      this.error.set(
        err instanceof HttpErrorResponse && err.status === 404
          ? token
            ? t('common.report.linkExpiredError', 'This report link has expired or is not valid. Please open the report again from the app.')
            : t('common.report.notAvailableError', 'This report is not available.')
          : apiErrorMessage(err),
      );
    } finally {
      this.loading.set(false);
    }
  }
}
