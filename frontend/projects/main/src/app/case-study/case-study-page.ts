import { DOCUMENT } from '@angular/common';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, ViewEncapsulation, computed, inject, input, signal } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { apiErrorMessage } from '@zed/shared';
import { firstValueFrom } from 'rxjs';
import { withApiBase } from '../api-base';
import { TextPipe, t } from '../content/page-text';
import { PRINT_PAGE, zedTitle } from '../report/report-page';
import { CaseStudyChart, changeText, figureText } from './case-study-charts';
import { CaseStudyRequirementView } from './case-study-journey';
import { figureLabel, groupTitle } from './case-study-labels';
import {
  CASE_STUDY_PREVIEW_KEY, CASE_STUDY_PREVIEW_URL, CaseStudy, CaseStudyFigure, CaseStudyMilestone, CaseStudyOptions, msmeCaseStudyUrl,
  staffCaseStudyUrl,
} from './case-study.api';

const orEmpty = (value: string | number | null | undefined): string => (value == null ? '' : String(value));

interface Section { id: string; no: string; label: string }

/**
 * The handholding case study as a page (2026-12-17, approved design docs/designs/case-study.html): the report viewer's toolbar
 * and A4 sheets with Print and Download PDF (the browser's "Save as PDF"; nothing is stored).
 * <ul>
 * <li>/msme/report/case-study/{level}: the signed-in unit's own (after it accepted Milestone 3).</li>
 * <li>/staff/report/case-study/{level}/{zedId}: main's Admin; Consultancy's admins and the case's Consultant Organisation.</li>
 * <li>/staff/report/case-study/preview: Admin → Case Study Settings' preview, with the settings as edited (not yet saved).</li>
 * </ul>
 * Styles: global styles/_report.scss (the viewer) and case-study-page.scss (.cs-…, unencapsulated), under .zed-report.
 */
@Component({
  selector: 'zed-case-study-page',
  imports: [TextPipe, CaseStudyChart, CaseStudyRequirementView],
  templateUrl: './case-study-page.html',
  styleUrl: './case-study-page.scss',
  // The A4 sheets' styles apply to the whole page (and to print); all under .zed-report.cs-study.
  encapsulation: ViewEncapsulation.None,
})
export class CaseStudyPage implements OnInit {
  readonly level = input('', { transform: orEmpty });
  readonly zedId = input('', { transform: orEmpty });
  /** ?round=n: an earlier round of the level (the handholding page's "Earlier handholding"). */
  readonly round = input(0, { transform: (v: string | number | null | undefined) => Math.max(0, Math.trunc(Number(v) || 0)) });
  /** The preview route (route data). */
  readonly preview = input(false);

  private readonly http = inject(HttpClient);
  private readonly title = inject(Title);
  private readonly document = inject(DOCUMENT);
  private readonly print = inject(PRINT_PAGE);

  protected readonly study = signal<CaseStudy | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly zedTitle = zedTitle;
  protected readonly figureLabel = figureLabel;
  protected readonly groupTitle = groupTitle;
  protected readonly figureText = figureText;
  protected readonly changeText = changeText;

  /** The sections shown, numbered in order (a section switched off or without data is left out). */
  protected readonly sections = computed<Section[]>(() => {
    const s = this.study();
    if (!s) return [];
    const list: Omit<Section, 'no'>[] = [];
    if (this.hasResults(s)) list.push({ id: 'cs-results', label: t('common.caseStudy.results.chip', 'Results') });
    if (this.hasJourney(s)) list.push({ id: 'cs-journey', label: t('common.caseStudy.journey.chip', 'Journey') });
    if (s.show.photos && s.photos.length) list.push({ id: 'cs-photos', label: t('common.caseStudy.photos.chip', 'Before and after photos') });
    if (this.hasPeople(s)) {
      list.push({ id: 'cs-owner', label: s.show.owner && s.owner ? t('common.caseStudy.owner.chip', 'In the owner\'s words') : t('common.caseStudy.team.chip', 'Team') });
    }
    return list.map((x, i) => ({ ...x, no: String(i + 1).padStart(2, '0') }));
  });

  protected no(id: string): string {
    return this.sections().find((x) => x.id === id)?.no ?? '';
  }

  /** The groups drawn as a chart (not "table only", and with something to draw). */
  protected readonly charted = computed(() =>
    (this.study()?.groups ?? []).filter((g) => g.chart !== 'table' && (g.figures.some((f) => f.beforeValue != null || f.afterValue != null) || g.mix)));

  /** The groups' figures for the all-figures table. */
  protected readonly tableGroups = computed(() => (this.study()?.groups ?? []).filter((g) => g.figures.length));

  protected readonly measures = computed(() => (this.study()?.groups ?? []).filter((g) => g.measuresBefore || g.measuresAfter));

  /** The photo columns' names: Before (M1), During (M2), After (M3). */
  protected columnLabel(milestone: number, evidence: boolean): string {
    if (evidence) {
      return milestone === 1
        ? t('common.caseStudy.photos.baseline', 'Baseline study · Milestone 1')
        : milestone === 2
          ? t('common.caseStudy.photos.review1', 'Progress review 1 · Milestone 2')
          : t('common.caseStudy.photos.review', 'Progress review · Milestone {no}', { no: milestone });
    }
    return milestone === 1
      ? t('common.caseStudy.photos.before', 'Before · Milestone 1')
      : milestone === 2
        ? t('common.caseStudy.photos.during', 'During · Milestone 2')
        : t('common.caseStudy.photos.after', 'After · Milestone 3');
  }

  protected headlineValue(f: CaseStudyFigure): string {
    return `${figureText(f, 'before')} → ${figureText(f, 'after')}`;
  }

  /** "178 of 240" for a part of a whole (OTIF). */
  protected tableValue(f: CaseStudyFigure, side: 'before' | 'after'): string {
    const of = side === 'before' ? f.beforeOf : f.afterOf;
    const text = figureText(f, side);
    return of ? t('common.caseStudy.table.of', '{value} of {total}', { value: text, total: of }) : text;
  }

  protected toneClass(tone: string): string {
    return tone === 'good' ? 'cs-good' : tone === 'bad' ? 'cs-bad' : 'cs-flat';
  }

  protected teamLabel(role: string): string {
    switch (role) {
      case 'co': return t('common.caseStudy.team.co', 'Consultant Organisation');
      case 'lead': return t('common.caseStudy.team.lead', 'Lead consultant');
      case 'coConsultant': return t('common.caseStudy.team.coConsultant', 'Co-consultant');
      case 'expert': return t('common.caseStudy.team.expert', 'Technical expert');
      default: return role;
    }
  }

  protected milestoneName(n: number): string {
    switch (n) {
      case 1: return t('common.caseStudy.milestone.name1', 'Baseline study and action plan');
      case 2: return t('common.caseStudy.milestone.name2', 'Progress review 1');
      default: return t('common.caseStudy.milestone.name3', 'Progress review 2');
    }
  }

  protected milestoneState(m: CaseStudyMilestone): string {
    if (m.status === 'accepted') return m.date ? t('common.caseStudy.milestone.acceptedOn', 'Accepted {date}', { date: m.date }) : t('common.caseStudy.milestone.accepted', 'Accepted');
    if (m.status === 'completed') return t('common.caseStudy.milestone.completed', 'Completed, waiting for the unit\'s acceptance');
    return t('common.caseStudy.milestone.open', 'Not completed');
  }

  /** CSS class of the level's medal (Bronze, Silver, Gold; other levels a neutral one). */
  protected medal(level: string): string {
    const code = level.toLowerCase();
    return `rp-medal cs-medal rp-m-${code === 'silver' || code === 'gold' || code === 'bronze' ? code : 'other'}`;
  }

  protected api(url: string | null | undefined): string {
    return url ? withApiBase(url) : '';
  }

  protected scrollTo(id: string): void {
    this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected doPrint(): void {
    this.print();
  }

  protected downloadPdf(): void {
    const s = this.study();
    const before = this.title.getTitle();
    if (s?.fileName) this.title.setTitle(s.fileName);
    try {
      this.print();
    } finally {
      this.title.setTitle(before);
    }
  }

  protected hasResults(s: CaseStudy): boolean {
    return s.show.results && (s.headlines.length > 0 || s.groups.length > 0);
  }

  protected hasJourney(s: CaseStudy): boolean {
    return s.show.journey && (s.journey.length > 0 || s.alreadyInPlace.length > 0);
  }

  protected hasPeople(s: CaseStudy): boolean {
    return (s.show.owner && !!s.owner) || (s.show.team && (s.team.length > 0 || s.milestones.length > 0));
  }

  ngOnInit(): void {
    void this.load();
  }

  private async load(): Promise<void> {
    const level = this.level().trim();
    const zedId = this.zedId().trim();
    try {
      let s: CaseStudy;
      if (this.preview()) {
        let options: CaseStudyOptions | null = null;
        try {
          options = JSON.parse(localStorage.getItem(CASE_STUDY_PREVIEW_KEY) ?? 'null') as CaseStudyOptions | null;
        } catch {
          options = null;
        }
        const query = new URLSearchParams(this.document.location?.search ?? '');
        s = await firstValueFrom(this.http.post<CaseStudy>(CASE_STUDY_PREVIEW_URL, {
          options, zedId: query.get('zedId') || null, level: query.get('level') || null,
        }));
      } else {
        if (!/^[A-Za-z][A-Za-z0-9]{1,19}$/.test(level) || (zedId && !/^[A-Za-z0-9_]{1,50}$/.test(zedId))) {
          this.error.set(t('common.caseStudy.addressError', 'This case study address is not valid.'));
          return;
        }
        s = await firstValueFrom(this.http.get<CaseStudy>(zedId ? staffCaseStudyUrl(zedId, level, this.round()) : msmeCaseStudyUrl(level, this.round())));
      }
      this.study.set(s);
      this.title.setTitle(`ZED | ${t('common.caseStudy.title', 'Handholding Case Study')}`);
    } catch (err) {
      // 2026-12-17 (handholding test: a consultant kept out by Case Study Settings saw a bare "Forbidden").
      this.error.set(
        err instanceof HttpErrorResponse && err.status === 404
          ? t('common.caseStudy.notAvailableError', 'This case study is not available. It opens once Milestone 3 of the handholding is complete.')
          : err instanceof HttpErrorResponse && err.status === 403
            ? t('common.caseStudy.forbiddenError', 'This case study is not open to your login. The Admin chooses who can open case studies.')
            : apiErrorMessage(err),
      );
    } finally {
      this.loading.set(false);
    }
  }
}
